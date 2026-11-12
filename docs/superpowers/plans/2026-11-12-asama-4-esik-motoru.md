# Aşama 4: Eşik Motoru ve İnceleme Paneli — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Önbellekteki metrikleri çekim segmentlerine bölüp medyan / MAD robust z-skoruyla değerlendiren göreceli eşik motorunu; aday kareleri sebep, skor, güven ve açıklamayla gösteren sağ inceleme panelini; sol filtre panelini, ızgara rozetlerini ve hassasiyet kaydırıcılarını kurmak. Kaydırıcı değişince sonuç yeniden analiz olmadan < 100 ms'de güncellenir.

**Architecture:** Tüm karar mantığı Avalonia'dan bağımsız olarak Core'da (`Ayikla.Core.Review`) ve birim testli: `RobustStats` → `ShotSegmenter` → `ThresholdEngine : IThresholdEngine` → `ReviewSession` (kullanıcı kararları Tut / Ele, sebep grupları, filtre sayıları, "Tümünü onayla"). App katmanı ince: `ReviewViewModel` analiz bitince karolardan `PhotoMetrics` toplar, oturumu çalıştırır, karo durumlarını ve panel satırlarını yeniler; ayar değişikliği yalnızca oturumu yeniden değerlendirir (analiz hattına dokunmaz).

**Tech Stack:** mevcut yığın; yeni paket yok.

**Spec:** `CLAUDE.md` (Bölüm 2.4–2.5, 4 (`IThresholdEngine`), 5.2.5–5.2.7, 5.3, 6, 9.2, 9.3 (ızgara hücresi, sağ panel, ayarlar), 10 / Aşama 4, 11 (eşik motoru testi))

## Global Constraints

- Önceki aşamaların kısıtları geçerli (net10.0, Avalonia 11.3.x, ML yok, `File.Delete` yok, kaynak salt okunur, kültürden bağımsız karşılaştırma). Bu aşamada **hiçbir dosyaya işlem yapılmaz**; Tut / Ele kararları yalnızca bellekte tutulur (uygulama Aşama 6).
- Segment: çekim zamanları arasında **15 dakikadan uzun** boşluk (tam 15 dk aynı segment) yeni segment başlatır; **30 kareden az** segment komşusuyla birleşir. Boşluk süresi ayardan değiştirilebilir.
- Robust z: `z = (x − medyan) / (1,4826 × MAD)`; MAD sıfırsa epsilon (bkz. Task 1 ölçek tabanı).
- Keskinlikte `log(skor)` kullanılır (Bölüm 5.2.7); aday: `z < −k`. Parlaklıkta aday: `|z| > k` **ve** ek olarak parlak tarafta `patlakOran > 0,02`, karanlık tarafta `karanlıkOran > 0,20`.
- `k`: Düşük **3,5** · Orta (varsayılan) **2,5** · Yüksek **1,8**.
- Mutlak uç değerler (Aşama 3 bayrağı: `patlakOran > 0,08`; `karanlıkOran > 0,45` veya `ortParlaklık < 25`) göreceli kuraldan bağımsız her zaman işaretlenir; **ancak** segmentin çoğunluğu (> %50) aynı mutlak bayrağı taşıyorsa (bilinçli low-key / high-key) o segmentte mutlak bayrak kullanılmaz, göreceli kural geçerlidir.
- Kaydırıcı değişince yeniden analiz yok; değerlendirme 5.000 karede **< 100 ms**.
- `Verdict`: dosya, sebep(ler), ham skor, z-skoru, güven (Yüksek / Orta / Düşük), açıklama metni ("Keskinlik bu segmentin %94'ünden düşük").
- Renkler / tema Bölüm 9.1; simgeler Lucide. Kullanıcıya görünen metinler Türkçe.

## Review Focus

