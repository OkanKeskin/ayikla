# Aşama 5: Seri Çekim Gruplama ve Göz Durumu — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Kural tabanlı yüz bölgesi bulma ve göz açıklık skorunu analiz hattına eklemek; dHash + çekim zamanıyla seri çekim gruplarını kurup her grupta önerilen kareyi seçmek; "Göz kapalı (olası)" ve "Benzer" sebeplerini eşik motoruna, filtrelere, panele ve ayarlara bağlamak; seri grubunu yan yana gösteren karşılaştırma görünümünü eklemek.

**Architecture:** Imaging'e `FaceRegionFinder : IFaceRegionFinder` (YCrCb ten maskesi → morfoloji → bağlı bileşenler → göz boşluğu onayı) ve `EyeStateAnalyzer : IEyeStateAnalyzer` (sklera, koyu blob, HoughCircles, dikey profil) eklenir. `FrameAnalyzer` yüzleri 1024 px karede bulur, keskinliğe yüz ağırlığını verir, genişliği ≥ 60 px yüz varsa önizlemeyi tam çözünürlükte bir kez daha çözüp gözleri oradan kırpar. Sonuçlar `FrameAnalysis.Faces` olarak önbelleğe (şema v3, `AnalysisVersion = 2`) yazılır. Core'da `BurstGrouper` grupları ve önerilen kareyi, `ThresholdEngine` göz ve benzer bulgularını üretir; `ReviewSession` yeni grupları, önerilen kareleri ve "göz tek başına eleme sebebi değildir" kuralını taşır.

**Tech Stack:** mevcut yığın; yeni paket yok. **Eğitilmiş model yok** (Haar/LBP cascade, DNN, ONNX, dlib, MediaPipe, ML.NET yasak).

**Spec:** `CLAUDE.md` (Bölüm 2.1, 4 (`IFaceRegionFinder`, `IEyeStateAnalyzer`), 5.2.4, 5.4, 5.5, 5.6, 9.3 (karşılaştırma görünümü, ayarlar), 10 / Aşama 5)

## Global Constraints

- Önceki aşamaların kısıtları geçerli (net10.0, Avalonia 11.3.x, `File.Delete` yok, kaynak salt okunur, `Mat` her zaman `using`, Türkçe arayüz metni, dosyalara işlem yok).
- **Model dosyası ve dedektör API'si yok:** `CascadeClassifier`, `Cv2.Dnn`, `FaceDetectorYN`, `.onnx/.pb/.caffemodel/.tflite/.dat`, `haarcascade*/lbpcascade*` hiçbir yerde olmaz (Task 8 testi ile doğrulanır).
- Ten maskesi: `133 ≤ Cr ≤ 173`, `77 ≤ Cb ≤ 127`; değerler `FaceDetectionOptions` kaydında (arayüzden değiştirme Aşama 7, ruling).
- Yüz adayı: alan > görüntünün **%0,5**'i, yükseklik / genişlik **1,0–1,8**, elips doluluk > **0,5**; üst yarıda yatayda simetrik, benzer büyüklükte **en az iki ten olmayan boşluk**, boşluk merkezleri arası mesafe yüz genişliğinin **%25–55**'i.
- Yüz genişliği analiz çözünürlüğünde **< 60 px** ise göz analizi yapılmaz (yüz keskinlik için kullanılır).
- Göz bölgeleri **tam çözünürlüklü önizlemeden** kırpılır. Sklera: HSV `S < 50` ve `V > 160`. Koyu blob yüksekliği genişliğinin **≥ %25**'i açık göz lehine. HoughCircles ek kanıt.
- Göreceli göz kuralı: aynı seri grubunda konumla eşleşen yüzün açıklığı gruptaki en yüksek açıklığın **%50**'sinin altındaysa "göz kapalı (olası)". Grupsuz / eşleşmeyen yüzde yalnızca açıklık **< 0,15** işaretlenir ve **düşük güven** taşır. Göz sonucu **asla tek başına otomatik eleme sebebi değildir**: "Tümünü onayla" yalnız göz bulgusu olan kareyi elemez.
- Seri grubu: Hamming **≤ 10** ve `DateTimeOriginal + SubSec` farkı **≤ 3 sn**. Önerilen kare: önce göz durumu, sonra keskinlik, sonra pozlama. "Benzer" kategorisi **varsayılan kapalı**.
- Bilinen sınırlamalar arayüzde bilgi metni olarak: güneş gözlüğü, profil yüz, çok küçük yüz, karışık ışıkta ten rengi kayması.
- Hedef korunur: 1.000 RAW < 60 sn (benchmark yeniden ölçülür).

