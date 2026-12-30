using Sufficit.Telephony.Streaming;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// Queue distribution of one page: the queues of the period, the focused queue and its members, calls, configuration and
/// shifts. Without a focused queue only the summary is read and the page shows the ranking. The page decides when to read.
/// </summary>
public sealed class QueueDistributionSession(IQueueDistributionSource source, CancellationToken ct)
{
    private bool preview;

    /// <summary>Queue chosen by the user ("node|queue"), empty for the ranking. Kept even while that queue has no data.</summary>
    public string SelectedKey { get; set; } = "";
    /// <summary>Hours shown; <see cref="Rebuild"/> applies a change to what was already read.</summary>
    public int Window { get; set; } = 24;

    public DistributionReply? Reply { get; private set; }
    /// <summary>Queue in focus: the chosen one, the one in the address or the only search result.</summary>
    public string ActiveKey { get; private set; } = "";
    public DistributionQueue[] Queues { get; private set; } = [];
    public DistributionQueue[] Ranking { get; private set; } = [];
    public DistributionDetail? Detail { get; private set; }
    /// <summary>Only Queue controller queues have one.</summary>
    public QueueConfigurationItem? Config { get; private set; }
    public QueueShiftView[] Shifts { get; private set; } = [];
    /// <summary>Extensions seen in the focused queue, members and attempts.</summary>
    public string[] Extensions { get; private set; } = [];
    /// <summary>The same plus the configured members: a queue without calls in the period still has its extensions.</summary>
    public string[] Members => Extensions.Union(Config?.Members?.Select(m => m.Extension) ?? []).ToArray();
    /// <summary>Names of the focused company's extensions, read by the page.</summary>
    public ExtensionNames Names { get; set; } = ExtensionNames.Empty;
    /// <summary>Company whose names are missing on screen; null when every extension already shows its number.</summary>
    public Guid? NamesOwner => Detail is { Queue.Account: { } owner } && Extensions.Concat(Config?.Members?.Select(m => m.Extension) ?? []).Any(ExtensionNames.IsId) ? owner : null;
    private int commonPrefix;

    /// <summary>Reads what the filters ask for. Call <see cref="Rebuild"/> next, with the filters valid by then.</summary>
    public async Task Load(QueueDistributionFilter filter)
    {
        preview = false;
        // The summary lists the queues; the detail brings members and calls of the focused one only.
        var summary = await source.Read(filter.Context, filter.Node, "", true, ct, filter.Search);
        var focus = Focus(QueueDistributionView.Queues(summary, 24), filter);
        var (node, queue) = Split(focus);
        var detail = focus.Length == 0 ? new DistributionReply() : await source.Read(filter.Context, node, queue, false, ct);
        detail.Queues.Clear(); detail.Queues.AddRange(summary.Queues);
        detail.StartedAtMs = summary.StartedAtMs; detail.NowMs = summary.NowMs;
        Reply = detail; ActiveKey = focus;
        // Strategy, penalties and shifts exist only for Queue controller queues (queue id is a GUID).
        Config = null;
        var owner = Guid.TryParseExact(queue, "N", out _)
            && Guid.TryParse(summary.Queues.FirstOrDefault(q => q.Node == node && q.Queue == queue)?.Account, out var account) ? account : (Guid?)null;
        if (owner is { } company) Config = await source.Configuration(company, node, queue, ct);
        Shifts = owner is { } shiftOwner && Config?.Shifts is { Length: > 0 } shifts ? await source.Shifts(shiftOwner, node, queue, shifts, ct) : [];
    }

    /// <summary>Development fixture: the same filters and views over synthetic calls.</summary>
    public void LoadPreview(QueueDistributionFilter filter, DateTimeOffset now)
    {
        preview = true;
        Reply = QueueDistributionView.Filter(QueueDistributionFixture.Create(now), filter.Node, filter.Search);
        Shifts = QueueDistributionFixture.Shifts(now);
        Names = QueueDistributionFixture.Names;
    }

    /// <summary>Other filters apply now: nothing of the previous ones may stay on screen while the new read runs.</summary>
    public void Clear() { Detail = null; Reply = null; }

    /// <summary>Derives everything shown from the last read.</summary>
    public void Rebuild(QueueDistributionFilter filter)
    {
        if (Reply is null) return;
        Queues = QueueDistributionView.Queues(Reply, 24);
        if (filter.QueueId.Length > 0) Queues = Queues.Where(q => q.Queue == filter.QueueId).ToArray();
        Ranking = QueueDistributionView.Queues(Reply, Window).Where(q => q.Entered > 0).ToArray();
        // The preview holds every detail already, so its focus can follow the filters without another read.
        if (preview) ActiveKey = Focus(Queues, filter);
        Detail = ActiveKey.Length > 0 && Split(ActiveKey) is var (node, queue) ? QueueDistributionView.Detail(Reply, node, queue, Window) : null;
        Extensions = Detail is null ? [] : Detail.Members.Select(m => m.Extension)
            .Concat(Detail.Calls.SelectMany(c => c.Attempts).Select(a => QueueDistributionView.Extension(a.Member))).Distinct().Order().ToArray();
        commonPrefix = Prefix(Extensions);
    }

    /// <summary>
    /// Number and description of an extension. One missing from the company's catalogue (shared by another company, removed)
    /// shows the title it has in the queue, or its identifier.
    /// </summary>
    public string Name(string member)
    {
        var extension = QueueDistributionView.Extension(member);
        var name = Names[extension];
        return name != extension ? name
            : Config?.Members?.FirstOrDefault(m => m.Extension == extension)?.Title is { } title && !string.IsNullOrWhiteSpace(title) ? title : extension;
    }
    /// <summary>The name reported with the calls, when there is one, or the known name of the extension.</summary>
    public string Label(DistributionMember member) => member.Label != member.Extension ? member.Label : Name(member.Member);

    /// <summary>
    /// Text of a chip. Members of one company usually share a long numbering prefix (0007366001…): only what differs is shown.
    /// An identifier becomes the extension number, or its name when the name has no number.
    /// </summary>
    public string Short(string member)
    {
        var extension = QueueDistributionView.Extension(member);
        if (ExtensionNames.IsId(extension))
        {
            var name = Name(member);
            if (name == extension) return extension[..8] + "…";
            var number = new string(name.TakeWhile(char.IsAsciiDigit).ToArray());
            return number.Length >= 2 ? number : name;
        }
        // Keep at least four digits so "6004" stays recognisable instead of a lone "4".
        var cut = Math.Min(commonPrefix, extension.Length - 4);
        return cut > 0 ? extension[cut..] : extension;
    }

    private string Focus(DistributionQueue[] queues, QueueDistributionFilter filter) =>
        SelectedKey.Length > 0 && queues.Any(q => q.Key == SelectedKey) ? SelectedKey
        : filter.QueueId.Length > 0 ? queues.FirstOrDefault(q => q.Queue == filter.QueueId)?.Key ?? ""
        : filter.Search.Length > 0 && queues.Length == 1 ? queues[0].Key : "";

    private static (string Node, string Queue) Split(string key) =>
        key.Split('|', 2) is [var node, var queue] ? (node, queue) : ("", "");

    private static int Prefix(string[] values)
    {
        if (values.Length < 2) return 0;
        var length = values.Min(v => v.Length) - 1;
        for (var i = 0; i < length; i++) if (values.Any(v => v[i] != values[0][i])) return i;
        return Math.Max(0, length);
    }
}
