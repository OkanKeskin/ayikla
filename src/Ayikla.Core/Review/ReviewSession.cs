namespace Ayikla.Core.Review;

/// <summary>Kullanıcının bir kare için verdiği karar. Bu aşamada yalnızca bellekte tutulur; dosyalara Aşama 6'da uygulanır.</summary>
public enum ReviewDecision
{
    None,
    Keep,
    Reject,
}

/// <summary>Sağ inceleme panelindeki grup. <see cref="OtherRejected"/>: elle elenmiş ama artık eşiğe takılmayan kareler.</summary>
public enum ReviewGroupKind
{
    Blurry,
    Dark,
    Bright,
    OtherRejected,
}

/// <param name="Finding">Kareyi bu gruba sokan bulgu; <see cref="ReviewGroupKind.OtherRejected"/>'da null.</param>
public sealed record ReviewEntry(string Path, Finding? Finding);

public sealed record ReviewGroup(ReviewGroupKind Kind, IReadOnlyList<ReviewEntry> Entries);

/// <summary>
/// Bir klasörün inceleme durumu: metrikler, eşik motoru sonucu ve kullanıcı kararları. Ayar değişikliği yalnızca
/// eşik motorunu yeniden çalıştırır (Bölüm 6.7); kararlar korunur. Arayüzden bağımsızdır, tek iş parçacığından kullanılır.
/// </summary>
public sealed class ReviewSession
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    private readonly IThresholdEngine _engine;
    private readonly Dictionary<string, ReviewDecision> _decisions = new(PathComparer);
    private IReadOnlyList<PhotoMetrics> _metrics = [];
    private Dictionary<string, Verdict> _verdictByPath = new(PathComparer);
    private IReadOnlyList<ReviewGroup>? _groups;

    public ReviewSession(IThresholdEngine engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    }

    public CullSettings Settings { get; private set; } = CullSettings.Default;

    public IReadOnlyList<Verdict> Verdicts { get; private set; } = [];

    /// <summary>Sıra Blurry, Dark, Bright, OtherRejected; boş grup yer almaz.</summary>
    public IReadOnlyList<ReviewGroup> Groups => _groups ??= BuildGroups();

    public int RejectedCount => _decisions.Count(d => d.Value == ReviewDecision.Reject);

    /// <summary>Metrikleri değiştirir ve yeniden değerlendirir; kararlar korunur.</summary>
    public void SetMetrics(IReadOnlyList<PhotoMetrics> metrics)
    {
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        Evaluate();
    }

    /// <summary>Yalnızca eşik motorunu yeniden çalıştırır; analiz yapılmaz.</summary>
    public void UpdateSettings(CullSettings settings)
    {
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Evaluate();
    }

    public Verdict? GetVerdict(string path) => _verdictByPath.GetValueOrDefault(path);

    public ReviewDecision GetDecision(string path) => _decisions.GetValueOrDefault(path);

    public void SetDecision(string path, ReviewDecision decision)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (decision == ReviewDecision.None)
        {
            _decisions.Remove(path);
        }
        else
        {
            _decisions[path] = decision;
        }

        _groups = null;
    }

    public void SetGroupDecision(ReviewGroupKind kind, ReviewDecision decision)
    {
        var group = Groups.FirstOrDefault(g => g.Kind == kind);
        if (group is null)
        {
            return;
        }

        foreach (var entry in group.Entries)
        {
            SetDecision(entry.Path, decision);
        }
    }

    /// <summary>"Tümünü onayla": kararı verilmemiş her aday elenir; "Tut" denmiş olanlara dokunulmaz.</summary>
    public int ApproveAll()
    {
        var approved = 0;
        foreach (var verdict in Verdicts)
        {
            if (GetDecision(verdict.Path) == ReviewDecision.None)
            {
                _decisions[verdict.Path] = ReviewDecision.Reject;
                approved++;
            }
        }

        _groups = null;
        return approved;
    }

    public bool Matches(string path, CullReason reason) =>
        GetVerdict(path)?.Findings.Any(f => f.Reason == reason) == true;

    public int Count(CullReason reason) => Verdicts.Count(v => v.Findings.Any(f => f.Reason == reason));

    private void Evaluate()
    {
        Verdicts = _engine.Evaluate(_metrics, Settings);
        _verdictByPath = Verdicts.ToDictionary(v => v.Path, PathComparer);
        _groups = null;
    }

    public static ReviewGroupKind GroupOf(CullReason reason) => reason switch
    {
        CullReason.Blurry => ReviewGroupKind.Blurry,
        CullReason.Dark => ReviewGroupKind.Dark,
        CullReason.Bright => ReviewGroupKind.Bright,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    private List<ReviewGroup> BuildGroups()
    {
        var groups = new List<ReviewGroup>(4);
        foreach (var reason in new[] { CullReason.Blurry, CullReason.Dark, CullReason.Bright })
        {
            var entries = Verdicts
                .SelectMany(v => v.Findings.Where(f => f.Reason == reason).Select(f => new ReviewEntry(v.Path, f)))
                .OrderByDescending(e => e.Finding!.Confidence)
                .ThenByDescending(e => Math.Abs(e.Finding!.ZScore))
                .ThenBy(e => e.Path, StringComparer.Ordinal)
                .ToList();

            if (entries.Count > 0)
            {
                groups.Add(new ReviewGroup(GroupOf(reason), entries));
            }
        }

        var otherRejected = _metrics
            .Where(m => GetDecision(m.Path) == ReviewDecision.Reject && !_verdictByPath.ContainsKey(m.Path))
            .Select(m => new ReviewEntry(m.Path, null))
            .ToList();

        if (otherRejected.Count > 0)
        {
            groups.Add(new ReviewGroup(ReviewGroupKind.OtherRejected, otherRejected));
        }

        return groups;
    }
}