## Review Focus

1. **Yüzsüz kareler** (manzara, ürün): göz bulgusu yok, tam çözünürlüklü ikinci çözme yapılmaz (hız korunur). → Task 4 testi.
2. **Ten renginde yüz olmayan yüzeyler** (ahşap, kum, duvar, ten rengi kumaş): göz boşluğu onayı olmadan yüz sayılmaz. → Task 2 testi.
3. **Çekim zamanı olmayan seri:** gruplanmaz, çökmez; göz için yalnız mutlak (düşük güven) kural çalışır. → Task 5 testi.
4. **Seride yüzü eşleşmeyen kare** (özne döndü, kadraj kaydı): eşleşmeyen yüz göreceli kurala sokulmaz, tekil kurala düşer. → Task 6 testi.
5. **"Tümünü onayla" ve göz:** yalnız "Göz kapalı (olası)" bulgusu olan kare elenmez; başka sebebi de varsa elenir. → Task 6 testi.

---

### Task 1: Yüz / göz modelleri, arayüzler, metrikler

**Files:**
- Modify: `src/Ayikla.Core/Analysis/AnalysisModels.cs` (`FrameAnalysis` + `Faces`, `AnalysisVersion.Current = 2`), `AnalyzerInterfaces.cs`, `src/Ayikla.Core/Review/PhotoMetrics.cs`
- Create: `src/Ayikla.Core/Analysis/FaceModels.cs`
- Test: `tests/Ayikla.Core.Tests/Analysis/FaceModelsTests.cs`, `Review/CullSettingsTests.cs` (güncelle)

**Interfaces (Produces):**
```csharp
namespace Ayikla.Core.Analysis;
public sealed record FaceDetectionOptions(int CrMin = 133, int CrMax = 173, int CbMin = 77, int CbMax = 127,
    double MinAreaRatio = 0.005, double MinAspect = 1.0, double MaxAspect = 1.8, double MinFill = 0.5,
    double MinEyeGap = 0.25, double MaxEyeGap = 0.55, int MinEyeAnalysisWidth = 60);
/// Koordinatlar onu üreten karenin pikselleri; Scale ile başka çözünürlüğe taşınır.
public sealed record FaceCandidate(Rect Bounds, Rect LeftEye, Rect RightEye, double Fill) { public FaceCandidate Scale(double factor); }
public sealed record EyeMeasure(double ScleraRatio, double BlobAspect, bool IrisCircle, double DarkBandRatio, double Openness);
public sealed record EyeResult(double Openness, IReadOnlyList<EyeMeasure> Eyes);           // Openness = gözlerin ortalaması (0–1)
/// Bounds analiz çözünürlüğünde (1024); Eyes null → yüz < 60 px, göz analizi yapılmadı.
public sealed record FaceAnalysis(Rect Bounds, EyeResult? Eyes);
public sealed record FrameAnalysis(SharpnessResult Sharpness, ExposureResult Exposure, ulong DHash, int Width, int Height,
    IReadOnlyList<FaceAnalysis> Faces);                                                     // Faces yeni (boş liste = yüz yok)
public interface IFaceRegionFinder { IReadOnlyList<FaceCandidate> Find(Mat bgr); }
public interface IEyeStateAnalyzer { EyeResult Analyze(Mat bgr, FaceCandidate face); }
namespace Ayikla.Core.Review;
/// Yüz merkezi ve genişliği kare boyutuna göre normalize (0–1); Openness null → göz analizi yok.
public sealed record FaceMetrics(double CenterX, double CenterY, double Width, double? Openness);
public sealed record PhotoMetrics(string Path, DateTime? CaptureTime, double Sharpness, BlurKind BlurKind,
    double MeanLuma, double ClippedRatio, double DarkRatio, ExposureFlag AbsoluteExposure,
    ulong DHash = 0, IReadOnlyList<FaceMetrics>? Faces = null)   // From() iki yeni alanı doldurur
```

