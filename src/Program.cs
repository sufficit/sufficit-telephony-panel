using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Hosting;
using Sufficit.Telephony.Panel.Migration;
using Sufficit.Telephony.Panel.Monitoring;
using Sufficit.Telephony.Panel.Security;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["Panel:ConfigurationFile"] is { Length: > 0 } config)
    builder.Configuration.AddJsonFile(config, optional: false, reloadOnChange: false);
var pathBase = builder.Configuration["Panel:PathBase"] ?? "";
// Invalid addresses stop the start here, with the offending key in the message.
var options = PanelOptions.From(builder.Configuration).Validate();

builder.Services.AddPanelServices(builder.Configuration, options);
builder.Services.AddPanelAuthentication(builder.Configuration, options, pathBase);
builder.Services.AddPanelRateLimits();
if (builder.Configuration["Panel:Socket"] is { Length: > 0 } socket)
    builder.WebHost.ConfigureKestrel(o => o.ListenUnixSocket(socket));

var app = builder.Build();
app.Services.GetRequiredService<PanelSessions>().Refresher = app.Services.GetRequiredService<DisplayPairing>().RefreshAsync;

app.UseForwardedHeaders();
if (pathBase.Length > 0) app.UsePathBase(pathBase);
app.UsePanelSecurityHeaders(options);
app.UseAuthentication();
app.UseAutomaticSignIn(pathBase);
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();
app.MapStaticAssets();

// Keep bookmarked Portuguese routes compatible without using them as canonical URLs.
app.MapGet("/mesa", (HttpContext ctx) => Results.Redirect(ctx.Request.PathBase + "/board" + ctx.Request.QueryString, permanent: true));
app.MapGet("/health", () => Results.Ok(new { service = "sufficit-telephony-panel", status = "running" }));
app.MapLogin(pathBase);
RegistrationMigration.Map(app);
var pbxNodeApi = app.MapGroup("/api").RequireAuthorization(PanelAuthenticationRegistration.ManagerPolicy);
pbxNodeApi.MapGet("/pbx-nodes", ReadPbxNodes);
pbxNodeApi.MapGet("/fleet", ReadPbxNodes); // Compatibility with the original PBX metrics URL.
app.MapImpersonation(pathBase);
app.MapDisplay(pathBase);
// The panel sends one complete Content-Security-Policy (SecurityHeaders), with frame-ancestors 'none' except for
// the Hermes embed. The framework default would add a second, weaker frame-ancestors 'self' header.
app.MapRazorComponents<App>().AddInteractiveServerRenderMode(o => o.ContentSecurityFrameAncestorsPolicy = null);
app.Run();

static async Task<IResult> ReadPbxNodes(HttpContext ctx, PanelSessions sessions, PbxNodeMetrics metrics) =>
    await sessions.IsManagerAsync(ctx.User, ctx.RequestAborted)
        ? Results.Ok(await metrics.ReadAsync(ctx.RequestAborted)) : Results.StatusCode(403);
