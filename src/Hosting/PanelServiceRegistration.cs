using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Sufficit.Blazor.UI;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel.Monitoring;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;
using Sufficit.Telephony.Panel.Showcase;

namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>Service graph of the panel: UI, bounded upstream HTTP clients, stores and collectors.</summary>
public static class PanelServiceRegistration
{
    public static IServiceCollection AddPanelServices(this IServiceCollection source, IConfiguration configuration, PanelOptions options)
    {
        source.AddSingleton(options);
        source.AddRazorComponents().AddInteractiveServerComponents(o =>
        {
            o.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(1);
            o.DisconnectedCircuitMaxRetained = 100;
            o.MaxBufferedUnacknowledgedRenderBatches = 5;
        });
        source.AddCascadingAuthenticationState();
        source.AddSufficitUI();
        source.AddScoped<Localization.PanelText>();
        source.AddDataProtection().SetApplicationName("sufficit-telephony-panel");
        if (configuration["Panel:KeyDirectory"] is { Length: > 0 } keys)
            source.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keys));
        // Sessions survive restarts only when the DataProtection key ring is persisted; otherwise memory only.
        source.AddSingleton(sp => new PanelSessions(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<TimeProvider>(),
            configuration["Panel:KeyDirectory"] is { Length: > 0 } keyDirectory
                ? new SessionFileStore(configuration["Panel:SessionDirectory"] is { Length: > 0 } sessions ? sessions
                    : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(keyDirectory).TrimEnd('/'))!, "sessions"),
                    sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<TimeProvider>())
                : null, sp.GetRequiredService<ILogger<PanelSessions>>(), options));
        source.AddSingleton(TimeProvider.System);

        source.AddBoundedClient("identity", seconds: 5, kilobytes: 128);
        // The connection must give up before the first permission attempt does: otherwise the repeated read
        // queues behind the stuck connection instead of opening a new one.
        source.AddBoundedClient("identity-authorization", seconds: 5, kilobytes: 256, connect: CurrentAuthorizationClient.FirstAttempt * 0.75);
        source.AddBoundedClient("operations", seconds: 12, kilobytes: 2 * 1024);
        source.AddBoundedClient("queue-board", seconds: 3, kilobytes: 4 * 1024);
        source.AddBoundedClient(ProductShowcase.ClientName, seconds: 5, kilobytes: 128);
        source.AddHttpClient("metrics", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(8);
            client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => MetricsHandler(options));

        source.AddSingleton<PbxNodeMetrics>();
        source.AddScoped<PanelAccess>();
        source.AddSingleton<OperationsApi>();
        source.AddSingleton<PanelDiagnostics>();
        source.AddSingleton<SharedTelemetry>();
        source.AddHostedService(sp => sp.GetRequiredService<SharedTelemetry>());
        source.AddSingleton<OperationsPool>();
        source.AddHostedService(sp => sp.GetRequiredService<OperationsPool>());
        source.AddScoped<OperationsAccess>();
        source.AddSingleton(sp => new QueueBoardReader(configuration.GetSection("Panel:QueueSources")
            .Get<QueueBoardSource[]>() ?? [], sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<PanelDiagnostics>()));
        source.AddSingleton<QueueDiagnosticsReader>();
        source.AddSingleton<IQueueDiagnosticPages>(sp => sp.GetRequiredService<QueueDiagnosticsReader>());
        source.AddScoped<QueueBoardAccess>();
        source.AddSingleton<ControllerQueueDistribution>();
        source.AddScoped<QueueDistributionAccess>();
        source.AddScoped(sp => new ExtensionNamesReader((context, ct) => sp.GetRequiredService<OperationsAccess>().Cards(context, ct), sp.GetRequiredService<TimeProvider>()));
        source.AddSingleton(new SupervisionPrefixPolicy(configuration
            .GetSection("Panel:SupervisionPrefixes").Get<SupervisionPrefixRule[]>() ?? []));
        source.AddSingleton(new BoardRuleStore(configuration["Panel:BoardRulesFile"]
            ?? "/var/lib/sufficit-telephony-panel/board-rules.json"));
        source.AddScoped<BoardConfigurationAccess>();
        source.AddSingleton(new BoardInventoryStore(configuration["Panel:BoardInventoryFile"]
            ?? "/var/lib/sufficit-telephony-panel/known-resources.json"));
        source.AddScoped<BoardInventoryAccess>();
        source.AddSingleton<SupportChat>();
        source.AddSingleton(sp => new ProductShowcase(sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<TimeProvider>(), configuration["Panel:LandingPages"]));
        source.AddSingleton<DisplayPairing>();
        source.AddSingleton<PanelImpersonation>();
        source.AddHttpContextAccessor();
        source.AddScoped<Sufficit.Blazor.UI.Services.ISUISnackbar, Sufficit.Blazor.UI.Services.SUISnackbarService>();
        source.AddScoped<Sufficit.Blazor.UI.Services.ISUIToast, Sufficit.Blazor.UI.Services.SUIToastService>();
        return source;
    }

    /// <summary>Every upstream client has a timeout, a response size ceiling and never follows redirects.</summary>
    private static void AddBoundedClient(this IServiceCollection source, string name, int seconds, int kilobytes, TimeSpan? connect = null) =>
        source.AddHttpClient(name, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(seconds);
            client.MaxResponseContentBufferSize = kilobytes * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            { AllowAutoRedirect = false, ConnectTimeout = connect ?? Timeout.InfiniteTimeSpan });

    private static SocketsHttpHandler MetricsHandler(PanelOptions options)
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false };
        if (options.MetricsConnectAddress.Length == 0) return handler;
        var address = new IPEndPoint(IPAddress.Parse(options.MetricsConnectAddress), 443);
        handler.ConnectCallback = async (_, cancellation) =>
        {
            // Connect through the VPN while keeping the original HTTPS hostname for certificate validation.
            var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(address, cancellation);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        };
        return handler;
    }
}
