# Aşama 2: Önizleme Çıkarma ve Önbellek — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dokuz RAW formatından ve JPEG'den gömülü önizlemeyi çıkarıp yönü düzeltilmiş 320 px küçük resimler üreten, bunları SQLite + disk önbelleğinde tutan ve sanallaştırılmış bir ızgarada tembel yükleyen katmanı kurmak.

**Architecture:** Core yeni modelleri ve arayüzleri tanımlar (`PreviewImage`, `PhotoMetadata`, `IPreviewExtractor`, `IMetadataReader`, `IThumbnailRenderer`, `IPhotoCache`, `IThumbnailStore`, `IThumbnailService`). Imaging bunları LibRaw (bellek eşlemeli dosya üzerinden), ExifTool yedeği, MetadataExtractor ve OpenCV ile uygular. Infrastructure SQLite önbelleğini, küçük resim dosya deposunu ve istekleri öncelik sırasıyla işleyen `ThumbnailService`'i içerir. App, `ItemsRepeater` + `UniformGridLayout` ile yalnızca görünen hücreler için küçük resim ister ve ekrandan çıkan hücrenin bitmap'ini serbest bırakır.

**Tech Stack:** .NET 10, Avalonia 11.3.23 + Avalonia.Controls.ItemsRepeater 11.1.5, Sdcb.LibRaw 0.21.1.7, OpenCvSharp4 4.13, MetadataExtractor 2.9.3, Microsoft.Data.Sqlite 10.0.15, System.IO.Hashing 10.0.15, ExifTool 13.63 (paketli).

**Spec:** `CLAUDE.md` (Bölüm 2, 3, 4, 5.1, 7.1, 7.3, 7.4, 9.3, 10 / Aşama 2)

## Ön çalışma bulguları (2026-11-11 denemesi, `tests/samples/` ile)

- LibRaw dokuz formatın hepsinde önizleme veriyor; ilk dosyadan sonra dosya başına 1–4 ms.
- **En büyük önizleme bayt boyutuna (`Length`) göre seçilmeli.** CR3'te tam boy JPEG `0x0` boyutlu görünüyor (2,29 MB), piksel boyutuna göre seçilirse 1620 px'lik küçük önizleme alınıyor. Biçimi JPEG olmayan küçük resimler (`Ppm`, `KodakThumb`) yalnızca JPEG yoksa düşünülür.
- `LibRawNative.OpenFile` ANSI yol kullanıyor (Türkçe karakterli yollar açılamaz). Bu yüzden dosya `FileStream(FileAccess.Read, FileShare.Read)` ile açılıp `MemoryMappedFile` üzerinden `LibRawNative.Initialize` + `LibRawNative.OpenBuffer` + `new RawContext(handle)` ile verilir. Bu yol yalnızca gereken sayfaları okur ve SD kart kuralına birebir uyar.
- Önizleme listesi: `Marshal.PtrToStructure<LibRawData>(handle).ThumbnailList` → `ThumbCount`, `ThumbList[i].{Format, Width, Height, Length}`; seçilen indeks `ctx.UnpackThumbnail(i)` + `ctx.MakeDcrawMemoryThumbnail()` ile alınır (`ProcessedImage.ImageType == Jpeg`).
- MetadataExtractor dokuz formatın hepsinde `Model`, `Orientation` ve `DateTimeOriginal` okuyor. **NEF, ARW, DNG'de çekim bilgileri ilk `ExifSubIfdDirectory`'de değil**; `TagDateTimeOriginal` içeren dizin aranmalı. `SubSecTimeOriginal` bazı kameralarda yok (CR2 "83", CR3 "45", RW2 "806", NEF "99").
- Örneklerin hepsi yatay (Orientation = 1). Dikey yön gerçek RAW ile doğrulanamıyor; sentetik EXIF'li JPEG ile test edilir.
- Uyarı: OpenCV `imdecode`, JPEG içindeki EXIF yönünü **kendiliğinden uygular**. Yön tek kaynaktan uygulanmalı: çözümlemede `ImreadModes.IgnoreOrientation` kullanılır, döndürmeyi yalnızca `IThumbnailRenderer` yapar.

## Global Constraints

