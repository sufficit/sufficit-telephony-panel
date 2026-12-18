using System.Text.Json;
using Sufficit.Identity.Authorization;

namespace Sufficit.Telephony.Panel.Operations;

// A view selection only. Never convert the business relationship to a permission.
public sealed record RepresentativePortfolio(Guid Id, Dictionary<Guid, string> Companies, bool Manager)
{
    public DateTimeOffset Expires { get; } = DateTimeOffset.UtcNow.AddSeconds(45);
    public void Check(CurrentAuthorization access)
    {
        if (Id == Guid.Empty || !Companies.ContainsKey(Id) || Companies.Count > 1000 || Companies.ContainsKey(Guid.Empty)
            || Manager != access.Manager || !Companies.Keys.All(access.CanRead)
            || !Manager && (access.GlobalPanel || !access.PanelContexts.SetEquals(Companies.Keys)))
            throw new UnauthorizedAccessException("A carteira mudou ou não está disponível para esta conta.");
    }
}

public sealed partial class OperationsApi
{
    private sealed record RepresentativeRow(Guid Id, string? Title, bool IsRepresentative, int ActiveServices, int Total)
    {
        public string Name => string.IsNullOrWhiteSpace(Title) ? Id.ToString("D") : Title.Trim();
    }

    public async Task<(Guid Id, string Title, int Total)[]> Representatives(string token, string filter, CancellationToken ct)
    {
        filter = filter.Trim();
        if (filter.Length is < 2 or > 100) return [];
        if (Guid.TryParse(filter, out var id)) filter = id.ToString("D");
        var data = await Send(token, $"Sales/Representative/List?filter={Uri.EscapeDataString(filter)}&results=20", ct);
        return (data.Deserialize<RepresentativeRow[]>(Json) ?? []).Where(r => r.Id != Guid.Empty)
            .Take(20).Select(r => (r.Id, r.Name, r.Total)).ToArray();
    }

    public async Task<Dictionary<Guid, string>> RepresentativeCompanies(string token, Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty) throw new UnauthorizedAccessException();
        var data = await Send(token, $"Sales/Representative/Customers?representativeId={id:D}&onlyActive=true&includeRepresentative=true&take=1000", ct);
        var rows = data.Deserialize<RepresentativeRow[]>(Json) ?? [];
        if (rows.Length is 0 or > 1000 || rows[0].Id != id || !rows[0].IsRepresentative
            || rows.Skip(1).Any(r => r.IsRepresentative || r.Id == Guid.Empty || r.ActiveServices <= 0)
            || rows.Select(r => r.Id).Distinct().Count() != rows.Length)
            throw new InvalidDataException("Carteira inválida ou com mais de 1.000 empresas.");
        return rows.ToDictionary(r => r.Id, r => r.Name);
    }

    public async Task<string> CompanyName(string token, Guid id, CancellationToken ct)
    {
        try
        {
            var data = await Send(token, $"Contact/Title?contactid={id:D}", ct);
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("title", out var name)
                && name.GetString() is { Length: > 0 } title) return title;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException or UnauthorizedAccessException) { }
        return id.ToString("D");
    }
}

public sealed partial class OperationsAccess
{
    public async Task<(Guid Id, string Title, int Total)[]> Representatives(string filter, CancellationToken ct)
    {
        if (!(await Permissions(ct)).Manager) throw new UnauthorizedAccessException();
        var result = await api.Representatives(await Token(ct), filter, ct);
        if (!(await Permissions(ct)).Manager) throw new UnauthorizedAccessException();
        return result;
    }

    public async Task<Guid?> OwnRepresentative(CurrentAuthorization access, CancellationToken ct)
    {
        // A union of several direct grants cannot establish which company belongs to which portfolio.
        if (access.GlobalPanel || access.PanelContexts.Count < 2) return null;
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var subject = user.FindFirst("sub")?.Value ?? throw new UnauthorizedAccessException();
        var direct = await sessions.PermissionsAsync(subject, await Token(ct), ct);
        return direct.SingleContext is { } id && access.CanRead(id) ? id : null;
    }

    public async Task<RepresentativePortfolio> Portfolio(Guid id, RepresentativePortfolio? previous, CancellationToken ct)
    {
        var access = await Permissions(ct);
        if (id == Guid.Empty || !access.Manager && id != await OwnRepresentative(access, ct))
            throw new UnauthorizedAccessException("Esta carteira não está disponível para sua conta.");
        if (previous?.Id == id && previous.Manager == access.Manager && previous.Expires > DateTimeOffset.UtcNow
            && (access.Manager || access.PanelContexts.SetEquals(previous.Companies.Keys))) return previous;

        var token = await Token(ct);
        Dictionary<Guid, string> companies = new();
        if (access.Manager) companies = await api.RepresentativeCompanies(token, id, ct);
        else
        {
            // Only use contexts expanded by the telephony API. Customers need no finance or sales role.
            foreach (var batch in access.PanelContexts.Chunk(6))
            {
                var names = await Task.WhenAll(batch.Select(async company => (company,
                    previous?.Companies.GetValueOrDefault(company) ?? await api.CompanyName(token, company, ct))));
                foreach (var (company, name) in names) companies.Add(company, name);
            }
        }
        var result = new RepresentativePortfolio(id, companies, access.Manager);
        result.Check(await Permissions(ct));
        return result;
    }
}
