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
    ClosedEyes,
    Similar,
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

    /// <summary>Kararı bir grubun "Tümünü tut / ele" düğmesinden gelen kareler (Aşama 25: hassasiyet önerisi sayımı).</summary>
    private readonly Dictionary<string, ReviewGroupKind> _groupSource = new(PathComparer);
    private IReadOnlyList<PhotoMetrics> _metrics = [];
    private Dictionary<string, Verdict> _verdictByPath = new(PathComparer);
    private HashSet<string> _recommended = new(PathComparer);
    private Dictionary<string, IReadOnlyList<string>> _burstByPath = new(PathComparer);
    private Dictionary<string, IReadOnlyList<string>> _sceneByPath = new(PathComparer);
    private HashSet<string> _sceneBest = new(PathComparer);
    private IReadOnlyList<ReviewGroup>? _groups;

    public ReviewSession(IThresholdEngine engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    }

    public CullSettings Settings { get; private set; } = CullSettings.Default;

    public IReadOnlyList<Verdict> Verdicts { get; private set; } = [];

    /// <summary>Sıra Blurry, Dark, Bright, ClosedEyes, Similar, OtherRejected; boş grup yer almaz.</summary>
    public IReadOnlyList<ReviewGroup> Groups => _groups ??= BuildGroups();

    public int RejectedCount => _decisions.Count(d => d.Value == ReviewDecision.Reject);

    private readonly Dictionary<string, PhotoMark> _marks = new(PathComparer);

    /// <summary>Dosyalarda (sidecar) yazılı yıldız ve renkler (Aşama 36); <see cref="_marks"/> bunların üstündeki değişikliklerdir.</summary>
    private Dictionary<string, PhotoMark> _fileMarks = new(PathComparer);

    /// <summary>Yıldızı ya da rengi dosyadakinden farklı, yani yazılmayı bekleyen kare sayısı (Aşama 29, 36).</summary>
    public int PendingMarkCount => _marks.Count;

    public bool HasPendingMark(string path) => _marks.ContainsKey(path);

    /// <summary>Görünen işaret: kullanıcının değişikliği, yoksa dosyadaki.</summary>
    public PhotoMark GetMark(string path) => _marks.GetValueOrDefault(path) ?? GetFileMark(path);

    public PhotoMark GetFileMark(string path) => _fileMarks.GetValueOrDefault(path) ?? PhotoMark.None;

    /// <summary>Dosyalardaki işaretler (yeniden) okundu: yazılmamış değişiklikler kalır, dosyadakiyle aynı olanlar düşer.</summary>
    /// <remarks>Alan alan: kullanıcının dokunmadığı alan yeni okunan değeri alır, silme sayılmaz (Aşama 37: geç gelen okuma).</remarks>
    public void SetFileMarks(IReadOnlyDictionary<string, PhotoMark> marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        var before = _fileMarks;
        _fileMarks = new Dictionary<string, PhotoMark>(marks, PathComparer);
        foreach (var (path, mark) in _marks.ToList())
        {
            var old = before.GetValueOrDefault(path) ?? PhotoMark.None;
            var read = GetFileMark(path);
            SetMark(path, new PhotoMark(mark.Rating != old.Rating ? mark.Rating : read.Rating, mark.Label != old.Label ? mark.Label : read.Label));
        }
    }

    /// <summary>İşaret dosyaya yazıldı: artık bekleyen değişiklik değildir. Yazma sürerken yeniden değiştirilen beklemede kalır.</summary>
    public void MarkWritten(string path, PhotoMark written)
    {
        var current = GetMark(path);
        _fileMarks[path] = written;
        SetMark(path, current);
    }

    /// <summary>0–5 yıldız; 0 puanı kaldırır (Lightroom kısayolu).</summary>
    public void SetRating(string path, int rating)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rating);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rating, 5);
        SetMark(path, GetMark(path) with { Rating = rating });
    }

    /// <summary>Renk etiketini verir; aynı renk yeniden verilirse kaldırır (Lightroom davranışı).</summary>
    public void ToggleLabel(string path, ColorLabel label)
    {
        var mark = GetMark(path);
        SetMark(path, mark with { Label = mark.Label == label ? ColorLabel.None : label });
    }

    /// <summary>Yazılmamış yıldız / renk değişiklikleri (aynı klasör yeniden yüklenince önceki oturumdan taşınır).</summary>
    public IReadOnlyDictionary<string, PhotoMark> PendingMarks => _marks;

    public IReadOnlyDictionary<string, PhotoMark> FileMarks => _fileMarks;

    public void SetMark(string path, PhotoMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(path);
        if (mark == GetFileMark(path))
        {
            _marks.Remove(path);
        }
        else
        {
            _marks[path] = mark;
        }
    }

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

    /// <param name="fromGroup">Karar bir grubun toplu düğmesinden geldiyse o grup; tek kare kararında null.</param>
    public void SetDecision(string path, ReviewDecision decision, ReviewGroupKind? fromGroup = null)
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

        if (decision != ReviewDecision.None && fromGroup is { } group)
        {
            _groupSource[path] = group;
        }
        else
        {
            _groupSource.Remove(path);
        }

        _groups = null;
    }

    /// <summary>
    /// <paramref name="reason"/> sebebi hakkında verilmiş karar: başka bir grubun toplu düğmesinden geldiyse (ör. "Benzer"de
    /// "Tümünü tut" seriyi tutmak içindir) bu sebep için karar sayılmaz (None).
    /// </summary>
    public ReviewDecision DecisionFor(string path, CullReason reason) =>
        _groupSource.TryGetValue(path, out var group) && group != GroupOf(reason) ? ReviewDecision.None : GetDecision(path);

    public void SetGroupDecision(ReviewGroupKind kind, ReviewDecision decision)
    {
        var group = Groups.FirstOrDefault(g => g.Kind == kind);
        if (group is null)
        {
            return;
        }

        foreach (var entry in group.Entries)
        {
            SetDecision(entry.Path, decision, kind);
        }
    }

    /// <summary>
    /// "Tümünü onayla": kararı verilmemiş her aday elenir; "Tut" denmiş olanlara dokunulmaz. Yalnızca "göz kapalı
    /// (olası)" bulgusu olan kare elenmez: göz sonucu asla tek başına eleme sebebi değildir (Bölüm 5.5).
    /// </summary>
    public int ApproveAll()
    {
        var approved = 0;
        foreach (var verdict in Verdicts)
        {
            if (GetDecision(verdict.Path) == ReviewDecision.None && verdict.Findings.Any(f => f.Reason != CullReason.ClosedEyes))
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

    /// <summary>Seri grubunun önerilen karesi (⭐ Önerilen).</summary>
    public bool IsRecommended(string path) => _recommended.Contains(path);

    public int RecommendedCount => _recommended.Count;

    /// <summary>Karenin ait olduğu seri grubunun yolları (zaman sırasıyla); seride değilse null.</summary>
    public IReadOnlyList<string>? BurstOf(string path) => _burstByPath.GetValueOrDefault(path);

    /// <summary>Kare, sahnesinin (anının) en iyi karesi mi (Aşama 31: "her andan en iyisi")?</summary>
    public bool IsSceneBest(string path) => _sceneBest.Contains(path);

    /// <summary>Sahne (an) sayısı = "her andan en iyisi" kare sayısı.</summary>
    public int SceneBestCount => _sceneBest.Count;

    /// <summary>Karenin sahnesindeki yollar (zaman sırasıyla); sahne tek kareyse null.</summary>
    public IReadOnlyList<string>? SceneOf(string path) => _sceneByPath.GetValueOrDefault(path);

    private void Evaluate()
    {
        var result = _engine.Run(_metrics, Settings);
        Verdicts = result.Verdicts;
        _verdictByPath = Verdicts.ToDictionary(v => v.Path, PathComparer);
        _recommended = result.RecommendedPaths.ToHashSet(PathComparer);
        _burstByPath = ByPath(result.Bursts);
        _sceneByPath = ByPath(result.Scenes.Where(s => s.Members.Count > 1));
        _sceneBest = result.Scenes.Select(s => _metrics[s.Recommended].Path).ToHashSet(PathComparer);

        _groups = null;
    }

    private Dictionary<string, IReadOnlyList<string>> ByPath(IEnumerable<BurstGroup> groups)
    {
        var byPath = new Dictionary<string, IReadOnlyList<string>>(PathComparer);
        foreach (var group in groups)
        {
            var paths = group.Members.Select(m => _metrics[m].Path).ToList();
            foreach (var path in paths)
            {
                byPath[path] = paths;
            }
        }

        return byPath;
    }

    public static ReviewGroupKind GroupOf(CullReason reason) => reason switch
    {
        CullReason.Blurry => ReviewGroupKind.Blurry,
        CullReason.Dark => ReviewGroupKind.Dark,
        CullReason.Bright => ReviewGroupKind.Bright,
        CullReason.ClosedEyes => ReviewGroupKind.ClosedEyes,
        CullReason.Similar => ReviewGroupKind.Similar,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    private List<ReviewGroup> BuildGroups()
    {
        var groups = new List<ReviewGroup>(6);
        foreach (var reason in new[] { CullReason.Blurry, CullReason.Dark, CullReason.Bright, CullReason.ClosedEyes, CullReason.Similar })
        {
            var entries = Verdicts
                .SelectMany(v => v.Findings.Where(f => f.Reason == reason).Select(f => new ReviewEntry(v.Path, f)))
                .OrderByDescending(e => e.Finding!.Confidence)
                .ThenByDescending(e => Math.Abs(e.Finding!.ZScore))
                .ThenByDescending(e => e.Finding!.Severity)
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
