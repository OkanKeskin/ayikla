# Aşama 3: Analizörler ve İşlem Hattı — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Her fotoğraf için keskinlik (6×6 ızgara, hareket / odak dışı ayrımı), pozlama (luminans, kırpılma, histogram, mutlak uç bayrakları) ve dHash hesaplayan analizörleri; bunları `System.Threading.Channels` tabanlı, iptal edilebilir, ilerleme bildiren bir işlem hattında çalıştırıp SQLite'a yazmak; benchmark ile 1.000 RAW hedefini ölçmek.

**Architecture:** Core analiz modellerini ve spec'teki analizör arayüzlerini (`ISharpnessAnalyzer`, `IExposureAnalyzer`, `ISimilarityHasher`) tanımlar; bunlar OpenCV `Mat` aldığı için Core yalnızca yönetilen `OpenCvSharp4` paketine bağlanır. Imaging, önizlemeyi bir kez 1024 px'e çözüp (yön düzeltilmiş) üç analizörü ve küçük resmi aynı karede üreten `FrameAnalyzer`'ı içerir. Infrastructure, analiz önbelleğini (şema v2) ve dört aşamalı hattı içerir: önbellek kontrolü → önizleme çıkarma (4 paralel) → analiz (çekirdek − 1 paralel) → tek yazıcı (küçük resim + SQLite); arayüze her 250 ms'de bir toplu bildirim. App, tarama bitince analizi başlatır, ilerleme / iptal gösterir.

**Tech Stack:** mevcut yığın + `System.Threading.Channels` (BCL), yeni konsol projesi `Ayikla.Benchmark`.

**Spec:** `CLAUDE.md` (Bölüm 4, 5.1, 5.2, 5.3, 5.6 (yalnızca dHash), 7.2, 7.3, 7.5, 9.2, 10 / Aşama 3, 11)

## Global Constraints

- Önceki aşamaların kısıtları geçerli (net10.0, Avalonia 11.3.x, ML yok, `File.Delete` yok, kaynak salt okunur, kültürden bağımsız karşılaştırma, `Mat` her zaman `using`).
- Analiz çözünürlüğü: uzun kenar **1024 px**, EXIF yönü uygulanmış, çözümleme `ReducedColor2/4/8 | IgnoreOrientation` ile (Bölüm 5.1).
- Keskinlik: gri → **3×3 Gauss** → **6×6 ızgara** hücre başına **Laplacian varyansı** → kare skoru = **en keskin 3 hücrenin ortalaması**; hücre skorları saklanır (odak haritası). Yüz verilirse yüz bölgesi skoru ağırlıklı kullanılır (yüz ağırlığı **0,7**, plan kararı; spec ağırlık vermiyor). Hareket ayrımı: Sobel X/Y gradyan yön histogramı.
- Pozlama: `Y ≥ 250` patlak, `Y ≤ 5` karanlık; kanal bazında (R, G, B) `≥ 250` oranları; 256 kutulu Y histogramı. Mutlak bayraklar: `patlakOran > 0,08` → aşırı aydınlık; `karanlıkOran > 0,45` veya `ortParlaklık < 25` → aşırı karanlık. Göreceli (z-skoru) kurallar Aşama 4'tedir.
- dHash: 9×8 gri, komşu piksel karşılaştırması, 64 bit.
- Hat: çıkarma **4** paralel, analiz **`Environment.ProcessorCount − 1`** paralel (en az 1); OpenCV iç iş parçacıkları **1** (`Cv2.SetNumThreads(1)`, aşırı abonelik olmasın); arayüz bildirimi en çok **250 ms**'de bir; her şey `CancellationToken` ile iptal edilebilir.
- Önbellek: aynı klasör tekrar açılınca analiz önbellekten gelir; analiz algoritması değişince (`AnalysisVersion`) yeniden hesaplanır.
- Hedef: 1.000 RAW, SSD, 8 çekirdek, **< 60 sn** (Bölüm 7.5) — ölçülür ve raporlanır.

## Review Focus

