using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>Yüzün kare boyutuna göre normalize konumu (0–1); seri içinde aynı yüzü eşleştirmek için.</summary>
/// <param name="Openness">Göz açıklığı; null → yüz göz analizi için çok küçüktü.</param>
/// <param name="Appearance">Görünüm imzası (kişi eşleme, Aşama 15); eski önbellekte null.</param>
/// <param name="PersonName">Önemli kişiyle eşleşmişse adı (odaklı değerlendirmede doldurulur).</param>
/// <param name="ByModel">Açıklık yerel modelin göz kapağı noktalarından (Aşama 26); kural tabanlı ölçüyle aynı ölçekte değildir.</param>
/// <param name="RuleOpenness">Model yüzünde kural tabanlı ölçü de yapılabildiyse onun açıklığı (tekil işaret için ikinci kanıt).</param>
public sealed record FaceMetrics(
    double CenterX,
    double CenterY,
    double Width,
    double? Openness,
    FaceAppearance? Appearance = null,
    string? PersonName = null,
    bool ByModel = false,
    double? RuleOpenness = null);

/// <summary>Eşik motorunun bir kare için kullandığı, önbellekteki metrikler.</summary>
/// <param name="Path">Fotoğrafın birincil dosya yolu (kimlik).</param>
/// <param name="AbsoluteExposure">Aşama 3'ün mutlak uç değer bayrağı (Bölüm 5.3).</param>
/// <param name="DHash">Seri çekim gruplaması için parmak izi (Bölüm 5.6).</param>
/// <param name="Sharpness">Kare keskinliği: en keskin 3 hücrenin ortalaması, yüzden bağımsız (kareler arası karşılaştırılabilir).</param>
/// <param name="Faces">Yüzler; null veya boş = yüz yok.</param>
/// <param name="FaceSharpness">Yüz bölgesinin keskinliği (Bölüm 5.2.4); yalnız her üyesinde yüz olan seride karşılaştırılır.</param>
/// <param name="FocusSharpness">
/// Kameranın odak noktasındaki keskinlik (Aşama 23); kamera yazmadıysa ya da nokta ızgaradan tahminse (Nikon DSLR: pencere
/// konuya değil rastgele içeriğe düşebiliyor) null.
/// </param>
/// <param name="Camera">Kamera kimliği (model + gövde seri no; Aşama 30: saat farkı); bilinmiyorsa null.</param>
/// <param name="OverallSharpness">Karenin genelindeki netlik (Aşama 41, <see cref="Overall"/>); karanlık seride önerilen kare için.</param>
public sealed record PhotoMetrics(
    string Path,
    DateTime? CaptureTime,
    double Sharpness,
    BlurKind BlurKind,
    double MeanLuma,
    double ClippedRatio,
    double DarkRatio,
    ExposureFlag AbsoluteExposure,
    ulong DHash = 0,
    IReadOnlyList<FaceMetrics>? Faces = null,
    double? FaceSharpness = null,
    double? FocusSharpness = null,
    string? Camera = null,
    double? OverallSharpness = null)
{
    /// <summary>
    /// Odak haritası hücrelerinin geometrik ortalaması (+1: düz hücre sıfırlamasın). Birkaç hücredeki ışık izi az
    /// etkiler; karenin geneli bulanıksa düşer.
    /// </summary>
    public static double? Overall(IReadOnlyList<double> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        return cells.Count == 0 ? null : Math.Exp(cells.Average(c => Math.Log(c + 1)));
    }

    public static PhotoMetrics From(string path, FrameAnalysis frame, DateTime? captureTime, string? camera = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var width = Math.Max(1, frame.Width);
        var height = Math.Max(1, frame.Height);
        var faces = frame.Faces
            .Select(f => new FaceMetrics(
                (f.Bounds.X + (f.Bounds.Width / 2.0)) / width,
                (f.Bounds.Y + (f.Bounds.Height / 2.0)) / height,
                f.Bounds.Width / (double)width,
                f.Eyes?.Openness,
                f.Appearance,
                ByModel: f.ByModel,
                RuleOpenness: f.RuleOpenness))
            .ToList();

        // Kareler arası karşılaştırma (segment z-skoru, önerilen kare) yüz bulunup bulunmamasından bağımsız olmalı:
        // yüz ağırlıklı skor çoğunlukla düz tenden geldiği için yüz bulunan keskin kare düşük görünürdü.
        var cells = frame.Sharpness.CellScores;
        var frameSharpness = cells.Count > 0
            ? cells.OrderDescending().Take(3).Average()
            : frame.Sharpness.Score;

        return new PhotoMetrics(
            path,
            captureTime,
            frameSharpness,
            frame.Sharpness.Kind,
            frame.Exposure.MeanLuma,
            frame.Exposure.ClippedRatio,
            frame.Exposure.DarkRatio,
            frame.Exposure.Flag,
            frame.DHash,
            faces,
            frame.Sharpness.FaceScore,
            frame.Focus is { Approximate: false } focus ? focus.Score : null,
            camera,
            Overall(cells));
    }
}