1. **EXIF çekim zamanı olmayan kareler** (telefon / web JPEG'i, silinmiş EXIF): segmentleme çökmeden ayrı bir zaman sırası dışı segment oluşturur, küçükse komşuyla birleşir. → Task 2 testi.
2. **Çok küçük set** (1, 2 ya da < 30 kare): istisna yok, NaN yok, göreceli kural kimseyi işaretlemez; mutlak bayraklar çalışır. → Task 3 testi.
3. **MAD = 0** (aynı kareler, tamamı siyah set): sıfıra bölme / NaN yok, set toptan işaretlenmez; tek gerçek aykırı yine bulunur. → Task 3 testi.
4. **Low-key / high-key segment** (konser, gece, kar): karelerin çoğu mutlak karanlık / patlak olsa bile toptan "Karanlık" / "Patlak" listelenmez. → Task 3 testi.
5. **Kaydırıcı değişince kullanıcı kararları**: elle verilen Tut / Ele kararları korunur; elenmiş ama artık eşiğe takılmayan kare kaybolmaz, "Elle elenen" grubunda görünür. → Task 4 testi.

---

### Task 1: Eşik modelleri, robust istatistik, Türkçe yüzde eki

**Files:**
- Create: `src/Ayikla.Core/Review/CullSettings.cs`, `PhotoMetrics.cs`, `Verdict.cs`, `RobustStats.cs`, `TurkishText.cs`
- Test: `tests/Ayikla.Core.Tests/Review/RobustStatsTests.cs`, `TurkishTextTests.cs`, `CullSettingsTests.cs`

**Interfaces (Produces):**
```csharp
namespace Ayikla.Core.Review;
public enum Sensitivity { Low, Medium, High }
public sealed record CategorySettings(bool Enabled, Sensitivity Sensitivity);
public sealed record CullSettings(CategorySettings Blurry, CategorySettings Dark, CategorySettings Bright, TimeSpan SegmentGap)
{ public static CullSettings Default { get; } /* üçü (true, Medium), 15 dk */ }
public static class SensitivityExtensions { public static double K(this Sensitivity s); } // 3.5 / 2.5 / 1.8
public sealed record PhotoMetrics(string Path, DateTime? CaptureTime, double Sharpness, BlurKind BlurKind,
    double MeanLuma, double ClippedRatio, double DarkRatio, ExposureFlag AbsoluteExposure)
{ public static PhotoMetrics From(string path, FrameAnalysis frame, DateTime? captureTime); }
public enum CullReason { Blurry, Dark, Bright }          // Aşama 5: ClosedEyes, Similar
public enum Confidence { Low, Medium, High }
/// RawScore: keskinlikte ham skor, parlaklıkta MeanLuma. ZScore: keskinlikte log uzayında.
/// Severity: segmentteki diğer karelerden bu kareden "daha iyi" olanların oranı (0–1; tek kareli segmentte 0).
public sealed record Finding(CullReason Reason, double RawScore, double ZScore, double Severity, Confidence Confidence,
    bool IsAbsolute, BlurKind? BlurKind, string Explanation);
public sealed record Verdict(string Path, int Segment, IReadOnlyList<Finding> Findings); // Findings sırası: Blurry, Dark, Bright
public interface IThresholdEngine { IReadOnlyList<Verdict> Evaluate(IReadOnlyList<PhotoMetrics> batch, CullSettings s); }
public static class RobustStats
{
    public const double MadScale = 1.4826;
    public static double Median(Span<double> values);                        // yerinde sıralar; çift sayıda ortadaki ikisinin ortalaması
    public static double Mad(ReadOnlySpan<double> values, double median);
    public static double ZScore(double x, double median, double mad, double floor); // (x − medyan) / max(1,4826·MAD, floor)
}
public static class TurkishText { public static string PercentAblative(int percent); } // 94 → "%94'ünden"
```

- [ ] **Step 1: Failing testler:**
  - `Median([1,2,3,4,100]) == 3`, `Median([4,1,3,2]) == 2.5`, `Mad([1,2,3,4,100], 3) == 1`, `ZScore(100, 3, 1, 0.05) ≈ 97 / 1.4826` (6 basamak), `ZScore(10, 10, 0, 0.05) == 0`, `ZScore(9, 10, 0, 0.05) == -20` (taban devrede, sonsuz yok).
  - `Sensitivity.Low.K() == 3.5`, `Medium == 2.5`, `High == 1.8`; `CullSettings.Default` üç kategori açık + Orta, boşluk 15 dk.
  - `PercentAblative`: 94 → `%94'ünden`, 96 → `%96'sından`, 99 → `%99'undan`, 100 → `%100'ünden`, 0 → `%0'ından`, 10 → `%10'undan`, 40 → `%40'ından`, 50 → `%50'sinden`, 63 → `%63'ünden`, 70 → `%70'inden`, 72 → `%72'sinden`, 81 → `%81'inden`, 85 → `%85'inden`; aralık dışı → `ArgumentOutOfRangeException`.
  - `PhotoMetrics.From` alanları `FrameAnalysis`'ten birebir kopyalar (`AbsoluteExposure = frame.Exposure.Flag`).
- [ ] **Step 2:** FAIL (tipler yok).
- [ ] **Step 3: Uygula.** Ek tablosu son okunan sözcüğe göre (yüzde + iyelik + ayrılma eki): 100 → `'ünden`; birler basamağı 1–9: `'inden, 'sinden, 'ünden, 'ünden, 'inden, 'sından, 'sinden, 'inden, 'undan`; birler 0 iken onlar 0–9 (0, 10, …, 90): `'ından, 'undan, 'sinden, 'undan, 'ından, 'sinden, 'ından, 'inden, 'inden, 'ından`.
- [ ] **Step 4:** PASS. Commit: `feat(core): eşik modelleri ve robust istatistik`.

---

### Task 2: Çekim segmentleme

**Files:**
- Create: `src/Ayikla.Core/Review/ShotSegmenter.cs`
- Test: `tests/Ayikla.Core.Tests/Review/ShotSegmenterTests.cs`

**Interfaces (Produces):**
```csharp
public static class ShotSegmenter
{
    public const int MinSegmentSize = 30;
    /// Girdi dizinlerinden oluşan segmentler; her segment çekim zamanına göre (eşitlikte girdi sırası) sıralı.
    public static IReadOnlyList<IReadOnlyList<int>> Segment(IReadOnlyList<DateTime?> captureTimes, TimeSpan gap);
}
```
Kural: zamanlı kareler zamana göre sıralanır, ardışık fark `> gap` ise bölünür. Zamansız kareler girdi sırasıyla en sonda ayrı bir segment olur. Ardından, segment sayısı > 1 ve en küçük segment < 30 olduğu sürece: en küçük segment (eşitlikte ilki) zaman boşluğu daha kısa olan komşusuyla birleşir (tek komşusu varsa onunla; zamansız segmentin tek komşusu öncekidir).

- [ ] **Step 1: Failing testler:** 60 kare (1 sn arayla) + 40 dk boşluk + 60 kare → boyutlar `[60, 60]`; aynı kurgu tam **15 dk** boşlukla → `[120]`; 60 + 40 dk + 10 + 20 dk + 60 → `[60, 70]` (10'luk segment daha yakın olan sonrakiyle birleşir); toplam 20 kare, aralarında 1 saatlik boşluklar → `[20]`; hepsi `null` (45 kare) → tek segment, dizinler `0..44` sırayla; 50 zamanlı + 40 zamansız → `[50, 40]`; 50 zamanlı + 5 zamansız → `[55]`; ters sıralı girdi → segment dizinleri zamana göre artan; boş girdi → boş liste.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(core): çekim segmentleme`.

---

### Task 3: Göreceli eşik motoru

**Files:**
- Create: `src/Ayikla.Core/Review/ThresholdEngine.cs`, `FindingText.cs`
- Test: `tests/Ayikla.Core.Tests/Review/ThresholdEngineTests.cs`, `FindingTextTests.cs`

**Interfaces:**
- Consumes: Task 1 tipleri, `ShotSegmenter.Segment`.
- Produces: `public sealed class ThresholdEngine : IThresholdEngine` (durumsuz); sabitler `SharpnessLogFloor = 0.05`, `LumaFloor = 1.0`, `RelativeClippedMin = 0.02`, `RelativeDarkMin = 0.20`, `HighConfidenceZ = 3.5`, `MediumConfidenceZ = 2.5`. `public static class FindingText { string Title(Finding f); string Confidence(Confidence c); string GroupTitle(CullReason r); }`.

Algoritma (her segment için ayrı): `log(Sharpness + 1)` ve `MeanLuma` için medyan / MAD; ölçek `max(1,4826·MAD, taban)`. Bulanık: `z < −k`. Karanlık: (`z < −k` ve `DarkRatio > 0,20`) veya (`AbsoluteExposure == Underexposed` ve segment low-key değil). Patlak: (`z > k` ve `ClippedRatio > 0,02`) veya (`Overexposed` ve segment high-key değil). Low-key / high-key: segmentte ilgili mutlak bayrağı taşıyan oran > 0,5. Kategori kapalıysa o sebep hiç üretilmez (mutlak dahil). Güven: mutlak → Yüksek; aksi halde `|z| ≥ 3,5` Yüksek, `≥ 2,5` Orta, değilse Düşük. Severity = daha iyi diğer kare sayısı / (n − 1). Açıklama metinleri (yüzde `Math.Round(Severity·100)`):
- Bulanık: `Keskinlik bu segmentin {PercentAblative(p)} düşük`
- Karanlık göreceli: `Parlaklık bu segmentin {…} düşük`; Patlak göreceli: `Parlaklık bu segmentin {…} yüksek`
- Mutlak karanlık: `DarkRatio > 0,45` ise `Karanlık piksel oranı %52 (sınır %45)`, değilse `Ortalama parlaklık 18 (sınır 25)`; mutlak patlak: `Patlamış piksel oranı %10 (sınır %8)`. Hem mutlak hem göreceli tutan sebepte mutlak metin kullanılır.
- `FindingText.Title`: `Bulanık · hareket` / `Bulanık · odak dışı` / `Karanlık` / `Patlak`; `Confidence`: `Yüksek güven` / `Orta güven` / `Düşük güven`; `GroupTitle`: `Bulanık` / `Karanlık` / `Patlak`.

- [ ] **Step 1: Failing testler** (yardımcı: 198 taban kare, aynı gün 1 sn arayla; log keskinlik ofseti `(i % 11 − 5)·0,1` etrafında `ln 500` → medyan sabit, MAD 0,3, ölçek 0,44478; parlaklık `120 + (i % 11 − 5)·2` → MAD 6):
  - `Sensitivity_controls_which_outliers_are_flagged`: z = −2, −3, −4 olan üç bulanık aykırı; Yüksek üçünü, Orta −3 ve −4'ü, Düşük yalnız −4'ü işaretler; dönen `ZScore` değerleri ±0,01 içinde.
  - `Confidence_follows_z_bands`: −4 → High, −3 → Medium, −2 → Low (Yüksek hassasiyette).
  - `Explanation_states_percentile`: −4 → `Keskinlik bu segmentin %100'ünden düşük`; −2 → `Keskinlik bu segmentin %99'undan düşük`; `Severity` −4 için 1,0.
  - `Dark_needs_dark_ratio_and_bright_needs_clipped_ratio`: z = −4 parlaklık + `DarkRatio 0,25` → Dark; aynı z + `0,10` → yok. z = +4 + `ClippedRatio 0,03` → Bright; + `0,01` → yok.
  - `Absolute_flags_apply_at_low_sensitivity`: medyan parlaklıkta `Overexposed`, `ClippedRatio 0,10` → Bright, `IsAbsolute`, High, `Patlamış piksel oranı %10 (sınır %8)`; `Underexposed` + `DarkRatio 0,52` → `Karanlık piksel oranı %52 (sınır %45)`; `Underexposed` + `DarkRatio 0,10`, `MeanLuma 18` → `Ortalama parlaklık 18 (sınır 25)`.
  - `Low_key_segment_is_not_flagged_wholesale`: 100 karenin 70'i `Underexposed` (luma ≈ 20, dark 0,5) → bu 70 karenin hiçbiri Dark değil; simetrik `High_key_segment_is_not_flagged_wholesale`.
  - `Segments_are_judged_separately`: 100 gece karesi (luma ≈ 40) + 40 dk + 100 gündüz (luma ≈ 150) → hiç Dark / Bright yok.
  - `Disabled_category_produces_nothing`: Blurry kapalı → −4 aykırı işaretlenmez; Bright kapalı → mutlak `Overexposed` işaretlenmez.
  - `Zero_mad_is_safe`: 50 özdeş kare → verdict yok; + yarı keskinlikte 1 kare → Blurry, `double.IsFinite(z)`.
  - `Tiny_sets_do_not_throw`: 1 ve 2 kare → göreceli verdict yok; 1 kare `Overexposed` → Bright.
  - `Untimed_frames_are_evaluated`: hepsi `CaptureTime = null` → −4 aykırı bulunur.
  - `Evaluates_10000_frames_under_100ms`: 10.000 kare / 3 segment, ısınmadan sonra 5 ölçümün medyanı < 100 ms.
  - `FindingText`: başlık / güven metinleri yukarıdaki gibi.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS (tüm Core). Commit: `feat(core): göreceli eşik motoru`.

---

### Task 4: İnceleme oturumu (kararlar, gruplar, filtreler)

**Files:**
- Create: `src/Ayikla.Core/Review/ReviewSession.cs`
- Test: `tests/Ayikla.Core.Tests/Review/ReviewSessionTests.cs`

**Interfaces (Produces):**
```csharp
public enum ReviewDecision { None, Keep, Reject }
public enum ReviewGroupKind { Blurry, Dark, Bright, OtherRejected }
public sealed record ReviewEntry(string Path, Finding? Finding);          // OtherRejected'da Finding null
public sealed record ReviewGroup(ReviewGroupKind Kind, IReadOnlyList<ReviewEntry> Entries);
public sealed class ReviewSession
{
    public ReviewSession(IThresholdEngine engine);
    public CullSettings Settings { get; }
    public IReadOnlyList<Verdict> Verdicts { get; }
    public IReadOnlyList<ReviewGroup> Groups { get; }     // sıra Blurry, Dark, Bright, OtherRejected; boş grup yok
    public int RejectedCount { get; }
    public void SetMetrics(IReadOnlyList<PhotoMetrics> metrics); // değerlendirir; kararlar korunur
    public void UpdateSettings(CullSettings settings);            // yalnızca yeniden değerlendirir
    public Verdict? GetVerdict(string path);
    public ReviewDecision GetDecision(string path);
    public void SetDecision(string path, ReviewDecision decision);
    public void SetGroupDecision(ReviewGroupKind kind, ReviewDecision decision);
    public int ApproveAll();                                      // kararsız her aday → Reject; sayıyı döner
    public bool Matches(string path, CullReason reason);
    public int Count(CullReason reason);
}
```
Yollar `OrdinalIgnoreCase`. Grup içi sıra: güven azalan, `|z|` azalan, yol. OtherRejected: `Reject` kararı olup verdict'i olmayan kareler, metrik sırasıyla.

- [ ] **Step 1: Failing testler:** hem bulanık hem karanlık kare iki grupta görünür, `Count(Blurry)` ve `Count(Dark)` ikisini de sayar; grup sırası ve boş grubun olmaması; grup içi sıralama; `ApproveAll` kararsız adayları elenir yapar, `Keep` olanlara dokunmaz, sayıyı döner; `SetGroupDecision(Blurry, Keep)` yalnız o gruptakileri etkiler; **`Decisions_survive_settings_change`**: Yüksek'te işaretlenen kareye `Reject`, Düşük'e geçince verdict'i yok → karar `Reject` kalır, `OtherRejected` grubunda; `Keep` verilen kare eşik dışı kalınca hiçbir grupta yok; `SetDecision(path, None)` OtherRejected'dan çıkarır; büyük / küçük harf farklı yol aynı karar; `RejectedCount`; 5.000 karede `UpdateSettings` + `Groups` okuması < 100 ms.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(core): inceleme oturumu ve kararlar`.

---

### Task 5: Izgara rozetleri, seçim ve sol filtre paneli (App)

**Files:**
- Create: `src/Ayikla.App/ViewModels/ReviewViewModel.cs`, `FilterOptionViewModel.cs`, `src/Ayikla.App/Views/FilterPanel.axaml(.cs)`
- Modify: `PhotoTileViewModel.cs`, `MainWindowViewModel.cs`, `App.axaml.cs`, `Views/MainWindow.axaml`, `Views/PhotoGrid.axaml(.cs)`, `Theme/Icons.axaml`, `Theme/Styles.axaml`

**Interfaces:**
- Consumes: `ReviewSession`, `ThresholdEngine`, `PhotoMetrics.From`, `FindingText`.
- Produces:
  - `PhotoTileViewModel`: `Realize()` / `Release()` **sayaçlı** (ızgara ve panel aynı karoyu paylaşır; sayaç 0'a inince bitmap bırakılır), `ReleaseAll()` (liste değişince); `PhotoMetadata? Metadata`; gözlemlenebilir `Verdict? Verdict`, `ReviewDecision Decision`, `bool IsSelected`; türetilmiş `IsBlurry`, `IsDark`, `IsBright`, `IsRejected`, `IsKept`.
  - `ReviewViewModel(IThresholdEngine engine, IAppLog log)`: `Load(IReadOnlyList<PhotoTileViewModel> tiles)`, `Evaluate()`, `IReadOnlyList<PhotoTileViewModel> VisibleTiles`, `IReadOnlyList<FilterOptionViewModel> Filters`, `FilterOptionViewModel SelectedFilter`, `bool IsEvaluated`, `Select(PhotoTileViewModel)`, `event Action<PhotoTileViewModel>? BringIntoViewRequested`.
  - `FilterOptionViewModel`: `Label`, `Icon` (geometri kaynak anahtarı), `int? Count`, `bool IsAvailable`, `CullReason? Reason` (null = Tümü), `bool IsSelected`.
  - `MainWindowViewModel(IFileDiscoveryService, IThumbnailService, IAnalysisPipeline, IThresholdEngine, IAppLog)`, `ReviewViewModel Review`.

Kararlar:
- **Değerlendirme zamanı:** son toplu bildirim (`IsFinal`) `Apply` içinde uygulandıktan hemen sonra `Review.Evaluate()`; `Cancelled` sonucunda (son bildirim gelmez) `Dispatcher.UIThread.Post` ile — bekleyen bildirimlerden sonra sıraya girer — ve `run == _analysisRun` ise. Analiz sürerken değerlendirme yok (sonuçlar oynamasın). Yalnız `Analysis != null` olan karolar metriğe girer.
- **Rozetler** (küçük resmin sol altında, `#CC161616` zeminli 20 px çipler, simge 14 px `WarningBrush`): Bulanık → Lucide `focus`, Patlak → `sun`, Karanlık → `moon`. Elenen karo: resim opaklığı 0,4 + kırmızı `x` çipi; tutulan: yeşil `check` çipi. Seçili karo: 2 px `AccentBrush` çerçeve. Tıklama seçer.
- **Sol panel** (200 px, `PanelBrush`): Tümü (`layout-grid`, karo sayısı), Bulanık, Karanlık, Patlak (sayılar `Count`; değerlendirme yoksa sayı gösterilmez), ayraç, Göz kapalı (`eye`), Benzer (`layers`), Önerilen (`star`) — bu üçü pasif, ipucu "Yakında". Seçili seçenek `SurfaceBrush` zemin + vurgu metni. Filtre `VisibleTiles`'ı yeniden kurar, karo sırası korunur.
- **İpucu:** "hareket yönlü" satırı kaldırılır; bunun yerine her bulgu için `{FindingText.Title} — {Explanation}` satırı (Aşama 3 ertelenen bulgusu kapanır).
- `Tiles` / `HasItems` değişmez; ızgara `Review.VisibleTiles`'a bağlanır.

- [ ] **Step 1:** Uygula (XAML / VM, birim testi yok — mantık Task 3–4'te test edildi; ledger'a ruling).
- [ ] **Step 2: Doğrula:** `dotnet build -c Release` 0 hata / 0 uyarı; tüm testler yeşil; uygulama `olcek5000` klasörüyle açılır, ekran görüntüsünde rozetler, sol panel sayıları, bir filtre seçiliyken ızgara.
- [ ] **Step 3:** Commit: `feat(app): ızgara rozetleri ve filtre paneli`.

---

### Task 6: Sağ inceleme paneli (App)

**Files:**
- Create: `src/Ayikla.App/ViewModels/ReviewRows.cs` (`ReviewHeaderRow`, `ReviewItemRow`), `src/Ayikla.App/Views/ReviewPanel.axaml(.cs)`
- Modify: `ReviewViewModel.cs`, `Views/MainWindow.axaml`, `Theme/Styles.axaml`, `Theme/Icons.axaml`

**Interfaces:**
- Consumes: `ReviewSession.Groups / SetDecision / SetGroupDecision / ApproveAll / RejectedCount`, `FindingText`.
- Produces: `ReviewViewModel.Rows` (düz, sanallaştırılmış liste: başlık ve öğe satırları), `Summary`, `ApproveAllCommand`; `ReviewHeaderRow(Kind, Title, Count, IsExpanded)` + `ToggleCommand`, `RejectAllCommand`, `KeepAllCommand`; `ReviewItemRow(Tile, Finding?)` + `Title`, `ConfidenceLabel`, `Severity`, `Explanation`, `KeepCommand`, `RejectCommand` (etkin karara tekrar basmak kararı `None` yapar).

Düzen (340 px, `PanelBrush`, sol kenarlık): üstte "İnceleme" başlığı, özet `87 bulanık · 31 karanlık · 12 patlak · 37 elenecek`, `Tümünü onayla` (accent; kararsız tüm adayları elenir yapar). Grup başlığı: `Bulanık (87)`, açılır / kapanır, `Tümünü ele` / `Tümünü tut`. "Elle elenen" grubu başlığı `Elle elenen (n)`. Öğe: 64 px küçük resim (karo `Realize`/`Release`, `ContainerPrepared`/`ContainerClearing` ile), ad, başlık + güven çipi, şiddet çubuğu (`Severity`, `RejectBrush`), açıklama, `Tut` / `Ele` düğmeleri (etkin olan yeşil / kırmızı). Öğeye tıklamak karoyu seçer ve ızgarada görünür yapar (filtre dışındaysa filtre Tümü'ne döner). Analiz bitmeden: "Analiz bitince sorunlu kareler burada listelenir."; aday yoksa: "Sorunlu kare bulunamadı. Hassasiyeti artırmayı deneyebilirsiniz.".

- [ ] **Step 1:** Uygula. **Step 2: Doğrula:** derleme 0 / 0, testler yeşil; ekran görüntüsünde gruplar, öğe satırları, bir Ele / Tut sonrası ızgarada karartma ve özet sayısının değişmesi; 5.000 karede panel kaydırması akıcı (sanallaştırma).
- [ ] **Step 3:** Commit: `feat(app): sağ inceleme paneli`.

---

### Task 7: Hassasiyet ayarları ve kabul ölçümü (App)

**Files:**
- Create: `src/Ayikla.App/Views/SettingsFlyout.axaml(.cs)` (veya `MainWindow.axaml` içinde `Flyout`)
- Modify: `ReviewViewModel.cs`, `Views/MainWindow.axaml` (Ayarlar düğmesi etkin)

**Interfaces:**
- Produces: `ReviewViewModel` üzerinde `BlurEnabled`, `BlurSensitivity`, `DarkEnabled`, `DarkSensitivity`, `BrightEnabled`, `BrightSensitivity` (int 0 = Düşük, 1 = Orta, 2 = Yüksek), `SegmentGapMinutes` (1–240, varsayılan 15); her değişiklik `ReviewSession.UpdateSettings` + yenileme; süre `IAppLog.Info("Eşikler güncellendi: {n} kare, {c} aday, {ms} ms")` ile günlüğe.

Ayarlar açılır paneli: kategori başına satır — ad, `ToggleSwitch`, 3 konumlu `Slider` (`IsSnapToTickEnabled`, `TickFrequency 1`) ve seçili düzey metni (`Düşük` / `Orta` / `Yüksek`); pasif "Göz kapalı" ve "Benzer kare" satırları ("Yakında"); `Segment boşluğu` `NumericUpDown` (dk) ve açıklama "Çekim zamanları arasında bu süreden uzun boşluk yeni bir bölüm başlatır." Ayarlar bu aşamada kalıcı değil (Aşama 7).

- [ ] **Step 1:** Uygula. **Step 2: Kabul ölçümü:** 5.004 karelik önbellekli set açılır; her kaydırıcı Düşük ↔ Yüksek oynatılır; günlükteki süreler < 100 ms; analiz hattının çalışmadığı (ilerleme çubuğu görünmez, günlükte analiz satırı yok) doğrulanır; ayar paneli açıkken ekran görüntüsü, Düşük ve Yüksek'te aday sayısı farkı raporlanır.
- [ ] **Step 3:** Derleme 0 / 0, tüm testler yeşil, `src/` içinde yasak API taraması temiz. Commit: `feat(app): hassasiyet ayarları`.