1. **Bilinçli sığ alan derinliği:** Arka planı bilerek bulanık, öznesi keskin portre düşük skor almamalı (en keskin 3 hücre). → Task 3 testi.
2. **Doğal yönlü desen:** Keskin ama dikey çizgileri baskın bir sahne (bina) için `BlurKind` yalnızca bilgi amaçlıdır; skor düşük değilse eleme sebebi olmaz. Hareket etiketi yalnız düşük keskinlikte anlam taşır — bunu Aşama 4 kullanır. Bu aşamada: hareket bulanıklığı → `Motion`, Gauss → `Defocus`. → Task 3 testleri.
3. **Yeniden açma:** 5.000 karelik klasör ikinci kez açılınca hiçbir dosya yeniden çözülmemeli. → Task 8 testi.
4. **Yarıda iptal / yeni sürükleme:** Analiz sürerken yeni klasör bırakılırsa eski hat hızla durmalı, yarım sonuçlar tutarlı kalmalı (yazılanlar geçerli, yazılmayanlar sonra hesaplanır). → Task 8 testi.
5. **Bellek:** Bekleyen önizlemeler sınırsız birikmemeli (sınırlı kanal kapasitesi), 5.000 karede bellek sabit kalmalı. → Task 8 testi (kanal kapasitesi) ve Task 10 ölçümü.

---

### Task 1: Core analiz modelleri ve arayüzleri

**Files:**
- Modify: `src/Ayikla.Core/Ayikla.Core.csproj` (+ `OpenCvSharp4`, yalnızca yönetilen paket)
- Create: `src/Ayikla.Core/Analysis/AnalysisModels.cs`, `AnalyzerInterfaces.cs`, `DHash.cs`, `AnalysisProgress.cs`
- Test: `tests/Ayikla.Core.Tests/Analysis/DHashTests.cs`, `AnalysisProgressFormatterTests.cs`

**Interfaces (Produces):**
```csharp
namespace Ayikla.Core.Analysis;
public enum BlurKind { Defocus, Motion }
public sealed record SharpnessResult(double Score, IReadOnlyList<double> CellScores /*36, satır öncelikli*/, int GridSize /*6*/,
    double? FaceScore, double Directionality /*0..1*/, double MotionAngleDegrees /*0..180*/, BlurKind Kind);
public enum ExposureFlag { None, Overexposed, Underexposed }
public sealed record ExposureResult(double MeanLuma, double ClippedRatio, double DarkRatio,
    double ClippedRed, double ClippedGreen, double ClippedBlue, IReadOnlyList<int> Histogram /*256*/, ExposureFlag Flag);
public sealed record FrameAnalysis(SharpnessResult Sharpness, ExposureResult Exposure, ulong DHash, int Width, int Height);
public sealed record PhotoAnalysis(FileStamp Stamp, FrameAnalysis Frame);          // önbellekte saklanan
public static class AnalysisVersion { public const int Current = 1; }
public static class DHash { public static int Distance(ulong a, ulong b); }       // BitOperations.PopCount(a ^ b)
public interface ISharpnessAnalyzer { SharpnessResult Analyze(Mat gray, IReadOnlyList<Rect>? faces); }
public interface IExposureAnalyzer { ExposureResult Analyze(Mat bgr); }
public interface ISimilarityHasher { ulong ComputeDHash(Mat gray); }
public interface IFrameAnalyzer { AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation); }
public sealed record AnalyzedFrame(FrameAnalysis Analysis, byte[] ThumbnailJpeg);
public interface IAnalysisCache { Task<PhotoAnalysis?> TryGetAnalysisAsync(FileStamp stamp, CancellationToken ct); Task UpsertAnalysisAsync(PhotoAnalysis analysis, CancellationToken ct); }
public sealed record AnalysisProgress(int Completed, int Total, int Failed, double FramesPerSecond, TimeSpan? Remaining);
public static class AnalysisProgressFormatter { public static string Format(AnalysisProgress p); }
```

