using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using Sufficit.Blazor.UI.Components;
using Sufficit.Blazor.UI.Services;
using Sufficit.Telephony.Panel.Monitoring;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Pages;

/// <summary>Shell of the panel: access, areas, header, theme and language. Each area is its own component.</summary>
public partial class Home : IAsyncDisposable
{
    [Inject] private PanelAccess Access { get; set; } = null!;
    [Inject] private PbxNodeMetrics Metrics { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private IWebHostEnvironment Environment { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private AuthenticationStateProvider Authentication { get; set; } = null!;
    [Inject] private ISUIToast Toast { get; set; } = null!;
    [Inject] private PanelOptions Options { get; set; } = null!;

    private bool Ready, Allowed, Manager, Impersonating, Dark, Preview;
    private string UserName = "";
    /// <summary>Set on the first render, before anything can use it.</summary>
    private InfrastructureMonitor Monitor = null!;
    private readonly CancellationTokenSource lifetime = new();
    private Task? loop;
    private PanelLocation Location => new(Navigation.Uri);
    // Never carry a previous sign-in outcome into the next attempt's return address.
    private string LoginUrl => "login?returnUrl=" + Uri.EscapeDataString(new Uri(Navigation.GetUriWithQueryParameter("login", (string?)null)).PathAndQuery);
    /// <summary>"Entrar como" lives on the Blazor panel access screen of the selected customer (it lists the people).</summary>
    private string ImpersonateHref => Options.BlazorBaseAddress.TrimEnd('/') + (Location.Context is { } context
        ? $"/pages/telephony/panel-access?contextid={context:D}" : "/pages/telephony/customers");
    // Area links keep the shared scope (preview, context, server, search) and drop the legacy area switch.
    private string LiveHref(string? tab) => "./" + new Uri(Navigation.GetUriWithQueryParameters(new Dictionary<string, object?> { ["area"] = null, ["tab"] = tab, ["page"] = null })).Query;
    private string AreaHref(string path) => "./" + path + new Uri(Navigation.GetUriWithQueryParameter("area", (string?)null)).Query;
    protected override async Task OnAfterRenderAsync(bool first)
    {
        if (!first) return;
        Text.Changed += LanguageChanged;
        Text.SetLanguage(await JS.InvokeAsync<string>("telephonyPanel.language"));
        await JS.InvokeVoidAsync("telephonyPanel.setLanguage", Text.Language);
        Dark = await JS.InvokeAsync<bool>("telephonyPanel.dark");
        Preview = Environment.IsDevelopment() && Navigation.Uri.Contains("preview=true", StringComparison.Ordinal);
        Monitor = new(Preview ? new PbxMetricsPreview() : Metrics, async () => Preview || await Access.IsManagerAsync(lifetime.Token),
            async () => await JS.InvokeVoidAsync("telephonyPanel.alert"), lifetime.Token);
        Navigation.LocationChanged += AreaChanged;
        var user = (await Authentication.GetAuthenticationStateAsync()).User;
        Impersonating = PanelImpersonation.IsImpersonating(user);
        UserName = user.FindFirst("name")?.Value ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("email")?.Value ?? "";
        await Refresh();
        if (Allowed && Navigation.Uri.Contains("login=", StringComparison.Ordinal))
        {
            // The callback failed but an earlier session in this browser is still valid.
            Toast.Add(Text.Format("Sign-in was not completed. You are still signed in as {0}. To use another account, sign out first.", UserName.Length > 0 ? UserName : Text["the current account"]), SUITone.Warning, 12000);
            Navigation.NavigateTo(Navigation.GetUriWithQueryParameter("login", (string?)null), replace: true);
        }
        Ready = true; StateHasChanged();
        loop = Poll();
    }
    private async Task Poll()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try { while (await timer.WaitForNextTickAsync(lifetime.Token)) await InvokeAsync(Refresh); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }
    /// <summary>Checks the access again in every area; the server readings follow only for managers, outside the queue area.</summary>
    private async Task Refresh()
    {
        if (Monitor.Busy) return;
        Monitor.Busy = true;
        try
        {
            Allowed = Preview || await Access.AllowedAsync(lifetime.Token);
            Manager = Preview ? CustomerAccessPreview.Read(Navigation.Uri).Manager : await Access.IsManagerAsync(lifetime.Token);
            if (!Allowed || !Manager) Monitor.Clear();
            else if (!Location.Queues) await Monitor.Refresh();
        }
        finally { Monitor.Busy = false; StateHasChanged(); }
    }
    private async Task OpenDeniedSupport()
    {
        if (!await JS.InvokeAsync<bool>("telephonyPanel.openDeniedSupport", Text.Language, Dark))
            Toast.Add(Text["The support chat could not be opened. Sign in again to refresh your request, or contact support on WhatsApp."], SUITone.Warning, 10000);
    }
    private async Task ToggleTheme() { Dark = !Dark; await JS.InvokeVoidAsync("telephonyPanel.theme", Dark); }
    private void LanguageChanged() => _ = InvokeAsync(StateHasChanged);
    // The three areas share this component, so a client-side navigation must reload what the new area needs.
    private void AreaChanged(object? sender, LocationChangedEventArgs args) => _ = InvokeAsync(async () =>
    {
        if (Location.Infrastructure && Manager && Monitor.Snapshot is null) await Refresh();
        StateHasChanged();
    });
    public async ValueTask DisposeAsync()
    {
        Text.Changed -= LanguageChanged; Navigation.LocationChanged -= AreaChanged;
        lifetime.Cancel(); if (loop is not null) await loop; lifetime.Dispose();
    }
}