- Aşama 1 kısıtlarının hepsi geçerli (net10.0, Avalonia 11.3.x, ML yok, `File.Delete` yok, kültürden bağımsız karşılaştırma).
- Kaynak fotoğraflar **yalnızca** `FileAccess.Read, FileShare.Read` ile açılır; kaynak klasöre hiçbir şey yazılmaz (önbellek uygulama veri klasöründedir).
- Önbellek: `%LocalAppData%/Ayikla/cache.db` ve `%LocalAppData%/Ayikla/thumbs/`. Anahtar: tam yol + dosya boyutu + değiştirilme zamanı (UTC ticks).
- Küçük resim: uzun kenar **320 px**, JPEG kalite **85**, EXIF yönü uygulanmış.
- Önizleme uzun kenarı **1000 px'ten küçükse** LibRaw `half_size` ile RAW çözülür (log'a bilgi yazılır).
- Yedek sırası: LibRaw → ExifTool `-b -JpgFromRaw` → ExifTool `-b -PreviewImage`.
- Önbellek dosyaları da silinmez. Bayat küçük resim, aynı dosya adına yeniden yazılarak güncellenir (ad = yolun XxHash64'ü).
- OpenCV `Mat` nesneleri her zaman `using` ile serbest bırakılır.
- Arayüz iş parçacığı bloklanmaz: çıkarma, çözümleme ve dosya G/Ç'si arka planda yapılır.
- Görüntü G/Ç paralelliği **4**.

## Review Focus

1. **Türkçe karakterli yol:** `C:\…\Düğün ıİşğ\IMG.CR3` gibi bir yoldan LibRaw ve ExifTool önizleme almalı. → Task 4 testi.
2. **Bozuk / yarım kopyalanmış dosya:** 0 bayt veya ilk 64 KB'ı kesilmiş RAW çökme yaratmamalı; hücrede "önizleme alınamadı" görünmeli, hata önbelleğe yazılıp her açılışta yeniden denenmemeli. → Task 4 ve Task 7 testleri.
3. **Çift döndürme:** İçinde EXIF yönü olan bir JPEG bir kez döndürülmeli, iki kez değil. → Task 5 testi.
4. **Hızlı kaydırma:** Ekrandan çıkan hücrelerin bekleyen istekleri iptal edilmeli, en son görünenler önce yüklenmeli; bitmap'ler serbest bırakılmalı. → Task 7 testleri, Task 8 doğrulaması.
5. **Dosya değişirse:** Aynı yoldaki dosyanın boyutu veya tarihi değişirse önbellek bayat sayılıp yeniden üretilmeli. → Task 6 testi.

---

### Task 1: Paketler, örnek dosyalar ve ExifTool

**Files:**
- Modify: `Directory.Packages.props` (+ `Avalonia.Controls.ItemsRepeater` 11.1.5), `src/Ayikla.App/Ayikla.App.csproj`, `.gitignore` (+ `tools/exiftool/`)
- Create: `tools/get-exiftool.ps1`, `tests/get-samples.ps1`
- Create: `tests/Ayikla.Imaging.Tests/Samples/SampleFiles.cs`, `tests/Ayikla.Imaging.Tests/Samples/SampleFactAttribute.cs`, `SampleTheoryAttribute.cs`

**Interfaces:**
- Produces: `SampleFiles.Directory` (repo kökündeki `tests/samples`), `SampleFiles.Path(string fileName)`, `SampleFiles.AllRaw` (`TheoryData<string>`: 9 dosya adı), `SampleFiles.ExifToolPath` (`tools/exiftool/exiftool.exe` veya null); `[SampleFact]`/`[SampleTheory]`: örnek klasörü yoksa testi `Skip` eder ("tests/get-samples.ps1 çalıştırın").

- [ ] **Step 1:** `get-exiftool.ps1`: `exiftool-13.63_64.zip` SourceForge'dan indirilir, SHA-256 `7a4bff4b1d6ee15adef882837847f76c0ed23228d294feed285939b6c9b293bd` doğrulanır, `tools/exiftool/exiftool.exe` + `exiftool_files/` olarak açılır. `get-samples.ps1`: aşağıdaki 9 dosyayı `https://raw.pixls.us/data/<kaynak>` adresinden (yönlendirmeleri izleyerek) indirip SHA-256 doğrular; var olan ve hash'i tutan dosyayı atlar:

  | Yerel ad | Kaynak | SHA-256 |
  |---|---|---|
  | canon_5d4.CR2 | Canon/EOS 5D Mark IV/B13A0729.CR2 | 85bfec149261ffbae90797e45caae5e204e1e61ac62b92783925b5ee0f267d76 |
  | canon_r6.CR3 | Canon/EOS R6/Canon_EOS_R6_CRAW_ISO_100_nocrop_nodual.CR3 | 4775df76433b1e5844bc7a42b95d93efc8438c0a4cd9681e120e23fe3e3007e8 |
  | nikon_z6.NEF | Nikon/Z 6/DSC_0750.NEF | b4cdb8ecf8a971ec023dd242251c6cbfb19966914e37c2311dc9813a7ab5e15f |
  | sony_a7m3.ARW | Sony/ILCE-7M3/_DSC0009.ARW | 250784580ea527442c09004417bb0eead484f2bf3ee8f9121a776ac65bb50d0f |
  | fuji_xt3.RAF | Fujifilm/X-T3/AFXT2720.RAF | 24abd27b4a200f3170ea1579672944b807d0eb35bf21422a3937bb644f27f2eb |
  | olympus_em1m2.ORF | Olympus/E-M1MarkII/Olympus_EM1mk2_Standard_20MP.ORF | 4bc52d99e4fbf2f09335a3301a4634bc261a98441edb824434ec069f7026cd71 |
  | panasonic_g9.RW2 | Panasonic/DC-G9/P1000475.RW2 | 7c24fefb1f73ad45c42a0be0078e15b7e91deab1d623efceebfc3c4d0d06135c |
  | pentax_k1.PEF | Pentax/K-1/IMGP8550.PEF | 068c902e7b38ac31c7c6eca5c55f69ca395ec6aa7170489281b692a893d0fee9 |
  | pentax_k1.DNG | Pentax/K-1/IMGP8551.DNG | 350ad3378e5ed048292640cc3bc3893d5bf4be3d186042161b4384fb1f1aa577 |
- [ ] **Step 2:** App csproj: `tools/exiftool/**` varsa çıktıya `exiftool/` altında kopyalanır (`Condition="Exists(...)"`, `CopyToOutputDirectory=PreserveNewest`). ItemsRepeater paketi App'e eklenir.
- [ ] **Step 3:** `SampleFiles` + öznitelikler. Duman testi `All_samples_present` (`[SampleFact]`): 9 dosyanın hepsi var.
- [ ] **Step 4:** `dotnet build` 0 hata; `dotnet test` → yeni test geçer. Commit: `chore: Aşama 2 paketleri, örnek dosya ve ExifTool betikleri`.

---

### Task 2: Core modelleri ve arayüzler

**Files:**
- Create: `src/Ayikla.Core/Imaging/ExifOrientation.cs`, `PreviewImage.cs`, `PhotoMetadata.cs`, `JpegInfo.cs`, `IPreviewExtractor.cs`, `IMetadataReader.cs`, `IThumbnailRenderer.cs`, `PreviewExtractionException.cs`
- Create: `src/Ayikla.Core/Caching/FileStamp.cs`, `CachedPhoto.cs`, `IPhotoCache.cs`, `IThumbnailStore.cs`, `IThumbnailService.cs`, `ThumbnailResult.cs`
- Create: `src/Ayikla.Core/Imaging/PhotoMetadataFormatter.cs`
- Test: `tests/Ayikla.Core.Tests/Imaging/JpegInfoTests.cs`, `PhotoMetadataTests.cs`, `PhotoMetadataFormatterTests.cs`, `tests/Ayikla.Core.Tests/Caching/FileStampTests.cs`

**Interfaces (Produces):**
```csharp
namespace Ayikla.Core.Imaging;
public enum ExifOrientation { Normal = 1, FlipHorizontal = 2, Rotate180 = 3, FlipVertical = 4, Transpose = 5, Rotate90 = 6, Transverse = 7, Rotate270 = 8 }
public enum PreviewSource { EmbeddedJpeg, RawHalfSize, ExifTool, JpegFile }
public sealed record PreviewImage(byte[] JpegData, int Width, int Height, PreviewSource Source);   // Width/Height: döndürülmemiş JPEG boyutu
public sealed record PhotoMetadata(DateTime? CaptureTime, ExifOrientation Orientation, string? CameraModel,
                                   int? Iso, double? ExposureSeconds, double? FNumber, double? FocalLengthMm) {
    public static PhotoMetadata Empty { get; }        // Orientation = Normal, diğerleri null
    public static DateTime? CombineCaptureTime(DateTime? dateTimeOriginal, string? subSecTimeOriginal);
}
public static class JpegInfo { public static bool TryReadSize(ReadOnlySpan<byte> jpeg, out int width, out int height); }  // SOF0..SOF15 (C4, C8, CC hariç)
public static class PhotoMetadataFormatter { public static string Format(PhotoMetadata m); }
public interface IPreviewExtractor { Task<PreviewImage> ExtractAsync(string path, CancellationToken ct); }  // başarısızlıkta PreviewExtractionException
public interface IMetadataReader { PhotoMetadata Read(string path); }                                       // hata vermez, okunamazsa Empty
public interface IThumbnailRenderer { byte[] Render(PreviewImage preview, ExifOrientation orientation, int longEdge); }
public sealed class PreviewExtractionException(string message, Exception? inner = null) : Exception(message, inner);

namespace Ayikla.Core;
public interface IAppLog { void Info(string message); void Warn(string message, Exception? ex = null); }
public sealed class NullAppLog : IAppLog { public static NullAppLog Instance { get; } }   // hiçbir şey yazmaz

namespace Ayikla.Core.Caching;
public sealed record FileStamp(string Path, long Size, long LastWriteUtcTicks) { public static FileStamp FromFile(string path); }
public sealed record CachedPhoto(FileStamp Stamp, PhotoMetadata Metadata, int PreviewWidth, int PreviewHeight,
                                 PreviewSource? PreviewSource, string? Error);       // Error != null → önizleme alınamadı
public interface IPhotoCache { Task<CachedPhoto?> TryGetAsync(FileStamp stamp, CancellationToken ct); Task UpsertAsync(CachedPhoto photo, CancellationToken ct); }
public interface IThumbnailStore { string GetPath(string photoPath); Task WriteAsync(string photoPath, byte[] jpeg, CancellationToken ct); }
public sealed record ThumbnailResult(string? ThumbnailPath, PhotoMetadata Metadata, string? Error);
public interface IThumbnailService { Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct); }
```

- [ ] **Step 1: Failing testler:**
  - `JpegInfoTests`: OpenCV'siz, elle kurulmuş en küçük JPEG başlığı (SOI + APP0 + SOF0 1920×1080) → `true, 1920, 1080`; SOF2 (progressive) → boyut okunur; SOI yok → `false`; kesik başlık → `false` (istisna yok).
  - `PhotoMetadataTests.CombineCaptureTime`: `(2017-01-26 09:36:26, "83")` → `.830`; `"806"` → `.806`; `"5"` → `.500`; `null`/`""`/`"ab"` → saniye kesirsiz; tarih null → null.
  - `PhotoMetadataFormatterTests`: `(1/5000 s, f/2.8, ISO 100, 40 mm)` → `"1/5000 sn · f/2,8 · ISO 100 · 40 mm"`; `0.25 s` → `"1/4 sn"`; `1 s` → `"1 sn"`; `2.5 s` → `"2,5 sn"`; eksik alanlar atlanır; hepsi null → `""`. Sayılar `tr-TR`.
  - `FileStampTests.FromFile`: geçici dosya → boyut ve `LastWriteTimeUtc.Ticks` doğru; dosya değişince eşitlik bozulur.
- [ ] **Step 2:** `dotnet test tests/Ayikla.Core.Tests` → derleme hatası (tipler yok).
- [ ] **Step 3:** Tipleri uygula. Enstantane: `≥ 1 s` → ondalık (`"2,5 sn"`), `< 1 s` → `1/round(1/t)`.
- [ ] **Step 4:** Testler PASS. Commit: `feat(core): önizleme, meta veri ve önbellek modelleri`.

---

### Task 3: EXIF okuyucu (Imaging)

**Files:**
- Create: `src/Ayikla.Imaging/Metadata/MetadataReader.cs` (`MetadataReader : IMetadataReader`)
- Test: `tests/Ayikla.Imaging.Tests/Metadata/MetadataReaderTests.cs`, `tests/Ayikla.Imaging.Tests/TestImages.cs` (sentetik JPEG + EXIF yön üreticisi)

**Interfaces:**
- Produces: `TestImages.Jpeg(int width, int height, ExifOrientation? orientation = null, Scalar? markerColor = null)` → `byte[]` (OpenCV ile kodlanır; yön verilirse SOI'den sonra elle kurulmuş `APP1 "Exif\0\0"` + `II*\0` + tek girişli IFD0 (0x0112, SHORT) eklenir; sol üst 1/4 köşe işaret renginde).

- [ ] **Step 1: Failing testler:**
  - `[SampleTheory] Reads_capture_time_and_camera_from_every_raw_format(file)`: `CaptureTime` ve `CameraModel` null değil, `Orientation == Normal`.
  - `[SampleFact] Finds_exif_values_outside_first_sub_ifd`: `nikon_z6.NEF` → `CaptureTime == 2019-11-29 17:13:55.990`, `Iso == 100`, `ExposureSeconds == 1`, `FNumber ≈ 6.7`, `FocalLengthMm == 52`.
  - `Reads_orientation_from_jpeg`: `TestImages.Jpeg(400, 300, Rotate90)` geçici dosyaya → `Orientation == Rotate90`.
  - `Returns_empty_for_unreadable_file`: 0 baytlık `.CR2` → `PhotoMetadata.Empty`, istisna yok.
  - `Opens_source_read_only`: test dosyayı `FileShare.Read` ile açık tutarken `Read` çalışır.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula: `FileStream(Read, Read)` → `ImageMetadataReader.ReadMetadata(stream)`; yön `ExifIfd0Directory`'den, çekim değerleri `TagDateTimeOriginal` içeren ilk Exif dizininden (SubIFD, yoksa IFD0); ham değerler `TryGetRational` / `TryGetInt32` ile (açıklama metni değil). Her istisna yakalanır → `Empty`.
- [ ] **Step 4:** PASS. Commit: `feat(imaging): EXIF meta veri okuyucu`.

---

### Task 4: Önizleme çıkarıcılar (LibRaw, ExifTool, bileşik)

**Files:**
- Create: `src/Ayikla.Imaging/Preview/LibRawPreviewExtractor.cs`, `ExifToolPreviewExtractor.cs`, `JpegFilePreviewExtractor.cs`, `CompositePreviewExtractor.cs`, `ReadOnlyMappedFile.cs`
- Test: `tests/Ayikla.Imaging.Tests/Preview/*Tests.cs`

**Interfaces:**
- Consumes: `IPreviewExtractor`, `PreviewImage`, `JpegInfo`, `PreviewExtractionException` (Task 2)
- Produces:
  ```csharp
  public sealed class LibRawPreviewExtractor(IAppLog log, int minLongEdge = 1000) : IPreviewExtractor
  public sealed class ExifToolPreviewExtractor(string exifToolPath) : IPreviewExtractor
  public sealed class JpegFilePreviewExtractor : IPreviewExtractor
  public sealed class CompositePreviewExtractor(IPreviewExtractor jpeg, IPreviewExtractor primaryRaw, IPreviewExtractor? fallbackRaw, IAppLog log) : IPreviewExtractor
      // .jpg/.jpeg → jpeg; RAW → primaryRaw, PreviewExtractionException'da log.Warn + fallbackRaw; ikisi de başarısızsa son hata yükselir
  ```

- [ ] **Step 1: Failing testler:**
  - `[SampleTheory] LibRaw_extracts_largest_embedded_jpeg(file)`: `Source == EmbeddedJpeg`, `JpegData` `FF D8` ile başlar, uzun kenar ≥ 1000, `Width/Height` gerçek JPEG boyutu (`JpegInfo` ile).
  - `[SampleFact] LibRaw_picks_full_size_preview_in_cr3`: `canon_r6.CR3` → uzun kenar > 1620 (0×0 görünen 2,29 MB'lık önizleme seçilir).
  - `[SampleFact] LibRaw_falls_back_to_half_size_when_preview_is_small`: `minLongEdge: 100_000` ile `olympus_em1m2.ORF` → `Source == RawHalfSize`, uzun kenar 2000–3000, bilgi log'a yazıldı (sahte `IAppLog`).
  - `[SampleFact] Works_with_turkish_characters_in_path`: örnek CR3 `…/Düğün ıİşğ/IMG ç.CR3` adlı geçici dosyaya kopyalanır → LibRaw ve ExifTool ikisi de önizleme verir.
  - `[SampleFact] Opens_source_read_only`: dosya testte `FileShare.Read` ile açık tutulurken LibRaw çıkarımı çalışır.
  - `Corrupt_file_throws_preview_extraction_exception`: 0 bayt ve ilk 64 KB'ı kesilmiş CR2 → `PreviewExtractionException` (başka tür değil, süreç çökmez).
  - `[SampleFact] ExifTool_extracts_jpg_from_raw`: `nikon_z6.NEF` → `Source == ExifTool`, uzun kenar 6048.
  - `Composite_uses_fallback_when_primary_fails`: sahte birincil `PreviewExtractionException` atar → yedeğin sonucu döner. `Composite_routes_jpeg_files_to_jpeg_extractor`: `.JPG` → yalnızca jpeg çıkarıcı çağrılır. `Composite_rethrows_when_all_fail`.
  - `Jpeg_file_extractor_reads_bytes_and_size`: `TestImages.Jpeg(800, 600)` → `Source == JpegFile`, 800×600.
- [ ] **Step 2:** FAIL.
- [ ] **Step 3: Uygula.** LibRaw: `ReadOnlyMappedFile` (FileStream Read/Read + `MemoryMappedFile` Read + işaretçi; `IDisposable`) → `LibRawNative.Initialize` → `OpenBuffer` (hata → `LibRawNative.Close` + exception) → `new RawContext(handle)`; `ThumbnailList`'ten biçimi `Jpeg` olan en büyük `Length`, yoksa en büyük `Length`; `UnpackThumbnail(i)` → `MakeDcrawMemoryThumbnail()`; `ImageType != Jpeg` (bitmap) ise OpenCV ile JPEG'e (kalite 95) kodlanır. Boyut `JpegInfo`'dan; uzun kenar `< minLongEdge` → `DcrawProcess(o => o.HalfSize = true)` + `MakeDcrawMemoryImage()` → BGR `Mat` → JPEG 95, `Source = RawHalfSize`, log: `"{dosya}: gömülü önizleme {w}×{h}, RAW yarım boyutta çözüldü"`. Tüm LibRaw hataları `PreviewExtractionException`'a sarılır. ExifTool: UTF-8 argüman dosyası (`-@ args.txt`, `-charset filename=utf8`, `-b`, `-JpgFromRaw`, yol); boş çıktı → `-PreviewImage` ile tekrar; `CreateNoWindow`, stdout ikili okunur, 30 s zaman aşımı, `ct` ile süreç sonlandırılır; argüman dosyası `Path.GetTempPath()` altında, **silinmez**, sabit adla (iş parçacığı başına) üzerine yazılır.
- [ ] **Step 4:** PASS. Commit: `feat(imaging): LibRaw, ExifTool ve JPEG önizleme çıkarıcıları`.

---

### Task 5: Küçük resim üretici (Imaging)

**Files:**
- Create: `src/Ayikla.Imaging/Preview/ThumbnailRenderer.cs` (`ThumbnailRenderer : IThumbnailRenderer`)
- Test: `tests/Ayikla.Imaging.Tests/Preview/ThumbnailRendererTests.cs`

- [ ] **Step 1: Failing testler** (`TestImages.Jpeg` ile):
  - `Scales_long_edge_to_requested_size`: 4000×3000 → çıktı 320×240.
  - `Never_upscales`: 200×150 → 200×150.
  - `Applies_orientation`: 400×300, sol üst köşe kırmızı, `Rotate90` → çıktı 240×320 ve kırmızı köşe **sağ üstte**; `Rotate180` → sağ altta; `Rotate270` → sol altta; `FlipHorizontal` → sağ üstte (çıktı 320×240).
  - `Does_not_apply_embedded_exif_orientation_twice`: JPEG'in içinde `Rotate90` EXIF'i var, `Render(..., Rotate90, 320)` → 240×320 (480×… değil, kırmızı köşe sağ üstte).
  - `Output_is_jpeg`: `FF D8` ile başlar.
- [ ] **Step 2:** FAIL. **Step 3:** `Cv2.ImDecode(data, ReducedColorN | IgnoreOrientation)`. `N`: 8, 4, 2, 1 içinden `uzunKenar / N ≥ longEdge` sağlayan en büyüğü. Ardından `Resize(INTER_AREA)`, sonra yön (`Rotate`/`Flip`/`Transpose`), en son `ImEncode(".jpg", JpegQuality 85)`. Tüm `Mat`'ler `using`.
- [ ] **Step 4:** PASS. Commit: `feat(imaging): yön düzeltmeli küçük resim üretici`.

---

### Task 6: SQLite önbellek ve küçük resim deposu (Infrastructure)

**Files:**
- Create: `src/Ayikla.Infrastructure/Caching/AppDataPaths.cs`, `SqlitePhotoCache.cs`, `FileThumbnailStore.cs`
- Test: `tests/Ayikla.Infrastructure.Tests/Caching/SqlitePhotoCacheTests.cs`, `FileThumbnailStoreTests.cs`

**Interfaces:**
- Produces: `AppDataPaths(string root)` + `AppDataPaths.Default` (`%LocalAppData%/Ayikla`), `.CacheDatabase`, `.ThumbnailDirectory`; `SqlitePhotoCache(string databasePath) : IPhotoCache, IDisposable`; `FileThumbnailStore(string directory) : IThumbnailStore`.

Şema (v1, `PRAGMA user_version = 1`, `journal_mode = WAL`): `photos(path TEXT PRIMARY KEY, size INTEGER, mtime_ticks INTEGER, capture_ticks INTEGER NULL, orientation INTEGER, camera TEXT NULL, iso INTEGER NULL, exposure REAL NULL, fnumber REAL NULL, focal REAL NULL, preview_width INTEGER, preview_height INTEGER, preview_source INTEGER NULL, error TEXT NULL)`. Sonraki aşamalar şemayı `user_version`'a göre ileri taşır.

- [ ] **Step 1: Failing testler** (geçici klasörde):
  - `Roundtrips_all_fields`: tüm alanları dolu bir `CachedPhoto` → `TryGetAsync` aynısını döner (DateTime ms hassasiyetiyle).
  - `Returns_null_when_size_or_time_changed`: aynı yol, farklı boyut → null; farklı `mtime` → null.
  - `Upsert_replaces_stale_row`: yeni damga ile yazılır, eskisi bulunmaz, yenisi bulunur.
  - `Persists_across_instances`: dispose → yeni örnek → kayıt duruyor.
  - `Stores_errors`: `Error = "bozuk"` kaydı geri okunur.
  - `Concurrent_upserts_do_not_fail`: 4 paralel görev × 100 kayıt → hepsi okunur.
  - `Store_path_is_stable_and_overwrites`: aynı yol → aynı dosya adı (`{XxHash64(path, OrdinalIgnoreCase normalize: ToUpperInvariant):x16}.jpg`), iki yazımdan sonra klasörde 1 dosya, içerik ikinci yazım.
  - `Creates_directories_on_first_use`.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula (bağlantı havuzu, her işlemde yeni `SqliteConnection`, yazmalar `SemaphoreSlim(1)` ile sıralı, parametreli SQL). Depo yazımı: geçici ada yaz → `File.Move(overwrite: true)` (yarım dosya okunmasın).
- [ ] **Step 4:** PASS. Commit: `feat(infrastructure): SQLite önbellek ve küçük resim deposu`.

---

### Task 7: Küçük resim servisi (Infrastructure)

**Files:**
- Create: `src/Ayikla.Infrastructure/Caching/ThumbnailService.cs` (`ThumbnailService : IThumbnailService`)
- Test: `tests/Ayikla.Infrastructure.Tests/Caching/ThumbnailServiceTests.cs` (sahte çıkarıcı/okuyucu/üretici; gerçek `SqlitePhotoCache` + `FileThumbnailStore` geçici klasörde)

**Interfaces:**
- Consumes: Task 2 arayüzleri; `SqlitePhotoCache`, `FileThumbnailStore` (Task 6).
- Produces: `ThumbnailService(IPreviewExtractor, IMetadataReader, IThumbnailRenderer, IPhotoCache, IThumbnailStore, IAppLog, int maxParallel = 4, int longEdge = 320)`.

Davranış: `GetAsync(item, ct)` → `FileStamp.FromFile(item.PrimaryPath)`; önbellekte varsa ve (hata kaydıysa ya da küçük resim dosyası varsa) hemen döner. Yoksa iş **LIFO** kuyruğuna girer (en son istenen ilk işlenir); en fazla `maxParallel` iş aynı anda çalışır. İş başlamadan `ct` iptal edilirse çıkarıcı hiç çağrılmaz ve görev iptal olur. İşte: meta veri oku → önizleme çıkar → küçük resim üret → depoya yaz → önbelleğe yaz. `PreviewExtractionException` → `Error = "Önizleme alınamadı"` önbelleğe yazılır, sonuç hata ile döner (istisna yok). Aynı öğe için eşzamanlı ikinci istek aynı işe bağlanır (iki kez çıkarılmaz).

- [ ] **Step 1: Failing testler:**
  - `Generates_thumbnail_and_caches_it`: ilk çağrı → çıkarıcı 1 kez; ikinci çağrı → çıkarıcı yine 1 (önbellekten), `ThumbnailPath` var olan dosya.
  - `Regenerates_when_file_changes`: dosyaya bayt eklenir → çıkarıcı 2 kez.
  - `Caches_extraction_failures`: çıkarıcı hata atar → sonuç `Error != null`; ikinci çağrıda çıkarıcı tekrar çağrılmaz.
  - `Processes_most_recent_request_first`: `maxParallel: 1`, ilk iş bir kapıda bekletilir; A, B, C sırayla istenir; kapı açılınca işlenme sırası C, B, A.
  - `Cancelled_queued_request_never_runs`: `maxParallel: 1`, kuyruktaki B iptal edilir → B için çıkarıcı çağrılmaz, görev `OperationCanceledException`.
  - `Concurrent_requests_for_same_item_share_work`: aynı öğe için 3 eşzamanlı çağrı → çıkarıcı 1 kez.
  - `Missing_file_returns_error_without_throwing`: silinmiş/olmayan yol → `Error != null`.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(infrastructure): öncelikli küçük resim servisi`.

---

### Task 8: Sanallaştırılmış küçük resim ızgarası (App)

**Files:**
- Create: `src/Ayikla.App/ViewModels/PhotoTileViewModel.cs`, `src/Ayikla.App/Views/PhotoGrid.axaml(.cs)`, `src/Ayikla.App/Services/AppLog.cs` (`IAppLog` → `%LocalAppData%/Ayikla/logs/ayikla.log`, günlük dosya, ekleme modunda)
- Modify: `MainWindowViewModel.cs` (`Items` → `IReadOnlyList<PhotoTileViewModel> Tiles`, `TileSize`), `MainWindow.axaml`, `App.axaml.cs` (bileşim), `Theme/Icons.axaml` (+ `IconImageOff`), `Theme/Styles.axaml`

**Interfaces:**
- Consumes: `IThumbnailService` (Task 7), tüm Imaging uygulamaları (Task 3–5), `SqlitePhotoCache`/`FileThumbnailStore`/`AppDataPaths` (Task 6).
- Produces:
  ```csharp
  public partial class PhotoTileViewModel(PhotoItem item, IThumbnailService thumbnails) : ObservableObject {
      public PhotoItem Item { get; }
      [ObservableProperty] Bitmap? thumbnail; [ObservableProperty] bool isLoading; [ObservableProperty] string? error;
      [ObservableProperty] string toolTip;                    // "IMG_0001 · CR2 + JPG\n1/250 sn · f/2,8 · ISO 400 · 50 mm\n11.11.2026 14:03:22"
      public void Realize();   // görünür oldu: istek başlat (zaten yüklüyse/yükleniyorsa hiçbir şey yapma)
      public void Release();   // görünmez oldu: bekleyen isteği iptal et, Thumbnail = null, eski Bitmap'i Dispose et
  }
  ```

- [ ] **Step 1:** `PhotoGrid`: `ScrollViewer` > `ItemsRepeater` (`UniformGridLayout`, `MinItemWidth/Height = TileSize`, `MinColumnSpacing/MinRowSpacing = 8`, `ItemsStretch = Uniform`). `ElementPrepared` → `tile.Realize()`, `ElementClearing` → `tile.Release()`. Hücre: `SurfaceBrush` zemin, köşe 8, küçük resim `Stretch=Uniform` + 4 px iç boşluk; alt satırda ad (12 px, kırpılır) ve format rozeti; yüklenirken hafif yer tutucu, hata varsa `IconImageOff` + "Önizleme alınamadı" (11 px, `SecondaryTextBrush`); `ToolTip.Tip = ToolTip`.
- [ ] **Step 2:** Bitmap yükleme arka planda: `Task.Run(() => new Bitmap(path))` sonrası UI iş parçacığında atama; `Realize` → `Release` → `Realize` yarışında eski isteğin sonucu atanmaz (istek sürüm sayacı).
- [ ] **Step 3:** Üst çubuğa hücre boyutu kaydırıcısı (`Slider`, 120–320, varsayılan 180, 120 px genişlik, `ToolTip` "Küçük resim boyutu"). `MainWindowViewModel.TileSize` → `UniformGridLayout`.
- [ ] **Step 4:** Bileşim (`App.axaml.cs`): `AppDataPaths.Default`, `SqlitePhotoCache`, `FileThumbnailStore`, `CompositePreviewExtractor(new JpegFilePreviewExtractor(), new LibRawPreviewExtractor(log), exiftool varsa new ExifToolPreviewExtractor(...))`, `MetadataReader`, `ThumbnailRenderer`, `ThumbnailService`. ExifTool yolu: `AppContext.BaseDirectory/exiftool/exiftool.exe`; yoksa log'a uyarı, yedek yok. Uygulama kapanırken önbellek `Dispose`.
- [ ] **Step 5: Doğrulama.**
  1. `dotnet build` 0 hata 0 uyarı.
  2. Uygulamayı `tests/samples` argümanıyla aç, ekran görüntüsü: 9 hücrenin hepsinde küçük resim var, hata yok.
  3. Tekrar aç: küçük resimler önbellekten gelir (log'da çıkarma satırı yok).
  4. Ölçek testi: scratchpad'de 9 örneğe giden 5.000 sabit bağlantı (`mklink /H`, kopya değil) içeren klasör → uygulamayı aç, ekran görüntüsü; işlem belleği (Working Set) ölçülür ve raporlanır. Kaydırmanın akıcılığı kullanıcı tarafından elle denenir.
- [ ] **Step 6:** Commit: `feat(app): sanallaştırılmış küçük resim ızgarası`.

---

### Task 9: Aşama sonu doğrulaması

- [ ] **Step 1:** `dotnet build Ayikla.sln -c Release` → 0 hata, 0 uyarı.
- [ ] **Step 2:** `dotnet test Ayikla.sln` → tümü PASS (örnek dosyalı testler dahil, atlanan yok).
- [ ] **Step 3:** Yasak arama: `src/` altında `File.Delete`, `Directory.Delete`, `FileAccess.Write`/`ReadWrite` (yalnızca `Infrastructure/Caching` altında, önbellek klasörü için izinli), `CascadeClassifier`, `Dnn`, `onnx`, `TensorFlow`, `Microsoft.ML`.
- [ ] **Step 4:** Kullanıcıya rapor: 9 formatın sonuç tablosu (önizleme boyutu, kaynak), ekran görüntüleri, 5.000 hücrede bellek, kararlar.