- [ ] **Step 1: Failing testler:** `FaceCandidate.Scale(2)` tüm dikdörtgenleri ikiye katlar; `PhotoMetrics.From` `DHash`'i ve yüzleri normalize ederek kopyalar (1024×683 karede `Rect(412, 100, 200, 260)` → merkez `(0,5, 0,336)`, genişlik `0,195`, açıklık `EyeResult.Openness`); `AnalysisVersion.Current == 2`.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula (mevcut `FrameAnalysis` çağıranları `Faces: []` ile derlenir). **Step 4:** PASS (tüm çözüm). Commit: `feat(core): yüz ve göz modelleri`.

---

### Task 2: Yüz bölgesi bulucu (kural tabanlı)

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/FaceRegionFinder.cs`, `tests/Ayikla.Imaging.Tests/Analysis/SyntheticFaces.cs` (test yardımcısı)
- Test: `tests/Ayikla.Imaging.Tests/Analysis/FaceRegionFinderTests.cs`

**Interfaces:** Produces `public sealed class FaceRegionFinder(FaceDetectionOptions? options = null) : IFaceRegionFinder`. Test yardımcısı: `SyntheticFaces.Draw(Mat canvas, Rect face, EyeState eyes)` — ten rengi elips (BGR `(120, 150, 205)`), açık göz = beyaz elips sklera + koyu iris dairesi + bebek; kapalı göz = ten üzerinde 2–3 px koyu kapak çizgisi + kirpik; kaşlar koyu çizgi.

Algoritma: YCrCb → `InRange` ten maskesi → 3×3 eliptik açma (gürültü) → kopyada 7×7 kapama (bileşen için) → `ConnectedComponentsWithStats`. Her bileşen: alan, oran, doluluk (`alan / (π/4·w·h)`) filtreleri. Onay: bileşen sınır kutusunun **üst yarısında**, yalnız açılmış (kapanmamış) maskede ten olmayan ve kutu kenarına değmeyen boşluklar; alanı yüz alanının ≥ %0,1'i olanlar; çiftler: merkez y farkı < yüz yüksekliğinin %10'u, yüz merkezinin iki yanında, alan oranı ≥ 0,4, aradaki mesafe genişliğin %25–55'i. En iyi çift (alan benzerliği + simetri) göz dikdörtgenleri olur.

- [ ] **Step 1: Failing testler:** 1024×768 gri zeminde 200×260 sentetik yüz (açık gözler) → tek aday, `Bounds` gerçek yüzle IoU ≥ 0,7, göz dikdörtgenleri gerçek göz merkezlerini içerir; kapalı gözlü sentetik yüz de bulunur (kirpik / kapak çizgisi boşluk oluşturur); **ten renginde göz boşluğu olmayan elips ve dikdörtgen → aday yok**; ten renkli ahşap dokusu (ten renginde rastgele dikey çizgiler) → aday yok; yüz alanı görüntünün %0,3'ü → aday yok; yatay yatık (genişlik > yükseklik) ten elipsi + iki boşluk → aday yok; iki yüz → iki aday; boş / tek renk kare → boş liste.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(imaging): kural tabanlı yüz bölgesi bulucu`.

---

### Task 3: Göz açıklık skoru

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/EyeStateAnalyzer.cs`
- Test: `tests/Ayikla.Imaging.Tests/Analysis/EyeStateAnalyzerTests.cs`

**Interfaces:** Produces `public sealed class EyeStateAnalyzer : IEyeStateAnalyzer`; sabitler `ScleraSaturationMax = 50`, `ScleraValueMin = 160`, `OpenBlobAspect = 0.25`; ağırlıklar `ScleraWeight 0.35`, `BlobWeight 0.30`, `ProfileWeight 0.20`, `IrisWeight 0.15`.

Her göz: göz dikdörtgeni genişlikte %50, yükseklikte %100 büyütülüp (yüz sınırına kırpılarak) alınır. Ölçüler: sklera oranı (HSV); en koyu kompakt blob (gri, bölgenin en koyu %20'si eşik, en büyük bileşen) yükseklik / genişlik; `HoughCircles` (yarıçap bölge yüksekliğinin %15–50'si) daire var mı; dikey profil (orta üçte bir sütunların satır ortalaması): uçların ortalaması ile minimum arasının yarısından koyu satırların oranı (`DarkBandRatio`). Açıklık = `0,35·min(1, sklera/0,15) + 0,30·clamp((aspect − 0,10)/0,30) + 0,20·min(1, band/0,40) + 0,15·(iris ? 1 : 0)`.

- [ ] **Step 1: Failing testler:** sentetik açık göz açıklığı ≥ 0,6, kapalı göz ≤ 0,25 (her ikisi 3 farklı göz boyutunda: göz genişliği 40, 80, 160 px); açık > kapalı her boyutta ve Gauss σ = 1 bulanıklıkta; ölçüm alanları beklenen yönde (açıkta `ScleraRatio > 0,05`, `BlobAspect ≥ 0,25`; kapalıda `BlobAspect < 0,25`); yarı kapalı (göz kapağı irisin yarısını örter) açık ile kapalı arasında; çok küçük göz bölgesi (< 4 px) istisna fırlatmaz, açıklık 0–1 aralığında.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(imaging): göz açıklık skoru`.

