using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using Sufficit.Blazor.UI.Components;
using Sufficit.Telephony.Panel.Migration;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Pages;

public partial class MigrationReport : IAsyncDisposable
{
    [Inject] private AuthenticationStateProvider Authentication { get; set; } = default!;
    [Inject] private PanelSessions Sessions { get; set; } = default!;
    [Inject] private IConfiguration Configuration { get; set; } = default!;
    [Inject] private TimeProvider Clock { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private enum ReportGroup { Pending, All, Changed, New, Reference }

    private static readonly Dictionary<ReportGroup, string> GroupLabels = new()
    {
        [ReportGroup.Pending] = "Pendentes de migração ou revisão",
        [ReportGroup.All] = "Todos os registros",
        [ReportGroup.Changed] = "Mudaram de grupo",
        [ReportGroup.New] = "Fora da lista",
        [ReportGroup.Reference] = "Lista original"
    };

    private const string AlphaOnly = "Só Alpha";
    private const string Unavailable = "Leitura ausente ou desatualizada. Tente novamente em alguns minutos.";

    private readonly CancellationTokenSource _lifetime = new();
    private Task? _polling;
    private PanelTheme Theme { get; set; } = new(false);
    private MigrationSnapshot? Snapshot { get; set; }
    private MigrationRow[] FilteredRows { get; set; } = [];
    private Dictionary<string, int> StateCounts { get; set; } = new(StringComparer.Ordinal);
    private ReportGroup Group { get; set; }
    private string? SelectedState { get; set; }
    private string Query { get; set; } = "";
    private string? Error { get; set; }
    private bool Busy { get; set; }
    private bool ShowIds { get; set; }
    private int ClientCount { get; set; }
    private int ChangedCount { get; set; }
    private int NewCount { get; set; }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        Theme = new(await JS.InvokeAsync<bool>("telephonyPanel.dark", _lifetime.Token));
        await RefreshAsync();
        if (!_lifetime.IsCancellationRequested) _polling = PollAsync(_lifetime.Token);
    }

