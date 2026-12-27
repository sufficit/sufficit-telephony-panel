using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>"Entrar como": a manager opens the panel as a real customer person (Identity impersonation token, 30 minutes).</summary>
public static class ImpersonationEndpoints
{
    public static IEndpointRouteBuilder MapImpersonation(this IEndpointRouteBuilder source, string pathBase)
    {
        source.MapGet("/impersonate", (HttpContext ctx, PanelSessions sessions, PanelImpersonation impersonation) =>
            Enter(ctx, sessions, impersonation, pathBase));
        source.MapPost("/impersonate/exit", (HttpContext ctx, PanelSessions sessions) => Exit(ctx, sessions, pathBase));
        return source;
    }

    private static async Task<IResult> Enter(HttpContext ctx, PanelSessions sessions, PanelImpersonation impersonation, string pathBase)
    {
        var log = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Panel.Impersonation");
        IResult Explain(string reason, string message)
        {
            log.LogWarning("Impersonation not started for {Actor}: {Reason}", ctx.User.FindFirst("sub")?.Value ?? "anonymous", reason);
            return Results.Content(ImpersonationPage.Refused(message, pathBase), "text/html; charset=utf-8", statusCode: 403);
        }
        IResult SignInAgain() => Results.Redirect(pathBase + "/login?returnUrl=" + Uri.EscapeDataString(pathBase + ctx.Request.Path + ctx.Request.QueryString));

        if (ctx.User.Identity?.IsAuthenticated != true) return SignInAgain();
        if (PanelImpersonation.IsImpersonating(ctx.User))
            return Explain("already_impersonating", "already: Volte para a sua conta antes de entrar como outra pessoa.");
        if (!(await sessions.AuthorizationAsync(ctx.User, ctx.RequestAborted)).Manager)
            return Explain("not_manager", "not_manager: Só gestores da Sufficit podem entrar como outra pessoa.");
        var target = ctx.Request.Query["userid"].ToString();
        if (!Guid.TryParse(target, out _)) return Explain("invalid_target", "invalid_request: Pessoa não informada.");
        if (string.Equals(target, ctx.User.FindFirst("sub")?.Value, StringComparison.OrdinalIgnoreCase))
            return Explain("self", "self: Essa é a sua própria conta. Escolha uma pessoa do cliente.");
        var context = Guid.TryParse(ctx.Request.Query["contextid"], out var c) ? c : Guid.Empty;
        var managerToken = await sessions.GetAccessTokenAsync(ctx.User, ctx.RequestAborted);
        var currentKey = ctx.User.FindFirst("panel_session")?.Value;
        if (managerToken is null || currentKey is null) return SignInAgain();
        var (issued, refusal) = await impersonation.ExchangeAsync(managerToken, target, ctx.RequestAborted);
        if (issued is null && PanelImpersonation.NeedsFreshSignIn(refusal)
            && PanelImpersonation.FreshSignInPath(pathBase, ctx.Request.Path, ctx.Request.QueryString) is { } fresh)
            return Results.Redirect(fresh);
        if (issued is null)
            return Results.Content(ImpersonationPage.Refused(refusal ?? "", pathBase), "text/html; charset=utf-8", statusCode: 403);
        // Reproduce first, then sign in: a person without panel access would be signed out on the next request.
        var personAccess = await sessions.PermissionsAsync(target, issued.AccessToken, ctx.RequestAborted);
        if (!personAccess.PanelAllowed)
            return Explain("person_without_panel", $"no_panel: {issued.Name ?? "Essa pessoa"} não tem acesso ao painel. É isto que ela vê hoje: acesso negado. Libere o acesso na tela do cliente para que ela possa usar o painel.");
        if (context != Guid.Empty && !personAccess.CanRead(context))
            return Explain("person_without_context", $"no_context: {issued.Name ?? "Essa pessoa"} tem acesso ao painel, mas não a este cliente.");
        // Signing in over the open session reuses its key, so keep a copy of the manager session under its own key
        // for "Voltar para minha conta".
        var current = await sessions.RetrieveAsync(currentKey);
        if (current is null) return Explain("manager_session_missing", "invalid_request: Sua sessão expirou. Entre de novo no painel.");
        var returnKey = await sessions.StoreAsync(new AuthenticationTicket(
            new ClaimsPrincipal(PanelImpersonation.WithoutSessionHandle(current.Principal)), current.Properties.Clone(), current.AuthenticationScheme));
        var identity = PanelImpersonation.PersonIdentity(ctx.User, target, issued.Name, returnKey, context);
        log.LogWarning("Manager {Actor} entered the panel as {Target}", ctx.User.FindFirst("sub")?.Value, target);
        await ctx.SignInAsync(PanelAuthenticationRegistration.SessionScheme, new ClaimsPrincipal(identity), PanelImpersonation.PersonProperties(issued));
        // The person's own permissions decide what loads; a person without panel access lands on the denial screen.
        return Results.Redirect(pathBase + (context != Guid.Empty ? "/board?contextid=" + context.ToString("N") : "/"));
    }

    private static async Task<IResult> Exit(HttpContext ctx, PanelSessions sessions, string pathBase)
    {
        await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx);
        var returnKey = ctx.User.FindFirst(PanelImpersonation.ReturnSessionClaim)?.Value;
        var manager = returnKey is null ? null : await sessions.RetrieveAsync(returnKey);
        if (manager is null)
        {
            await ctx.SignOutAsync(PanelAuthenticationRegistration.SessionScheme);
            return Results.LocalRedirect(pathBase + "/?signedout=1");
        }
        // Renews the current (impersonated) key with the manager ticket; the saved copy is no longer needed.
        await ctx.SignInAsync(PanelAuthenticationRegistration.SessionScheme,
            new ClaimsPrincipal(PanelImpersonation.WithoutSessionHandle(manager.Principal)), manager.Properties.Clone());
        await sessions.RemoveAsync(returnKey!);
        return Results.LocalRedirect(pathBase + "/");
    }
}