---

### Task 4: Analiz hattına bağlama ve önbellek v3

**Files:**
- Modify: `src/Ayikla.Imaging/Analysis/FrameAnalyzer.cs`, `src/Ayikla.Infrastructure/Caching/SqlitePhotoCache.cs` (göç 3: `ALTER TABLE analysis ADD COLUMN faces TEXT NULL`, JSON)
- Test: `tests/Ayikla.Imaging.Tests/Analysis/FrameAnalyzerTests.cs`, `tests/Ayikla.Infrastructure.Tests/Caching/AnalysisCacheTests.cs`

**Interfaces:** `FrameAnalyzer(ISharpnessAnalyzer, IExposureAnalyzer, ISimilarityHasher, IFaceRegionFinder, IEyeStateAnalyzer)`; `CreateDefault()` gerçek bulucu / analizörü kullanır. Akış: 1024 karede `Find` → yüz dikdörtgenleri keskinliğe (`faces`) verilir (Bölüm 5.2.4) → genişliği ≥ `MinEyeAnalysisWidth` yüz varsa önizleme **tam çözünürlükte** (`FrameDecoder.Decode(preview, orientation, int.MaxValue)`) bir kez çözülür, yüzler `Scale` edilir, `IEyeStateAnalyzer.Analyze` çağrılır; yoksa ikinci çözme yapılmaz.

- [ ] **Step 1: Failing testler:** sentetik yüzlü JPEG önizleme (2048 px) → `Faces` 1 öğe, `Eyes` dolu, `Sharpness.FaceScore` dolu; yüzsüz kare → `Faces` boş, **tam çözünürlük çözme sayacı 0** (test, sayaç tutan sahte `IEyeStateAnalyzer` / internal `FullDecodeCount` ile); 1024'te 40 px yüz → `Eyes == null`, keskinlik yine yüz ağırlıklı; önbellek: yüzlü analiz yaz → oku, alanlar (göz ölçüleri dahil) birebir; v2 veritabanı v3'e göç eder, `AnalysisVersion` 1 satırları yeniden hesaplanır (okunmaz).
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS (tüm çözüm). **Step 5:** Benchmark (`Ayikla.Benchmark`, 1.008 dosya) yeniden çalıştırılır; 1.000 başına süre raporlanır (< 60 sn). Commit: `feat: yüz ve göz analizi hatta, önbellek v3`.

---

### Task 5: Seri çekim gruplama ve önerilen kare

**Files:**
- Create: `src/Ayikla.Core/Review/BurstGrouper.cs`
- Test: `tests/Ayikla.Core.Tests/Review/BurstGrouperTests.cs`

**Interfaces:** Produces
```csharp
public sealed record BurstGroup(IReadOnlyList<int> Members, int Recommended);   // girdi dizinleri, zaman sırasıyla
public static class BurstGrouper
{
    public const int MaxHamming = 10;
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(3);
    public const double SharpnessTieRatio = 0.90;                 // en keskinin %90'ı içindekiler pozlamaya göre seçilir
    public static IReadOnlyList<BurstGroup> Group(IReadOnlyList<PhotoMetrics> photos, IReadOnlySet<int> closedEyes);
}
```
Gruplama: zamanlı kareler zamana göre sıralanır; her kare, kendinden sonraki ≤ 3 sn içindeki karelerle Hamming ≤ 10 ise birleşir (union-find, tek bağlantı). Zamansız kareler gruplanmaz. ≥ 2 üyeli gruplar döner. Önerilen: `closedEyes` içinde olmayan üyeler (hepsi içindeyse tümü) → keskinliği en yüksek olanın `SharpnessTieRatio` katı üstündekiler → pozlama cezası en düşük (`ClippedRatio + DarkRatio + |MeanLuma − grup medyanı| / 255`) → eşitlikte en erken kare.