- [ ] **Step 1: Failing testler:** `DHash.Distance(0, 0) == 0`, `(0, ulong.MaxValue) == 64`, `(0b1011, 0b0001) == 2`. Formatter: `(642, 1200, 0, 38.4, 15 sn)` → `"642/1.200 analiz edildi · 38 kare/sn · Kalan ~15 sn"`; `Remaining` null → kalan parçası yok; `Failed > 0` → `" · 3 hata"` eklenir; `Completed == Total` → `"1.200 kare analiz edildi"` (+ hata parçası); kalan ≥ 60 sn → `"Kalan ~2 dk"`.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(core): analiz modelleri ve arayüzleri`.

---

### Task 2: Analiz karesi çözücü (Imaging)

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/FrameDecoder.cs`
- Modify: `src/Ayikla.Imaging/Preview/ThumbnailRenderer.cs` (çözme / ölçekleme / yön mantığı `FrameDecoder`'a taşınır, davranış aynı)
- Test: `tests/Ayikla.Imaging.Tests/Analysis/FrameDecoderTests.cs`

**Interfaces:**
- Produces: `public static class FrameDecoder { public static Mat Decode(PreviewImage preview, ExifOrientation orientation, int longEdge); public static Mat Resize(Mat source, int longEdge); public static byte[] EncodeJpeg(Mat bgr, int quality); }` — dönen `Mat` BGR, çağıran `Dispose` eder; asla büyütmez; çözülemezse `PreviewExtractionException`.

- [ ] **Step 1: Failing testler:** 4000×3000 → 1024×768; `Rotate90` → 768×1024 ve işaret köşesi sağ üstte; 800×600 → 800×600 (büyütmez); bozuk veri → `PreviewExtractionException`. Mevcut `ThumbnailRendererTests` değişmeden geçmeye devam eder.
- [ ] **Step 2–4:** FAIL → uygula → PASS (tüm Imaging testleri). Commit: `refactor(imaging): ortak analiz karesi çözücü`.

---

### Task 3: Keskinlik analizörü

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/SharpnessAnalyzer.cs` (`SharpnessAnalyzer : ISharpnessAnalyzer`)
- Modify: `tests/Ayikla.Imaging.Tests/TestImages.cs` (+ `Texture(int width, int height, int seed)`: orta gri zemin üzerinde sabit tohumla rastgele daire / dikdörtgen / çizgi; kenar yönleri dağınık)
- Test: `tests/Ayikla.Imaging.Tests/Analysis/SharpnessAnalyzerTests.cs`

Algoritma: gri `Mat` → `GaussianBlur(3×3)` → `Laplacian(CV_64F)` → 6×6 hücrede `MeanStdDev` → varyans = std². Skor = en büyük 3 hücrenin ortalaması. Yüzler verilirse her yüz dikdörtgeninde Laplacian varyansı, en yüksek yüz skoru `FaceScore`; `Score = 0,7 × FaceScore + 0,3 × hücreSkoru`. Yön: Sobel X/Y (`CV_32F`), büyüklük > büyüklüklerin 90. yüzdeliğinin %20'si olan pikseller, açı mod 180°, 36 kutu (5°), büyüklükle ağırlıklı; tepe ±15° (7 kutu) penceresindeki kütle / toplam = `Directionality` (düzgün dağılımda ≈ 0,19). `MotionAngleDegrees` = tepe gradyan açısı + 90° (mod 180). `Kind = Directionality ≥ MotionThreshold ? Motion : Defocus`; **`MotionThreshold` testlerle kalibre edilir**, değeri ve gerekçesi ledger'a yazılır.

- [ ] **Step 1: Failing testler:**
  - `Score_decreases_monotonically_with_gaussian_blur` (Bölüm 11): `Texture(1024, 768)` için σ = 0; 0,5; 1; 2; 3; 5; 8 → skorlar kesin azalan.
  - `[SampleFact] Score_decreases_monotonically_on_real_photo`: `nikon_z6.NEF` önizlemesi `FrameDecoder` ile 1024 → aynı σ dizisi → kesin azalan.
  - `Returns_36_cells_and_top3_mean`: `CellScores.Count == 36`, `Score` = en büyük 3'ün ortalaması.
  - `Shallow_depth_of_field_keeps_high_score`: dokunun %80'i σ = 6 ile bulanık, sağ üst 1/6'sı keskin → skor, tamamen keskin dokunun skorunun ≥ %70'i; tamamen bulanığınkinin ≥ 5 katı.
  - `Cell_scores_map_where_the_blur_is`: sol yarı bulanık → sol 3 sütunun ortalaması sağ 3 sütununkinin < %20'si.
  - `Motion_blur_is_labelled_motion`: yatay 1×31 ortalama çekirdeği → `Motion`, `MotionAngleDegrees` 0° veya 180°'ye ±15°; 45° çapraz çekirdek → `Motion`, açı 45 ± 15.
  - `Gaussian_blur_is_labelled_defocus`: σ = 4 → `Defocus`.
  - `Face_region_dominates_score`: keskin arka plan + yüz dikdörtgeni bulanık → `FaceScore` dolu ve `Score` yüzsüz analizden düşük.
- [ ] **Step 2–4:** FAIL → uygula (eşik kalibrasyonu dahil) → PASS. Commit: `feat(imaging): ızgara tabanlı keskinlik ve hareket bulanıklığı analizi`.

---

### Task 4: Pozlama analizörü

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/ExposureAnalyzer.cs`
- Test: `tests/Ayikla.Imaging.Tests/Analysis/ExposureAnalyzerTests.cs`

Y = `CvtColor(BGR2YCrCb)` 0. kanal; histogram `CalcHist` 256 kutu; oranlar histogramdan; kanal kırpılması `Threshold` + `CountNonZero` ile.

- [ ] **Step 1: Failing testler** (`Texture` ve düz renkli kareler):
  - `Normal_image_has_no_flag`: doku → `None`, `MeanLuma` 60–200.
  - `Brightened_image_is_overexposed` (Bölüm 11): doku + 150 (doygun) → `Overexposed`, `ClippedRatio > 0,08`.
  - `Darkened_image_is_underexposed`: doku × 0,05 → `Underexposed`.
  - `Very_dark_mean_is_underexposed_even_without_black_pixels`: düz Y ≈ 20 → `Underexposed` (`DarkRatio` 0).
  - `Thresholds_are_exclusive_at_boundaries`: tam %8 patlak → `None`; %8,1 → `Overexposed`; tam %45 karanlık + ortalama ≥ 25 → `None`.
  - `Reports_per_channel_clipping`: yalnızca kırmızı kanalı 255 olan bölge (%30) → `ClippedRed ≈ 0,30`, yeşil / mavi ≈ 0.
  - `Histogram_sums_to_pixel_count`: 256 kutu, toplam = piksel sayısı.
- [ ] **Step 2–4:** FAIL → uygula → PASS. Commit: `feat(imaging): pozlama analizörü`.

---

### Task 5: dHash

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/DifferenceHasher.cs` (`DifferenceHasher : ISimilarityHasher`)
- Test: `tests/Ayikla.Imaging.Tests/Analysis/DifferenceHasherTests.cs`

Gri → `Resize(9×8, INTER_AREA)` → her satırda `p[x] < p[x+1]` ise bit 1; bit sırası satır öncelikli, en anlamlı bit ilk piksel.

- [ ] **Step 1: Failing testler** (Bölüm 11):
  - `Identical_images_have_distance_zero`.
  - `[SampleFact] Slightly_cropped_or_scaled_copy_is_within_10`: her örnek önizleme için %5 kırpılmış ve %60 ölçeklenmiş kopya → mesafe ≤ 10.
  - `[SampleFact] Different_scenes_are_more_than_20_apart`: 8 farklı sahne (aynı sahne olan `pentax_k1.PEF` / `.DNG` çiftinden biri hariç) ikişerli → mesafe > 20.
  - `Hash_is_deterministic`.
- [ ] **Step 2–4:** FAIL → uygula → PASS. Commit: `feat(imaging): dHash`.

---

### Task 6: Kare analizörü (Imaging)

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/FrameAnalyzer.cs` (`FrameAnalyzer(ISharpnessAnalyzer, IExposureAnalyzer, ISimilarityHasher) : IFrameAnalyzer`)
- Test: `tests/Ayikla.Imaging.Tests/Analysis/FrameAnalyzerTests.cs`

Önizleme bir kez 1024'e çözülür (`FrameDecoder`), gri bir kez üretilir; üç analizör aynı kareyi kullanır; küçük resim aynı 1024 kareden 320 px'e küçültülüp JPEG 85 olarak kodlanır (ayrı çözme yok). Yüzler bu aşamada `null`.

- [ ] **Step 1: Failing testler:** `[SampleTheory]` 9 formatın hepsi → `Width/Height` uzun kenarı 1024 (veya önizleme daha küçükse önizleme), 36 hücre, histogram toplamı = W×H, küçük resim uzun kenarı 320; `Rotate90` önizleme → `Height > Width`.
- [ ] **Step 2–4:** FAIL → uygula → PASS. Commit: `feat(imaging): tek çözümlemeli kare analizörü`.

---

### Task 7: Analiz önbelleği (şema v2)

**Files:**
- Modify: `src/Ayikla.Infrastructure/Caching/SqlitePhotoCache.cs` (`: IAnalysisCache`; göç v1 → v2)
- Test: `tests/Ayikla.Infrastructure.Tests/Caching/AnalysisCacheTests.cs`

Tablo `analysis(path TEXT PRIMARY KEY, size, mtime_ticks, version INTEGER, width, height, sharpness REAL, cells BLOB /*36 × float64*/, face_score REAL NULL, directionality REAL, motion_angle REAL, blur_kind INTEGER, mean_luma REAL, clipped REAL, dark REAL, clip_r REAL, clip_g REAL, clip_b REAL, histogram BLOB /*256 × int32*/, flag INTEGER, dhash INTEGER)`. `dhash` işaretli `INTEGER` olarak (`unchecked((long)ulong)`) saklanır.

- [ ] **Step 1: Failing testler:** `Roundtrips_analysis` (tüm alanlar, diziler eleman eleman); `Returns_null_for_changed_file`; `Returns_null_for_older_analysis_version` (satır `version = 0` ile elle yazılır); `Migrates_v1_database_keeping_photo_rows` (v1 şemalı veritabanı elle oluşturulur, bir `photos` satırı eklenir → yeni örnek açılır → satır duruyor, `user_version == 2`); `Stores_full_64_bit_dhash` (`ulong.MaxValue`).
- [ ] **Step 2–4:** FAIL → uygula → PASS. Commit: `feat(infrastructure): analiz önbelleği (şema v2)`.

---

### Task 8: Analiz işlem hattı

**Files:**
- Create: `src/Ayikla.Infrastructure/Analysis/AnalysisPipeline.cs`, `AnalysisBatch.cs`
- Test: `tests/Ayikla.Infrastructure.Tests/Analysis/AnalysisPipelineTests.cs` (sahte çıkarıcı / analizör, gerçek SQLite + depo geçici klasörde)

**Interfaces:**
- Consumes: `IPreviewExtractor`, `IMetadataReader`, `IFrameAnalyzer`, `IPhotoCache`, `IAnalysisCache`, `IThumbnailStore`, `IAppLog`.
- Produces:
  ```csharp
  public sealed record PhotoAnalysisResult(PhotoItem Item, PhotoAnalysis? Analysis, PhotoMetadata Metadata, string? Error);
  public sealed record AnalysisBatch(IReadOnlyList<PhotoAnalysisResult> Results, AnalysisProgress Progress, bool IsFinal);
  public sealed class AnalysisPipeline(IPreviewExtractor, IMetadataReader, IFrameAnalyzer, IPhotoCache, IAnalysisCache, IThumbnailStore, IAppLog,
                                       AnalysisPipelineOptions? options = null)
  {
      public Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct);
  }
  public sealed record AnalysisPipelineOptions(int ExtractParallelism = 4, int AnalyzeParallelism = 0 /*0 → ProcessorCount-1*/,
                                               int ChannelCapacity = 16, TimeSpan? BatchInterval = null /*250 ms*/);
  ```

Akış: (1) önbellek kontrolü (tek görev): `photos` + `analysis` satırı geçerliyse ve küçük resim dosyası varsa sonuç doğrudan toplayıcıya; kalıcı hata satırı varsa hata sonucu. (2) çıkarma (`ExtractParallelism` işçi): meta veri + önizleme → sınırlı kanal. (3) analiz (`AnalyzeParallelism` işçi): `IFrameAnalyzer` → sınırlı kanal. (4) tek yazıcı: küçük resim → `photos` → `analysis` (meta veri okunamadıysa satırlar yazılmaz, `ThumbnailService` ile aynı geçici / kalıcı hata kuralları). Toplayıcı sonuçları biriktirip en çok `BatchInterval`'da bir ve sonda (`IsFinal`) `onBatch`'i çağırır; `onBatch` arka plan iş parçacığında çağrılır (arayüze aktarma çağıranın işidir). Kare/sn: son 5 sn'lik kayan pencere; kalan süre = kalan / hız.

- [ ] **Step 1: Failing testler:**
  - `Analyzes_every_item_once`: 20 öğe → 20 sonuç, çıkarıcı 20 kez, son toplu bildirimde `Completed == Total == 20`, `IsFinal`.
  - `Reopening_uses_cache_without_decoding` (Review Focus 3): aynı 20 öğe ikinci kez → çıkarıcı ve analizör 0 kez; sonuçlar aynı.
  - `Failures_do_not_stop_the_pipeline`: 3 öğe kalıcı hata, 1 geçici → 20 sonuç, `Failed == 4`; ikinci çalıştırmada yalnızca geçici olan yeniden çıkarılır.
  - `Respects_extract_parallelism`: çıkarıcıda eşzamanlı çağrı sayacı → en çok 4.
  - `Bounds_pending_previews` (Review Focus 5): analizör kapıda bekletilir; çıkarılmış ama analiz edilmemiş önizleme sayısı en çok `ChannelCapacity + ExtractParallelism`.
  - `Cancellation_stops_quickly_and_keeps_written_results` (Review Focus 4): 200 öğe, ~50'si bitince iptal → `RunAsync` 2 sn içinde `OperationCanceledException`; yeni hatta yazılan öğeler önbellekten gelir, kalanlar hesaplanır.
  - `Batches_are_throttled`: 200 hızlı öğe, `BatchInterval = 250 ms` → ardışık toplu bildirimler arası ≥ 200 ms (son hariç) ve tüm sonuçların toplamı 200.
- [ ] **Step 2–4:** FAIL → uygula → PASS (5 kez tekrar, kararsızlık yok). Commit: `feat(infrastructure): Channels tabanlı analiz hattı`.

---

### Task 9: Benchmark

**Files:**
- Create: `src/Ayikla.Benchmark/Ayikla.Benchmark.csproj` (konsol, sln'e eklenir), `Program.cs`
- Create: scratchpad'de 1.008 sabit bağlantılı test klasörü (9 örnek × 112)

Kullanım: `dotnet run -c Release --project src/Ayikla.Benchmark -- <klasör> [--extract N] [--analyze N]`. Geçici (her çalıştırmada yeni) önbellek klasörü kullanır, böylece önbellek isabeti olmaz. Çıktı: dosya sayısı, toplam süre, kare/sn, aşama başına ortalama süre (çıkarma, analiz, yazma), 1.000 dosya için öngörülen süre, hedef (60 sn) karşılandı mı.

- [ ] **Step 1:** Projeyi yaz, `dotnet build -c Release` 0 hata / 0 uyarı.
- [ ] **Step 2:** 1.008 dosyada çalıştır, çıktıyı kaydet. **Not:** sabit bağlantılar aynı 9 dosyayı gösterir, işletim sistemi önbelleği ısınır; ölçüm CPU ağırlıklıdır, soğuk disk okuması kullanıcının gerçek çekim setiyle (`tests/samples/` altına kendi klasörü) ayrıca ölçülmelidir.
- [ ] **Step 3:** Hedef karşılanmıyorsa darboğazı aşama sürelerinden belirle, `superpowers:systematic-debugging` ile düzelt, yeniden ölç. Commit: `feat: Aşama 3 benchmark`.

---

### Task 10: Arayüz: analiz ilerlemesi ve iptal

**Files:**
- Modify: `MainWindowViewModel.cs`, `PhotoTileViewModel.cs`, `MainWindow.axaml`, `App.axaml.cs`
- Create: `Theme/Icons.axaml` (+ `IconStop` — Lucide "square")

- [ ] **Step 1:** Tarama bitince `AnalysisPipeline.RunAsync` otomatik başlar; yeni bırakma / içe aktarma çalışan analizi iptal eder. `onBatch` → `Dispatcher.UIThread.Post`; sonuçlar yol → döşeme sözlüğüyle `PhotoTileViewModel.Analysis`'e atanır.
- [ ] **Step 2:** Durum çubuğu: analiz sürerken `AnalysisProgressFormatter.Format`, bitince tarama özeti + `" · " + bitiş metni`. Üst çubukta belirsiz yerine belirli `ProgressBar` (Completed / Total) ve "Durdur" butonu (`IconStop`, analiz sürerken görünür; `Esc` kısayolu).
- [ ] **Step 3:** Hücre ipucu: analiz varsa ek satır `"Keskinlik {Score:N0} · Parlaklık {MeanLuma:N0} · Patlak %{ClippedRatio:P1}"` (+ `Kind == Motion` ise `" · hareket yönlü"`). Rozet / filtre Aşama 4'tedir.
- [ ] **Step 4: Doğrulama:** 5.004 öğelik klasörle uygulamayı aç, ilerleme sırasında ve bitince ekran görüntüsü; bellek (Working Set) ölçümü; tekrar açılışta analizin anında bitmesi (önbellek). Commit: `feat(app): analiz ilerlemesi ve iptal`.

---

### Task 11: Aşama sonu doğrulaması

- [ ] Release derleme 0 hata / 0 uyarı; tüm testler PASS (atlanan yok); `src/` yasak arama (`File.Delete`, `Directory.Delete`, `CascadeClassifier`, `Dnn`, `onnx`, `TensorFlow`, `Microsoft.ML`); benchmark sonucu, ekran görüntüleri ve kararlarla kullanıcıya rapor.
