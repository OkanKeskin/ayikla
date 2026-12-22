using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;

namespace Ayikla.Imaging.Tests.Samples;

/// <summary>Bir dosyanın adından çıkarılan beklenti (Aşama 7.1, Task 1).</summary>
/// <param name="MediumExpected">Orta hassasiyette işaretlenmesi beklenen sebepler.</param>
/// <param name="HighOnly">Yalnızca Yüksek hassasiyette beklenen sebepler.</param>
/// <param name="MustNotAtMedium">Orta hassasiyette asla işaretlenmemesi gereken sebepler.</param>
public sealed record ShootLabel(
    string File,
    IReadOnlySet<CullReason> MediumExpected,
    IReadOnlySet<CullReason> HighOnly,
    IReadOnlySet<CullReason> MustNotAtMedium,
    bool FaceVisible);

/// <summary>Bir karenin değerlendirme satırı.</summary>
/// <param name="LargestFaceWidth">En büyük yüzün genişliği / kare genişliği (yüz yoksa null).</param>
/// <param name="TrueFaceFound">Elle işaretlenmiş yüz merkezini içeren bir yüz bulundu.</param>
/// <param name="FalseFaceCount">Elle işaretlenmiş yüz merkezini içermeyen yüz sayısı (yüzü görünmeyen karede hepsi).</param>
public sealed record LabeledRow(
    ShootLabel Label,
    IReadOnlyList<Finding> Findings,
    int FaceCount,
    int PlausibleFaceCount,
    bool TrueFaceFound,
    int FalseFaceCount,
    double? LargestFaceWidth,
    double? EyeOpenness,
    double? FaceSharpness,
    double Sharpness,
    double? FocusSharpness,
    double MeanLuma)
{
    public bool Flagged(CullReason reason) => Findings.Any(f => f.Reason == reason);
}

/// <summary>Etiketli setin bir hassasiyet ayarındaki sonucu.</summary>
public sealed class LabeledShootReport(CullSettings settings, IReadOnlyList<LabeledRow> rows)
{
    public CullSettings Settings { get; } = settings;

    public IReadOnlyList<LabeledRow> Rows { get; } = rows;

    public int FaceVisibleCount => Rows.Count(r => r.Label.FaceVisible);

    /// <summary>Yüzü görünen ve elle işaretlenmiş yüz merkezini içeren bir yüz bulunan kare sayısı.</summary>
    public int FacesFound => Rows.Count(r => r.Label.FaceVisible && r.TrueFaceFound);

    /// <summary>Gerçek yüz olmayan (çiçek, dekor, kazak) bulunan yüz sayısı.</summary>
    public int FalseFaces => Rows.Sum(r => r.FalseFaceCount);

    /// <summary>Tüm karelerdeki akla yatmayan yüz sayısı (dev ya da karenin alt %40'ında).</summary>
    public int ImplausibleFaces => Rows.Sum(r => r.FaceCount - r.PlausibleFaceCount);

    public int Hits(CullReason reason) => Rows.Count(r => Expected(r.Label, reason) && r.Flagged(reason));

    public int Misses(CullReason reason) => Rows.Count(r => Expected(r.Label, reason) && !r.Flagged(reason));

    /// <summary>Hiçbir hassasiyette beklenmeyen işaret.</summary>
    public int FalsePositives(CullReason reason) =>
        Rows.Count(r => r.Flagged(reason) && !r.Label.MediumExpected.Contains(reason) && !r.Label.HighOnly.Contains(reason));

    /// <summary>"Orta'da olmamalı" kuralını bozan işaretler (yalnızca Orta / Düşük ayarda anlamlıdır).</summary>
    public IReadOnlyList<string> MustNotViolations() =>
        Rows.SelectMany(r => r.Findings.Where(f => r.Label.MustNotAtMedium.Contains(f.Reason)).Select(f => $"{r.Label.File}: {f.Reason}"))
            .ToList();

    public IReadOnlyList<string> FlaggedFiles(CullReason reason) =>
        Rows.Where(r => r.Flagged(reason)).Select(r => r.Label.File).ToList();

