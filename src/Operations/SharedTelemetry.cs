using Grpc.Core;
using Sufficit.Telephony.Streaming;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>One read-only machine stream per backend instance, never per browser or user.</summary>
public sealed class SharedTelemetry(IConfiguration configuration, ILogger<SharedTelemetry> logger) : BackgroundService
{
    private readonly TelemetryReplica replica = new();
    private volatile bool connected;
    private long lastFrame;
    private long connectedAt;
    /// <summary>
    /// Longest silence of a healthy stream; the collector sends a heartbeat every ten seconds. The stream itself has no
    /// deadline: renewing a healthy one leaves the panel without live data, and without supervision, until it reconnects.
    /// </summary>
    public TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(25);
    public bool Enabled => !string.IsNullOrWhiteSpace(configuration["Telemetry:Socket"]);
    public bool Connected => connected && DateTimeOffset.UtcNow - new DateTimeOffset(Interlocked.Read(ref lastFrame), TimeSpan.Zero) < Silence;
    public DateTimeOffset? ConnectedAt => Connected ? new DateTimeOffset(Interlocked.Read(ref connectedAt), TimeSpan.Zero) : null;
    public LiveProjection Projection => replica.Projection;
    private readonly Lazy<Telemetry.TelemetryClient> distributionClient = new(() =>
        new Telemetry.TelemetryClient(UnixTelemetryChannel.Create(configuration["Telemetry:Socket"]!, 4 * 1024 * 1024)));

    /// <summary>Unary read of the collector's in-memory queue distribution; the caller supplies the tenant filter.</summary>
    public async Task<DistributionReply> Distribution(DistributionRequest request, CancellationToken ct)
    {
        if (!Enabled) throw new InvalidOperationException("Queue distribution is not configured.");
        try { return await distributionClient.Value.DistributionAsync(request, deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: ct); }
        // A cancelled read (component disposed, navigation) is an OperationCanceledException, never a failure.
        catch (RpcException e) when (e.StatusCode == StatusCode.Cancelled) { throw new OperationCanceledException(ct); }
        catch (RpcException e)
        {
            logger.LogWarning("Queue distribution unavailable: {Status}", e.StatusCode);
            throw new InvalidOperationException(e.StatusCode == StatusCode.Unimplemented
                ? "O coletor ainda não tem a distribuição das filas." : "Distribuição das filas indisponível no momento.");
        }
    }
    public async Task WaitReady(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try { while (!Connected) await Task.Delay(50, limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new InvalidOperationException("The internal telephony stream is still synchronizing. Try reconnecting in a few seconds."); }
    }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!Enabled) return;
        using var channel = UnixTelemetryChannel.Create(configuration["Telemetry:Socket"]!);
        var client = new Telemetry.TelemetryClient(channel);
        while (!stop.IsCancellationRequested)
        {
            using var alive = CancellationTokenSource.CreateLinkedTokenSource(stop);
            alive.CancelAfter(Silence);
            try
            {
                using var call = client.Watch(new WatchRequest { Epoch = replica.Epoch, AfterSequence = replica.Sequence },
                    cancellationToken: alive.Token);
                while (await call.ResponseStream.MoveNext(alive.Token))
                {
                    alive.CancelAfter(Silence);
                    replica.Apply(call.ResponseStream.Current);
                    Interlocked.Exchange(ref lastFrame, DateTimeOffset.UtcNow.UtcTicks);
                    if (!connected && replica.Ready) Interlocked.Exchange(ref connectedAt, (replica.StartedAt ?? DateTimeOffset.UtcNow).UtcTicks);
                    connected = replica.Ready;
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (RpcException e) when (stop.IsCancellationRequested && e.StatusCode == StatusCode.Cancelled) { break; }
            catch (Exception e) when (alive.IsCancellationRequested && (e is OperationCanceledException || e is RpcException { StatusCode: StatusCode.Cancelled }))
            { logger.LogWarning("Internal telemetry silent for {Seconds} s; reconnecting", (int)Silence.TotalSeconds); }
            catch (InvalidDataException) { replica.Reset(); logger.LogWarning("Telemetry sequence mismatch; requesting fresh snapshot"); }
            catch (Exception e)
            {
                // Do not log exception messages, tokens, frames or server response bodies.
                logger.LogWarning("Internal telemetry disconnected: {Category}", e is RpcException rpc ? rpc.StatusCode.ToString() : e.GetType().Name);
            }
            finally { connected = false; replica.Disconnected(); }
            try { await Task.Delay(TimeSpan.FromSeconds(2 + Random.Shared.NextDouble() * 3), stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
        }
    }
}
