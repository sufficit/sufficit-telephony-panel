using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Streaming;

/// <summary>A stream that keeps talking is never renewed; one that goes silent without closing is replaced.</summary>
internal static class SharedTelemetryLifetimeChecks
{
    private sealed class Collector : Telemetry.TelemetryBase
    {
        private static readonly string Epoch = new('a', 32);
        public int Calls;
        public volatile bool Frozen;
        public override async Task Watch(WatchRequest request, IServerStreamWriter<Frame> writer, ServerCallContext context)
        {
            Interlocked.Increment(ref Calls);
            var boundary = new SnapshotBoundary { StartedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            await writer.WriteAsync(new Frame { Epoch = Epoch, Begin = boundary });
            await writer.WriteAsync(new Frame { Epoch = Epoch, End = boundary });
            while (true)
            {
                await Task.Delay(100, context.CancellationToken);
                if (!Frozen) await writer.WriteAsync(new Frame { Epoch = Epoch, Heartbeat = true });
            }
        }
    }

    public static async Task Run(Action<bool, string> check)
    {
        var directory = Directory.CreateTempSubdirectory("sufficit-stream-life-");
        var path = Path.Combine(directory.FullName, "events.sock");
        var collector = new Collector();
        var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.ListenUnixSocket(path, l => l.Protocols = HttpProtocols.Http2));
        builder.Services.AddSingleton(collector); builder.Services.AddGrpc();
        await using var app = builder.Build(); app.MapGrpcService<Collector>(); await app.StartAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Telemetry:Socket"] = path }).Build();
        using var shared = new SharedTelemetry(config, NullLogger<SharedTelemetry>.Instance) { Silence = TimeSpan.FromSeconds(2) };
        try
        {
            await shared.StartAsync(default);
            await shared.WaitReady(default);
            await Task.Delay(TimeSpan.FromSeconds(5));
            check(shared.Connected && collector.Calls == 1, "A stream with heartbeats outlives the silence limit without reconnecting");

            collector.Frozen = true;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (shared.Connected) await Task.Delay(20, limit.Token);
            collector.Frozen = false;
            while (!shared.Connected) await Task.Delay(20, limit.Token);
            check(collector.Calls == 2, "A silent stream is replaced once and recovers");
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await shared.StopAsync(stop.Token); await app.StopAsync(stop.Token); directory.Delete(true);
        }
    }
}