    public string ToMarkdown()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(inv, $"## Hassasiyet: bulanık {Settings.Blurry.Sensitivity}, karanlık {Settings.Dark.Sensitivity}, patlak {Settings.Bright.Sensitivity}, göz {Settings.ClosedEyes.Sensitivity}");
        sb.AppendLine();
        foreach (var reason in new[] { CullReason.Blurry, CullReason.Dark, CullReason.Bright, CullReason.ClosedEyes })
        {
            sb.AppendLine(inv, $"- {reason}: isabet {Hits(reason)}, kaçan {Misses(reason)}, beklenmeyen {FalsePositives(reason)}");
        }

        sb.AppendLine(inv, $"- Yüz: {FacesFound} / {FaceVisibleCount} (sahte {FalseFaces}, akla yatmayan {ImplausibleFaces})");
        sb.AppendLine(inv, $"- Orta'da olmamalı ihlalleri: {string.Join("; ", MustNotViolations())}");
        sb.AppendLine();
        sb.AppendLine("| dosya | beklenen | sonuç | yüz | en büyük yüz | göz | yüz keskinliği | keskinlik | odak noktası | ortY |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var r in Rows)
        {
            var expected = string.Join(",", r.Label.MediumExpected) + (r.Label.HighOnly.Count > 0 ? $" (Y: {string.Join(",", r.Label.HighOnly)})" : string.Empty);
            var found = string.Join(", ", r.Findings.Select(f => string.Create(inv, $"{f.Reason} z={f.ZScore:F1}")));
            sb.AppendLine(inv, $"| {r.Label.File} | {expected} | {found} | {(r.TrueFaceFound ? "✓" : "–")} {r.FaceCount} (sahte {r.FalseFaceCount}) | {r.LargestFaceWidth:P0} | {r.EyeOpenness:F2} | {r.FaceSharpness:F0} | {r.Sharpness:F0} | {r.FocusSharpness:F2} | {r.MeanLuma:F0} |");
        }

        return sb.ToString();
    }

    private bool Expected(ShootLabel label, CullReason reason)
    {
        if (label.MediumExpected.Contains(reason))
        {
            return true;
        }

        var sensitivity = reason switch
        {
            CullReason.Blurry => Settings.Blurry.Sensitivity,
            CullReason.Dark => Settings.Dark.Sensitivity,
            CullReason.Bright => Settings.Bright.Sensitivity,
            CullReason.ClosedEyes => Settings.ClosedEyes.Sensitivity,
            _ => Sensitivity.Medium,
        };
        return sensitivity == Sensitivity.High && label.HighOnly.Contains(reason);
    }
}