    private async Task PollAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), Clock);
        try
        {
            while (await timer.WaitForNextTickAsync(ct)) await InvokeAsync(RefreshAsync);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task RefreshAsync()
    {
        if (Busy || _lifetime.IsCancellationRequested) return;
        var ct = _lifetime.Token;
        Busy = true;
        StateHasChanged();
        try
        {
            var user = (await Authentication.GetAuthenticationStateAsync()).User;
            if (!await RegistrationMigration.AllowedAsync(user, Sessions, ct))
            {
                ClearReport("Acesso exclusivo para managers. Entre novamente com uma conta autorizada.");
                return;
            }

            var reading = await RegistrationMigration.ReadSnapshotAsync(RegistrationMigration.SnapshotPath(Configuration), Clock, ct);
            if (reading is null)
            {
                ClearReport(Unavailable);
                return;
            }

            var snapshot = reading.Value.Deserialize<MigrationSnapshot>(JsonSerializerOptions.Web);
            if (snapshot is null || snapshot.Rows.Any(row => row is null || row.Eid is null || row.Code is null || row.State is null))
            {
                ClearReport(Unavailable);
                return;
            }

            if (Snapshot?.Ts == snapshot.Ts) return;
            Snapshot = snapshot;
            Error = null;
            ClientCount = snapshot.Rows.Where(row => !row.IsNew).Select(row => row.Cid).Distinct().Count();
            NewCount = snapshot.Rows.Count(row => row.IsNew);
            ChangedCount = snapshot.Rows.Count(row => row.Changed);
            StateCounts = snapshot.Rows.GroupBy(row => row.State).ToDictionary(state => state.Key, state => state.Count());
            if (!snapshot.States.Contains(SelectedState)) SelectedState = null;
            ApplyFilters();
        }
        catch (JsonException) { ClearReport(Unavailable); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            Busy = false;
            if (!ct.IsCancellationRequested) StateHasChanged();
        }
    }

    private void ClearReport(string error)
    {
        Snapshot = null;
        FilteredRows = [];
        Error = error;
    }

    private void SetQuery(string value) { Query = value; ApplyFilters(); }

    private void SetGroup(ReportGroup group) { Group = group; SelectedState = null; ApplyFilters(); }

    private void ToggleState(string state)
    {
        SelectedState = SelectedState == state ? null : state;
        if (SelectedState == AlphaOnly && Group == ReportGroup.Pending) Group = ReportGroup.All;
        ApplyFilters();
    }

    private void ResetFilters()
    {
        Query = "";
        SetGroup(ReportGroup.Pending);
    }

    private void ApplyFilters()
    {
        var term = Normalize(Query);
        FilteredRows = Snapshot?.Rows.Where(row =>
            (SelectedState is null || row.State == SelectedState) && MatchesGroup(row) &&
            (term.Length == 0 || Contains(row.Name, term) || Contains(row.Code, term) ||
                Contains(row.Eid, term) || Contains(row.Cid, term))).ToArray() ?? [];
    }

    private bool MatchesGroup(MigrationRow row) => Group switch
    {
        ReportGroup.Pending => row.State != AlphaOnly,
        ReportGroup.Changed => row.Changed,
        ReportGroup.New => row.IsNew,
        ReportGroup.Reference => !row.IsNew,
        _ => true
    };

    private static bool Contains(string? value, string term) => Normalize(value).Contains(term, StringComparison.Ordinal);

    private static string Normalize(string? value) => string.Concat((value ?? "").Normalize(NormalizationForm.FormD)
        .Where(c => !char.IsWhiteSpace(c) && c != '-' && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
        .ToLowerInvariant();

    private string FilterDescription => (SelectedState is null ? "" : $" · {SelectedState}")
        + (Group == ReportGroup.All ? "" : $" · {GroupLabels[Group]}");

    private string StateGuide => SelectedState switch
    {
        "Migrar" => "Há contato apenas no Google, com SIP OK ou sem monitoramento, ou atualização PJSIP após o reinício. Confira o servidor no aparelho e migre para voip.sufficit.com.br.",
        "Validar" => "O Google tem um sinal antigo ou sem confirmação de resposta. Confira se o aparelho está ligado e se renovou o registro antes de alterar o cadastro.",
        "Nos dois" => "Há sinais nas duas centrais. Confira se existem vários aparelhos ou um contato antigo e aguarde a expiração antes de encerrar.",
        AlphaOnly => "O registro aparece apenas no Alpha. Confirme com a equipe se todos os aparelhos funcionam e teste as chamadas.",
        "Sem contato" => "Nenhum registro foi encontrado nas duas centrais. Confira energia, rede e novo registro com o cliente.",
        "Revisar cadastro" => "Cadastro diferente, ausente ou com registro em outra central. Valide o ID do ramal e o cliente antes de configurar.",
        _ => "Pendentes inclui todos os grupos exceto Só Alpha. A equipe deve confirmar as chamadas dos ramais que já aparecem só no destino."
    };

    private static SUIColor StateColor(string state) => state switch
    {
        "Migrar" => SUIColor.Warning,
        "Validar" => SUIColor.Info,
        "Nos dois" => SUIColor.Secondary,
        AlphaOnly => SUIColor.Success,
        "Revisar cadastro" => SUIColor.Error,
        _ => SUIColor.Default
    };

    private Task PrintAsync() => JS.InvokeVoidAsync("print").AsTask();

    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync();
        if (_polling is not null) await _polling;
        _lifetime.Dispose();
    }

    private sealed record MigrationSnapshot(long Ts, int Base, string Date, string Sip, string Pjsip, string Boot,
        string[] States, MigrationRow[] Rows);

    private sealed record MigrationRow(string Eid, string Cid, string Code, string? Name, string Line, string Old,
        string State, string Signals, bool Alpha)
    {
        public bool IsNew => Old == "Fora da lista";
        public bool Changed => !IsNew && Old != State;
    }
}