- [ ] **Step 1: Failing testler:** 5 kare 0,5 sn arayla aynı dHash → 1 grup; Hamming 11 → gruplanmaz; 3,5 sn boşluk → iki grup; zincir (A–B 2 sn, B–C 2 sn, A–C 4 sn) → tek grup; zamansız kareler → grup yok; önerilen = en keskin; keskinlik %95 içinde iki kareden pozlaması iyi olan; `closedEyes` içindeki en keskin kare atlanır; tüm üyeler kapalı göz → en keskin seçilir; 10.000 karede < 50 ms.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(core): seri çekim gruplama ve önerilen kare`.

---

### Task 6: Göz ve benzer bulguları; inceleme oturumu

**Files:**
- Modify: `src/Ayikla.Core/Review/{CullSettings,Verdict,ThresholdEngine,FindingText,ReviewSession}.cs`
- Test: `tests/Ayikla.Core.Tests/Review/{EyeRulesTests,ThresholdEngineTests,ReviewSessionTests,FindingTextTests}.cs`

**Interfaces:**
- `CullReason` + `ClosedEyes`, `Similar`; `ReviewGroupKind` + `ClosedEyes`, `Similar` (sıra: Blurry, Dark, Bright, ClosedEyes, Similar, OtherRejected).
- `CullSettings` + `CategorySettings ClosedEyes` (varsayılan açık, Orta), `bool SimilarEnabled` (varsayılan **kapalı**).
- `public sealed record ThresholdResult(IReadOnlyList<Verdict> Verdicts, IReadOnlyList<BurstGroup> Bursts, IReadOnlyList<string> RecommendedPaths);` `IThresholdEngine` + `ThresholdResult Run(IReadOnlyList<PhotoMetrics> batch, CullSettings s)`; `Evaluate` = `Run(...).Verdicts`.
- `ReviewSession` + `bool IsRecommended(string path)`, `int RecommendedCount`, `IReadOnlyList<string>? BurstOf(string path)`, `int Count(CullReason)` yeni sebepleri de sayar; `ApproveAll` yalnız `ClosedEyes` bulgusu olan kareyi atlar.

Göz kuralı (eşik motorunda): önce seri grupları kurulur (`BurstGrouper.Group`, kapalı göz kümesi boş; üyelik gözden bağımsızdır); her grupta yüzler eşleştirilir (merkez uzaklığı < 0,5 × yüz genişliği ve genişlik oranı 0,7–1,4); eşleşen her yüz izi için grup en yüksek açıklığı bulunur; açıklığı `oran × max`'ın altında kalan kare `ClosedEyes` (Orta güven). Oran: Düşük **0,40**, Orta **0,50**, Yüksek **0,60**. Eşleşmeyen / grupsuz yüz: açıklık < mutlak eşik (Düşük **0,10**, Orta **0,15**, Yüksek **0,20**) → `ClosedEyes` **Düşük güven**. Ardından kapalı göz kümesiyle gruplar yeniden kurulup önerilen kareler seçilir. `SimilarEnabled` ise grubun önerilen olmayan üyeleri `Similar` (Düşük güven). Metinler: göreceli `Göz açıklığı 0,21; serideki en açık kare 0,74 (olası)`, tekil `Göz açıklığı çok düşük: 0,09 (olası)`, benzer `5 karelik seride önerilen kare: DSC_0412`. `FindingText.Title`: `Göz kapalı (olası)`, `Benzer`; `GroupTitle` aynı.

- [ ] **Step 1: Failing testler:** 4 karelik seride bir karenin yüzü 0,2 diğerleri 0,7 → o kare `ClosedEyes` Orta, önerilen başka kare; aynı seride Düşük'te (oran 0,40) 0,25 işaretlenmez; **eşleşmeyen yüz** (bir karede yüz başka konumda) göreceli kurala girmez; grupsuz kare 0,09 → `ClosedEyes` Düşük güven, 0,20 → yok; göz analizi olmayan yüz (`Openness` null) → bulgu yok; `SimilarEnabled = false` → `Similar` yok, önerilen yine hesaplanır; açıkken önerilen dışı üyeler `Similar`; `ApproveAll`: yalnız göz bulgusu olan kare `None` kalır, göz + bulanık olan elenir; `IsRecommended`, `RecommendedCount`, `BurstOf`; mevcut tüm Aşama 4 testleri değişmeden geçer; 5.000 karede `UpdateSettings` < 100 ms.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(core): göz kapalı ve benzer kare bulguları`.