/// <summary>
/// Kullanıcının etiketli gerçek çekimi (<c>tests/samples/ayiklama</c>, git dışı). Etiketler dosya adındadır
/// ("BULANIK3.JPG", "ÇOK KARANLIK NET1.JPG"...). Kareler süreç başına bir kez analiz edilir; her ayar yalnızca eşik
/// motorunu yeniden çalıştırır.
/// </summary>
public static partial class LabeledShoot
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly Lazy<IReadOnlyList<Analyzed>> Analyses = new(AnalyzeAll);

    /// <summary>
    /// Yüzü görünen karelerde yüzün yaklaşık merkezi (burun kökü), analiz çözünürlüğünde (uzun kenar 1024, yön düzeltilmiş).
    /// Elle işaretlendi ve kırpıntılarla doğrulandı (Aşama 7.1); bulunan yüz kutusu bu noktayı içermeli.
    /// </summary>
    private static readonly Dictionary<string, OpenCvSharp.Point> FaceCenters = new(StringComparer.Ordinal)
    {
        ["AĞIZ YÜZ YAMUK NET 5"] = new(519, 189),
        ["AĞIZ YÜZ YAMUK NET1"] = new(326, 326),
        ["AĞIZ YÜZ YAMUK NET2"] = new(326, 326),
        ["AĞIZ YÜZ YAMUK NET3"] = new(276, 331),
        ["AĞIZ YÜZ YAMUK NET4"] = new(528, 191),
        ["AĞIZ YÜZ YAMUK NET6"] = new(553, 228),
        ["AĞIZ YÜZ YAMUK NET7"] = new(496, 199),
        ["BULANIK1"] = new(492, 484),
        ["BULANIK2"] = new(359, 469),
        ["BULANIK3"] = new(505, 267),
        ["BULANIK4"] = new(382, 474),
        ["BULANIK5"] = new(452, 672),
        ["ELLER KOLLAR YÜZ KAPATMAMIŞ NET1"] = new(361, 392),
        ["GÖZ AÇIK NET1"] = new(376, 371),
        ["GÖZ AÇIK NET2"] = new(387, 341),
        ["GÖZ AÇIK NET3"] = new(442, 376),
        ["GÖZ AÇIK NET4"] = new(385, 372),
        ["GÖZ KAPALI NET1"] = new(361, 326),
        ["GÖZ KAPALI NET2"] = new(316, 321),
        ["GÖZ KAPALI NET3"] = new(321, 321),
        ["NET 1"] = new(505, 170),
        ["NET2"] = new(361, 442),
        ["YÜZÜ BELLİ OLAN NET1"] = new(515, 230),
        ["YÜZÜ BELLİ OLAN NET2"] = new(543, 181),
        ["ÇOK KARANLIK NET1"] = new(321, 299),
        ["ÇOK KARANLIK NET2"] = new(344, 326),
        ["ÇOK KARANLIK NET3"] = new(293, 300), // Aşama 26: çok karanlık karede yüz var; yerel model buluyor (önceki etiket yüzsüzdü). Kullanıcı 2026-12-23: karanlık ama net, Dark işaretlenmeli
        ["ÇOK PARLAK NET1"] = new(326, 331),
        ["ÇOK PARLAK NET2"] = new(281, 316),
        ["ÇOK PARLAK NET3"] = new(331, 321),
    };

    public static string Directory { get; } = Path.Combine(SampleFiles.Directory, "ayiklama");

    public static bool Available =>
        System.IO.Directory.Exists(Directory)
        && System.IO.Directory.EnumerateFiles(Directory, "*.jpg", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Any();

    /// <summary>Tüm kategoriler Yüksek hassasiyette.</summary>
    public static CullSettings High { get; } = CullSettings.Default with
    {
        Blurry = new CategorySettings(true, Sensitivity.High),
        Dark = new CategorySettings(true, Sensitivity.High),
        Bright = new CategorySettings(true, Sensitivity.High),
        ClosedEyes = new CategorySettings(true, Sensitivity.High),
    };

    public static ShootLabel Parse(string fileName)
    {
        var name = Spaces().Replace(Path.GetFileNameWithoutExtension(fileName).ToUpper(Turkish), " ").Trim();
        var number = NetNumber().Match(name) is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

        var medium = new HashSet<CullReason>();
        var high = new HashSet<CullReason>();
        var mustNot = new HashSet<CullReason>();

        var dark = name.StartsWith("ÇOK KARANLIK", StringComparison.Ordinal);
        var bright = name.StartsWith("ÇOK PARLAK", StringComparison.Ordinal);
        if (dark)
        {
            mustNot.Add(CullReason.Bright);
            if (number == 3)
            {
                medium.Add(CullReason.Dark);
            }
            else
            {
                high.Add(CullReason.Dark);
                mustNot.Add(CullReason.Dark);
            }
        }
        else if (bright)
        {
            mustNot.Add(CullReason.Dark);
            (number == 3 ? high : medium).Add(CullReason.Bright);
        }
        else
        {
            mustNot.Add(CullReason.Dark);
            mustNot.Add(CullReason.Bright);
        }

        if (name.StartsWith("BULANIK", StringComparison.Ordinal))
        {
            medium.Add(CullReason.Blurry);
        }

        if (name.StartsWith("GÖZ KAPALI", StringComparison.Ordinal))
        {
            medium.Add(CullReason.ClosedEyes);
        }
        else if (name.StartsWith("GÖZ AÇIK", StringComparison.Ordinal))
        {
            mustNot.Add(CullReason.ClosedEyes);
        }

        if (name.Contains("NET", StringComparison.Ordinal))
        {
            mustNot.Add(CullReason.Blurry);
        }

        var faceVisible = !(name.StartsWith("YÜZÜ BELLİ OLMAYAN", StringComparison.Ordinal)
            || name.StartsWith("ELLER KOLLAY YÜZ KAPATMIŞ", StringComparison.Ordinal)
            || (dark && number == 3));

        return new ShootLabel(Path.GetFileName(fileName), medium, high, mustNot, faceVisible);
    }

    public static LabeledShootReport Evaluate(CullSettings settings)
    {
        var analyses = Analyses.Value;
        var result = new ThresholdEngine().Run(analyses.Select(a => a.Metrics).ToList(), settings);
        var verdicts = result.Verdicts.ToDictionary(v => v.Path);

        var rows = analyses.Select(a =>
        {
            var frame = a.Frame;
            var plausible = frame.Faces.Count(f => Plausible(f, frame));
            var key = Spaces().Replace(Path.GetFileNameWithoutExtension(a.Path).ToUpper(Turkish), " ").Trim();
            var hasCenter = FaceCenters.TryGetValue(key, out var center);
            var trueFaces = hasCenter ? frame.Faces.Count(f => f.Bounds.Contains(center)) : 0;
            var largest = frame.Faces.OrderByDescending(f => f.Bounds.Width).FirstOrDefault();
            return new LabeledRow(
                Parse(a.Path),
                verdicts.TryGetValue(a.Path, out var v) ? v.Findings : [],
                frame.Faces.Count,
                plausible,
                trueFaces > 0,
                frame.Faces.Count - trueFaces,
                largest is null ? null : largest.Bounds.Width / (double)frame.Width,
                largest?.Eyes?.Openness,
                a.Metrics.FaceSharpness,
                a.Metrics.Sharpness,
                a.Metrics.FocusSharpness,
                a.Metrics.MeanLuma);
        }).ToList();

        return new LabeledShootReport(settings, rows);
    }

    /// <summary>Akla yatan yüz: karenin %60'ından dar ve merkezi karenin üst %60'ında.</summary>
    public static bool Plausible(FaceAnalysis face, FrameAnalysis frame)
    {
        var widthRatio = face.Bounds.Width / (double)frame.Width;
        var centerY = (face.Bounds.Y + (face.Bounds.Height / 2.0)) / frame.Height;
        return widthRatio <= 0.6 && centerY <= 0.6;
    }

    private static List<Analyzed> AnalyzeAll()
    {
        var files = System.IO.Directory
            .EnumerateFiles(Directory, "*.jpg", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            .Order(StringComparer.Ordinal)
            .ToList();
        var extractor = new JpegFilePreviewExtractor();
        var reader = new MetadataReader();
        var analyzer = ProductAnalyzer.Create();
        var results = new Analyzed[files.Count];
        Parallel.For(0, files.Count, i =>
        {
            var path = files[i];
            var meta = reader.Read(path) ?? PhotoMetadata.Empty;
            var preview = extractor.ExtractAsync(path, CancellationToken.None).GetAwaiter().GetResult();
            var frame = analyzer.Analyze(preview, meta.Orientation, meta.Focus).Analysis;
            results[i] = new Analyzed(path, frame, PhotoMetrics.From(path, frame, meta.CaptureTime));
        });

        return [.. results];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"NET\s*(\d+)")]
    private static partial Regex NetNumber();

    private sealed record Analyzed(string Path, FrameAnalysis Frame, PhotoMetrics Metrics);
}

/// <summary>Etiketli çekim yoksa atlanan test.</summary>
public sealed class LabeledShootFactAttribute : FactAttribute
{
    public LabeledShootFactAttribute()
    {
        if (!LabeledShoot.Available)
        {
            Skip = "Etiketli çekim yok: fotoğrafları tests/samples/ayiklama altına kopyalayın.";
        }
    }
}