---

### Task 7: Arayüz — rozetler, filtreler, ayarlar, panel

**Files:**
- Modify: `src/Ayikla.App/ViewModels/{PhotoTileViewModel,ReviewViewModel,FilterOptionViewModel,ReviewRows}.cs`, `Views/{PhotoGrid,FilterPanel,SettingsPanel,ReviewPanel}.axaml`, `Theme/Styles.axaml`
- Test: `tests/Ayikla.App.Tests/ReviewViewModelTests.cs`

Kararlar: karo rozetleri + `eye` (Göz kapalı, uyarı rengi), `layers` (Benzer, ikincil renk), `star` (Önerilen, **yeşil**, sağ üst köşe). Sol panelde Göz kapalı / Benzer / Önerilen etkin, sayılı (Benzer kapalıyken sayı yerine "kapalı" ipucu). Ayarlarda Göz kapalı: aç / kapa + 3 konumlu kaydırıcı + bilgi metni: "Göz tespiti kural tabanlıdır, sonuçlar 'olası'dır ve tek başına eleme sebebi sayılmaz. Güneş gözlüğü, profil yüz, çok küçük yüz ve karışık ışıkta ten rengi kayması sonucu bozabilir." Benzer kare: aç / kapa (varsayılan kapalı) + "Fotoğrafçı seriden birden fazla kare tutmak isteyebilir; bu yüzden varsayılan olarak kapalıdır." Panelde "Göz kapalı (olası)" grup başlığının altında aynı bilgi metni (kısa). Önerilen kare panel satırında yeşil `Önerilen` çipi.

- [ ] **Step 1: Failing testler (VM):** önerilen filtre yalnız önerilen karoları gösterir; Benzer kapalıyken Benzer filtresinin sayısı null; `ApproveAll` sonrası yalnız göz bulgulu karo `Decision == None`.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS; derleme 0 / 0; ekran görüntüsü (PrintWindow) sentetik yüzlü demo setiyle. Commit: `feat(app): göz ve seri rozetleri, filtreler, ayarlar`.

---

### Task 8: Karşılaştırma görünümü ve kabul

**Files:**
- Create: `src/Ayikla.App/ViewModels/CompareViewModel.cs`, `src/Ayikla.App/Views/CompareView.axaml(.cs)`
- Modify: `MainWindowViewModel.cs`, `Views/MainWindow.axaml` (kısayollar), `ReviewPanel.axaml` (Benzer / Göz satırlarında `Karşılaştır`)
- Test: `tests/Ayikla.App.Tests/CompareViewModelTests.cs`, `tests/Ayikla.App.Tests/NoTrainedModelsTests.cs`

Kararlar: Karşılaştırma görünümü ızgaranın üstünde tam alan katman: seri grubundaki kareler yan yana (yatay kaydırmalı, karo yüksekliği alanın %70'i, küçük resim deposundan 320 px), önerilen kare **yeşil çerçeveli** + `Önerilen` çipi, her karede ad, keskinlik, göz açıklığı ve Tut / Ele. Açma: seçili karo bir serideyse `C`, ya da panel satırındaki `Karşılaştır`; kapama: `Esc` (karşılaştırma açıkken analiz durdurma yerine) veya kapat düğmesi.

- [ ] **Step 1: Failing testler:** `CompareViewModel` seri üyelerini zaman sırasıyla ve önerileni işaretli verir; seride olmayan karo için açılmaz; Esc açık karşılaştırmayı kapatır ve analizi durdurmaz; **`NoTrainedModels`**: depoda (bin / obj / tests/samples / tools hariç) `.onnx .pb .caffemodel .tflite .dat .xml(haar/lbp)` yok ve `src/` içinde `CascadeClassifier`, `Dnn`, `FaceDetectorYN`, `FaceRecognizerSF` geçmez.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4: Kabul:** derleme 0 / 0, tüm testler yeşil, `src/` yasak API taraması temiz; sentetik yüzlü 40 karelik seri (açık / kapalı göz karışık, 0,5 sn arayla, EXIF tarihli) ile uygulama açılır, göz bulguları "olası" etiketiyle, önerilen kare yeşil, karşılaştırma görünümü ekran görüntüleri. Commit: `feat(app): karşılaştırma görünümü`.
