# Aşama 6: Dosya İşlemleri ve Güvenlik — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** SD karttan XxHash64 doğrulamalı içe aktarma; elenen kareler için üç işlem modu (XMP etiketi, `_Elenenler`'e taşıma, çöp kutusu); her işlemin JSON günlüğe yazılması ve tüm modlarda "Son işlemi geri al"; özet onay penceresi. Hiçbir kod yolunda kalıcı silme yok.

**Architecture:** Core işlem modellerini, arayüzleri ve onay metnini tutar. Infrastructure'da `XmpSidecar` (birleştirerek yazma), `OperationJournalStore` (JSON), `FileActionService : IFileActionService` (üç mod + geri alma), `WindowsTrashService : ITrashService` (Shell API ile çöpe gönderme ve geri yükleme), `MacTrashService` (yalnız derlenir) ve `CardImportService` (doğrulamalı kopya) bulunur. App, onay penceresini, uygula / geri al komutlarını, işlem modu ayarını ve kart içe aktarma akışını ekler; dosyalar taşındıktan / geri alındıktan sonra klasörü önbellekten yeniden tarar.

**Tech Stack:** mevcut yığın; `System.IO.Hashing` (XxHash64), `System.Text.Json`, `System.Xml.Linq`; Windows Shell (P/Invoke `SHFileOperationW`, COM `Shell.Application`). Yeni NuGet paketi yok.

**Spec:** `CLAUDE.md` (Bölüm 2.2, 2.3, 2.5, 4 (`IFileActionService`, `ITrashService`), 8.1, 8.2, 8.3, 9.3 (ayarlar: işlem modu, XMP seçenekleri), 9.4 (`Ctrl+Z`, `Ctrl+Enter`), 10 / Aşama 6, 11 (dosya güvenliği testi))

## Global Constraints

- Önceki kısıtlar geçerli. **`File.Delete`, `Directory.Delete`, `FileInfo.Delete`, `DirectoryInfo.Delete` `src/` içinde hiçbir yerde yok** (Task 8 testi taramayla doğrular). Testlerin kendi geçici klasörlerini temizlemesi `tests/` içindedir ve bu kurala tabi değildir.
- Kaynak çıkarılabilir sürücüdeyse (`DriveType.Removable`) yalnız okunur (`FileAccess.Read, FileShare.Read`) ve **karta asla yazılmaz**; uygulama "Kopyala ve içe aktar" moduna geçer, kart üzerinde analiz yapılmaz. Dosya işlemleri çıkarılabilir sürücüdeki dosyaya uygulanmaz.
- İçe aktarma: hedef `Hedef/YYYY-MM-DD/`; her kopya **XxHash64** ile doğrulanır; uyuşmazlıkta bir kez yeniden denenir, yine olmazsa hata raporlanır; hedefte aynı hash'li dosya varsa atlanır; ilerleme ve MB/sn gösterilir. RAW + JPEG çifti birlikte kopyalanır.
- XMP modu: elenen → `xmp:Rating="-1"` ve `xmp:Label="Red"`; önerilen → `xmp:Label="Green"`. Var olan `.xmp` **üzerine yazılmaz, birleştirilir** (diğer etiketler korunur). Lightroom notu ayarlarda gösterilir: "Lightroom'un Reject bayrağı XMP'de saklanmaz; en güvenilir yol renk etiketidir."
- Taşıma modu (varsayılan): aynı klasördeki `_Elenenler` alt klasörüne RAW + JPEG + XMP birlikte.
- Çöp kutusu modu: Windows'ta işletim sisteminin geri dönüşüm kutusu; macOS ayrı `ITrashService` uygulaması.
- Her işlem günlüğe (JSON, uygulama veri klasörü) yazılır: dosya, eski konum, yeni konum, zaman. "Son işlemi geri al" düğmesi ve `Ctrl+Z`; uygulama yeniden açıldıktan sonra da çalışır.
- İşlem öncesi özet onay: "143 fotoğraf _Elenenler klasörüne taşınacak (87 bulanık, 31 karanlık, 25 göz kapalı). Devam edilsin mi?" Kullanıcı onaylamadan hiçbir dosyaya işlem yapılmaz. `Ctrl+Enter` onaylananları uygular (önce onay penceresi).
- Kabul: hiçbir kod yolunda `File.Delete` yok; geri alma **tüm modlarda** çalışır; taşı → geri al sonrası dosyalar ve hash'leri birebir aynı.

- **Ek formatlar (kullanıcı isteği, 2026-11-12):** RAW ve JPEG'e ek olarak **PNG** ve **HEIC / HEIF** (`.heic`, `.heif`, `.hif`). Aşama 6 işlemleri bu formatları da kapsar.

## Review Focus

1. **Geri almada hedef dolu** (aynı adda dosya yeniden oluşmuş): üzerine yazılmaz, o dosya atlanıp raporlanır, diğerleri geri alınır. → Task 3 testi.
2. **XMP'yi işlemden sonra başka program (Lightroom) değiştirdi:** geri alma bizim yazdığımızdan farklı içeriği ezmez, atlar ve raporlar. → Task 3 testi.
3. **Bozuk / geçersiz XML sidecar:** üzerine yazılmaz, hata raporlanır, işlem diğer dosyalarla sürer. → Task 2 testi.
4. **Kart içe aktarmada kopya bozulması:** bozuk kopya "başarılı" sayılmaz, bir kez yeniden denenir; kalıcı hata raporlanır, bozuk kopya hedefte geçerli dosya gibi kalmaz. → Task 5 testi.
5. **Kısmi başarısızlık** (dosya kilitli / salt okunur): işlem diğer dosyalarla sürer, günlüğe yalnız başarılı adımlar yazılır, geri alma yalnız onları geri alır. → Task 3 testi.

---

### Task 0: PNG ve HEIC / HEIF desteği (kullanıcı isteği)

**Files:**
- Modify: `src/Ayikla.Core/Files/SupportedFormats.cs`, `PhotoGrouper.cs`, `src/Ayikla.Core/Imaging/PreviewImage.cs`, `src/Ayikla.Imaging/Preview/CompositePreviewExtractor.cs`, `src/Ayikla.Imaging/Analysis/FrameDecoder.cs`, `Directory.Packages.props` (+ `Magick.NET-Q8-x64` **14.17.2**), `THIRD-PARTY-NOTICES.md`, boş durum metni (`MainWindow.axaml`)
- Create: `src/Ayikla.Imaging/Preview/ImageFilePreviewExtractor.cs`
- Test: `tests/Ayikla.Core.Tests/Files/SupportedFormatsTests.cs`, `PhotoGrouperTests.cs`, `tests/Ayikla.Imaging.Tests/Preview/ImageFilePreviewExtractorTests.cs`

Kararlar:
- `SupportedFormats.ImageExtensions` = `.jpg .jpeg .png .heic .heif .hif`; `IsImage`; `IsSupported = IsRaw || IsImage`. RAW ile aynı adlı **görüntü** (JPEG veya HEIF; Canon RAW + HEIF) çift olur; birden çok aday varsa JPEG önce, sonra HEIF, sonra PNG. `PhotoItem.JpegPath` adı korunur, anlamı "eşlik eden görüntü" olarak belgelenir (ruling: geniş yeniden adlandırma yerine).
- `PreviewSource.ImageFile` (PNG), `PreviewSource.HeifDecoded`; `PreviewImage.IsOriented` (true → çözücü EXIF yönünü uygulamaz; HEIF'te yön dönüşümleri kapsayıcıda olduğundan çözülen pikseller zaten döndürülmüştür — çift döndürme olmasın).
- PNG: dosyanın kendisi önizlemedir (OpenCV çözer; boyut PNG IHDR'den). HEIF: Magick.NET ile çözülüp tam çözünürlükte JPEG (kalite 92) olarak önizleme yapılır; HEIF okuma desteklenmiyorsa (`MagickFormatInfo`) kalıcı hata "HEIF çözücü yok".
- Kaynak her zaman `FileAccess.Read, FileShare.Read` ile okunur.

- [ ] **Step 1: Failing testler:** uzantılar (büyük / küçük harf); `IMG_1.CR3 + IMG_1.HIF` → tek öğe `CR3 + HIF`; `IMG_2.NEF + IMG_2.JPG + IMG_2.HEIC` → NEF + JPG çifti, HEIC ayrı öğe; PNG önizleme: 640×480 PNG → `ImageFile`, boyut doğru, `FrameAnalyzer` analiz eder; 16 bit ve alfa kanallı PNG de çözülür; HEIF: Magick.NET HEIC yazabiliyorsa testte üretilen 1200×800 HEIC → `HeifDecoded`, `IsOriented`, boyut doğru, kare çözülür; yazamıyorsa bu test `tests/samples` içindeki bir HEIC örneğiyle `SampleFact` olur (örnek `get-samples.ps1`'e SHA-256 ile eklenir); bozuk HEIC → kalıcı `PreviewExtractionException`.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS (tüm çözüm). Commit: `feat: PNG ve HEIC / HEIF desteği`.

---

### Task 1: İşlem modelleri, arayüzler, onay metni

**Files:**
- Create: `src/Ayikla.Core/Actions/ActionModels.cs`, `ConfirmationText.cs`
- Test: `tests/Ayikla.Core.Tests/Actions/ConfirmationTextTests.cs`

**Interfaces (Produces):**
```csharp
namespace Ayikla.Core.Actions;
public enum ActionMode { TagXmp, MoveToRejectFolder, MoveToTrash }       // varsayılan MoveToRejectFolder
public enum ActionKind { Reject, Recommend }                            // Recommend yalnız XMP modunda yeşil etiket
/// Reasons: kareyi eleme sebebi (verdict'ten; elle elenmişte boş).
public sealed record ActionRequest(PhotoItem Item, ActionKind Kind, IReadOnlyList<CullReason> Reasons);
public enum JournalStepKind { Moved, Trashed, XmpCreated, XmpUpdated }
/// Moved/Trashed: Source → Destination. XmpCreated: Destination yeni dosya. XmpUpdated: PreviousContent eski içerik.
/// WrittenContent: XMP'ye bizim yazdığımız (geri almada değişmiş mi kontrolü).
public sealed record JournalStep(JournalStepKind Kind, string Source, string? Destination, string? PreviousContent, string? WrittenContent, DateTime AtUtc);
public sealed record ActionJournal(Guid Id, DateTime StartedUtc, ActionMode Mode, IReadOnlyList<JournalStep> Steps, bool Undone);
public sealed record ActionFailure(string Path, string Message);
public sealed record ActionResult(ActionJournal Journal, IReadOnlyList<ActionFailure> Failures);
public sealed record UndoResult(int Restored, IReadOnlyList<ActionFailure> Failures);
public interface IFileActionService
{
    Task<ActionResult> ApplyAsync(IReadOnlyList<ActionRequest> approved, ActionMode mode, CancellationToken ct);
    Task<UndoResult> UndoAsync(ActionJournal journal, CancellationToken ct);
    ActionJournal? LastUndoable();
}
/// Windows ve macOS için ayrı uygulama. Dönen alındı geri yüklemede kullanılır.
public sealed record TrashReceipt(string OriginalPath, DateTime TrashedAtUtc, string? TrashLocation);
public interface ITrashService { TrashReceipt MoveToTrash(string path); void Restore(TrashReceipt receipt); }
public static class ConfirmationText { public static string Format(IReadOnlyList<ActionRequest> requests, ActionMode mode); }
```
Ruling (spec imzasından sapma): `ApplyAsync` `Verdict` yerine `ActionRequest` alır — RAW + JPEG çifti ve elle elenmiş kareler için `PhotoItem` gerekir; `ITrashService.MoveToTrash` geri yükleme için alındı döner.

Onay metni: sebep sayıları kareyi **ilk sebebine** göre sayar (toplam = fotoğraf sayısı; sıra Bulanık, Karanlık, Patlak, Göz kapalı, Benzer, elle); sıfır olanlar yazılmaz.
- Taşıma: `143 fotoğraf _Elenenler klasörüne taşınacak (87 bulanık, 31 karanlık, 25 göz kapalı). Devam edilsin mi?`
- Çöp: `143 fotoğraf çöp kutusuna gönderilecek (…). Devam edilsin mi?`
- XMP: `143 fotoğraf XMP ile "elendi" olarak etiketlenecek (…); 12 önerilen kare yeşil etiket alacak. Dosyalara dokunulmaz. Devam edilsin mi?` (önerilen yoksa o parça yazılmaz)
- Elle elenen: `5 elle`.

- [ ] **Step 1: Failing testler:** spec örneği birebir (87 bulanık + 31 karanlık + 25 göz kapalı → yukarıdaki cümle); çok sebepli kare yalnız ilk sebebinde sayılır; elle elenen `elle`; çöp ve XMP cümleleri; sayılar Türkçe binlik ayıraçlı (`1.204 fotoğraf`).
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(core): dosya işlemi modelleri ve onay metni`.

---

### Task 2: XMP sidecar birleştirme

**Files:**
- Create: `src/Ayikla.Infrastructure/Actions/XmpSidecar.cs`
- Test: `tests/Ayikla.Infrastructure.Tests/Actions/XmpSidecarTests.cs`

**Interfaces:** Produces `public static class XmpSidecar { public static string SidecarPath(PhotoItem item); public static string Create(ActionKind kind); public static string Merge(string existing, ActionKind kind); }` — `SidecarPath`: birincil dosyanın adı + `.xmp` (`IMG_0001.CR2` → `IMG_0001.xmp`; Lightroom / Bridge kuralı). `Merge` geçersiz XML'de `XmpFormatException` fırlatır.

Birleştirme: `x:xmpmeta/rdf:RDF/rdf:Description` bulunur (yoksa eklenir); `xmp:Rating` ve `xmp:Label` hem öznitelik hem öğe biçiminde aranır, öğe biçimi kaldırılıp öznitelik yazılır; diğer tüm öznitelik / öğe / ad alanı aynen kalır. Reject → Rating `-1`, Label `Red`; Recommend → yalnız Label `Green` (Rating'e dokunulmaz).

- [ ] **Step 1: Failing testler:** `Create(Reject)` geçerli XMP, `xmp:Rating="-1" xmp:Label="Red"`; Lightroom benzeri mevcut sidecar (`crs:` ayarları, `dc:subject` anahtar kelimeleri, `xmp:Rating="3"`) birleştirilince Rating `-1`, Label `Red`, `crs:Exposure2012` ve anahtar kelimeler aynen; öğe biçimli `<xmp:Rating>4</xmp:Rating>` tek özniteliğe dönüşür; `Recommend` Rating'e dokunmaz; `rdf:Description` yoksa eklenir; geçersiz XML → `XmpFormatException`; `SidecarPath` RAW + JPEG çiftinde tek yol.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(infrastructure): XMP sidecar birleştirme`.

---

### Task 3: İşlem günlüğü ve taşıma / XMP modları

**Files:**
- Create: `src/Ayikla.Infrastructure/Actions/OperationJournalStore.cs`, `FileActionService.cs`, `src/Ayikla.Infrastructure/Files/DriveInfoProvider.cs`
- Modify: `src/Ayikla.Infrastructure/Caching/AppDataPaths.cs` (+ `JournalDirectory` = `Root/journal`)
- Test: `tests/Ayikla.Infrastructure.Tests/Actions/FileActionServiceTests.cs`, `OperationJournalStoreTests.cs`

**Interfaces:**
- Produces: `OperationJournalStore(string directory)` — `Save(ActionJournal)` (`yyyyMMdd-HHmmss-<id>.json`, atomik: `.tmp` + `File.Move(overwrite)`), `IReadOnlyList<ActionJournal> LoadAll()`; `public interface IDriveInfoProvider { bool IsRemovable(string path); }` (+ gerçek uygulama `DriveInfo`); `FileActionService(OperationJournalStore journal, ITrashService trash, IDriveInfoProvider drives, IAppLog log)`.

Davranış: istek başına dosyalar = `PhotoItem.Files` + varsa sidecar. Taşıma: `<klasör>/_Elenenler/<ad>` (klasör yoksa oluşturulur; ad çakışırsa `ad_1.ext`, RAW + JPEG + XMP aynı soneki alır), `File.Move` (aynı birim). XMP: sidecar yoksa `Create` (XmpCreated), varsa `Merge` (XmpUpdated, PreviousContent). Her adım başarıdan **sonra** günlüğe eklenir; günlük işlem sonunda (ve iptalde) kaydedilir; adımı olmayan işlem kaydedilmez. Çıkarılabilir sürücüdeki dosya → hata, dokunulmaz. Geri alma adımları **ters sırada** uygular: Moved → hedef boşsa geri taşı; XmpUpdated → mevcut içerik `WrittenContent` ise `PreviousContent` yazılır, değilse atlanır; XmpCreated → içerik bizimki ise sidecar `ITrashService` ile çöpe (silme yok); Trashed → `ITrashService.Restore`. Sonunda günlük `Undone = true` olarak yeniden kaydedilir. `LastUndoable` = en yeni `Undone == false` günlük.

- [ ] **Step 1: Failing testler** (geçici klasör, sahte çöp ve sürücü):
  - `Move_then_undo_restores_files_byte_for_byte` (Bölüm 11): RAW + JPEG + XMP çifti `_Elenenler`'e gider, geri alınca yerlerine döner, XxHash64'leri birebir aynı, `_Elenenler` boş kalır (klasör silinmez).
  - Ad çakışması `_Elenenler`'de → `_1` soneki, çiftin tüm dosyaları aynı sonekle.
  - **`Undo_skips_occupied_original_path`**: geri almadan önce eski yolda yeni dosya → o dosya atlanır, `Failures`'da; diğerleri geri döner; yeni dosyanın içeriği değişmez.
  - **`Partial_failure_journals_only_successes`**: bir dosya kilitli (açık `FileStream`, `FileShare.None`) → o istek hata, diğerleri taşınır; günlükte yalnız başarılı adımlar; geri alma yalnız onları döndürür.
  - XMP: yoksa oluşturulur (reject kırmızı, recommend yeşil); varsa birleştirilir; geri alma eski içeriği birebir geri yazar; oluşturulanı sahte çöpe gönderir.
  - **`Undo_does_not_overwrite_xmp_changed_afterwards`**: işlemden sonra sidecar değişti → atlanır, raporlanır, içerik korunur.
  - Bozuk sidecar → o kare hata, diğerleri etiketlenir.
  - Çıkarılabilir sürücü sahtesi → hiçbir dosyaya dokunulmaz, hata.
  - `LastUndoable`: yeni `FileActionService` örneği (uygulama yeniden açıldı) aynı klasörden son işlemi bulur; geri alınmış işlem bir daha önerilmez.
  - Günlük JSON gidiş-dönüş: tüm alanlar birebir.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(infrastructure): taşıma ve XMP modları, işlem günlüğü, geri alma`.

---

### Task 4: Çöp kutusu modu

**Files:**
- Create: `src/Ayikla.Infrastructure/Actions/WindowsTrashService.cs`, `MacTrashService.cs`, `TrashServiceFactory.cs`
- Modify: `FileActionService.cs` (Trashed adımı)
- Test: `tests/Ayikla.Infrastructure.Tests/Actions/TrashModeTests.cs`, `RecycleBinIntegrationTests.cs`

**Interfaces:** `WindowsTrashService : ITrashService` — `MoveToTrash`: `SHFileOperationW(FO_DELETE, FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI)` (spec'teki `Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(..., SendToRecycleBin)` ile aynı Windows çağrısı; VB derlemesi Windows Forms çerçevesi gerektirdiği için doğrudan çağrılır — ruling); başarı sonrası dosya yoksa alındı döner. `Restore`: STA iş parçacığında `Shell.Application` → `Namespace(10)` öğelerinden özgün klasör + ad eşleşen ve silinme zamanı alındıdan sonra olan en yenisi, `InvokeVerb("undelete")`; bulunamazsa `TrashRestoreException`. `MacTrashService`: `~/.Trash/<ad>` (çakışmada sonek) `File.Move`, geri yükleme ters taşıma (derlenir, bu makinede test edilemez — ruling). `TrashServiceFactory.Create()` işletim sistemine göre seçer.

- [ ] **Step 1: Failing testler:** sahte çöple çöp modu: istek dosyaları çöpe, günlükte Trashed + alındı bilgisi, geri alma `Restore`'u ters sırayla çağırır, dosyalar birebir döner; **gerçek geri dönüşüm kutusu testi** (`RecycleBinFact`: yalnız Windows'ta ve `AYIKLA_RECYCLE_TESTS=1` ortam değişkeniyle çalışır, kullanıcının çöp kutusuna yalnız kendi geçici dosyasını gönderir ve geri yükler): çöpe gönder → dosya yok → geri yükle → hash birebir.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS; gerçek çöp testi bir kez `AYIKLA_RECYCLE_TESTS=1` ile çalıştırılır ve sonucu raporlanır. Commit: `feat(infrastructure): çöp kutusu modu ve geri yükleme`.

---

### Task 5: Doğrulamalı kart içe aktarma

**Files:**
- Create: `src/Ayikla.Infrastructure/Import/CardImportService.cs`, `FileHasher.cs`, `ImportModels.cs`
- Test: `tests/Ayikla.Infrastructure.Tests/Import/CardImportServiceTests.cs`

**Interfaces:**
```csharp
public sealed record ImportProgress(int Copied, int Skipped, int Failed, int Total, long BytesCopied, double MegabytesPerSecond, string? Current);
public sealed record ImportFailure(string Source, string Message);
public sealed record ImportResult(IReadOnlyList<string> DestinationFolders, int Copied, int Skipped, IReadOnlyList<ImportFailure> Failures);
public interface IFileCopier { Task CopyAsync(string source, string destination, CancellationToken ct); }   // test için hata enjekte edilebilir
public sealed class CardImportService(IFileDiscoveryService discovery, IMetadataReader metadata, IFileCopier copier, ITrashService trash, IAppLog log)
{
    Task<ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<ImportProgress> progress, CancellationToken ct);
}
public static class FileHasher { public static async Task<ulong> XxHash64Async(string path, CancellationToken ct); } // FileShare.Read, akış
```
Davranış: kaynak dosyalar keşif servisiyle bulunur (çiftler birlikte); gün klasörü = çiftin çekim tarihi (EXIF; yoksa dosya değiştirilme tarihi, yerel saat) `yyyy-MM-dd`. Kopya önce `ad.ext.ayikla-kopya` geçici adına, sonra kaynak ve kopya XxHash64 karşılaştırılır; eşitse `File.Move` ile asıl ada; değilse bir kez daha; yine değilse geçici kopya `ITrashService` ile çöpe (kalıcı silme yok) ve hata. Hedef gün klasöründe aynı boyutlu dosyalardan biri aynı hash'e sahipse atlanır. Aynı adda farklı içerik → `ad_1.ext`. Kaynak hiçbir zaman yazma modunda açılmaz. İlerleme her dosyada; MB/sn kopyalanan bayt / geçen süre.

- [ ] **Step 1: Failing testler:** iki günlük kaynak (EXIF'siz dosyalar, değiştirilme zamanı ayarlı) → `2026-06-13/` ve `2026-06-14/` klasörleri, içerik hash'leri birebir; RAW + JPEG çifti aynı gün klasörüne; ikinci içe aktarmada hepsi `Skipped`; aynı ad farklı içerik → `_1`; **ilk kopyası bozuk sahte kopyalayıcı** → ikinci denemede başarılı; **her zaman bozuk** → `Failed`, hedefte asıl adda dosya yok, geçici kopya çöpe gönderildi; kaynak dosyalar salt okunur öznitelikliyken içe aktarma çalışır ve kaynak bayt / zaman damgası değişmez; ilerlemede `MegabytesPerSecond > 0` ve son bildirimde `Copied + Skipped + Failed == Total`; iptal → kısmi sonuç, yarım kopya asıl adda kalmaz.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(infrastructure): doğrulamalı kart içe aktarma`.

---

### Task 6: Arayüz — uygula, onay, geri al, işlem modu

**Files:**
- Create: `src/Ayikla.App/ViewModels/ActionsViewModel.cs`, `src/Ayikla.App/Views/ConfirmDialog.axaml(.cs)`
- Modify: `MainWindowViewModel.cs`, `ReviewViewModel.cs` (onaylanan istekleri üretir), `App.axaml.cs`, `Views/MainWindow.axaml` (`Ctrl+Z`, `Ctrl+Enter`, üst çubukta "Geri al"), `Views/ReviewPanel.axaml` (altta "Uygula" düğmesi), `Views/SettingsPanel.axaml` (işlem modu + Lightroom notu)
- Test: `tests/Ayikla.App.Tests/ActionsViewModelTests.cs`

**Interfaces:** `ReviewViewModel.BuildRequests() → IReadOnlyList<ActionRequest>` (Reject kararlı kareler + XMP modunda önerilenler; sebepler verdict'ten); `ActionMode ReviewViewModel.ActionMode` (ayar; varsayılan taşıma). `ActionsViewModel(IFileActionService actions, IAppLog log)`: `ApplyCommand` (istek yoksa pasif) → `ConfirmationText` ile onay iste (`Func<string, Task<bool>> Confirm` görünüm tarafından atanır) → evet ise uygula → sonuç metni (`143 fotoğraf taşındı · 2 hata`) → `Applied` olayı; `UndoCommand` (`LastUndoable` yoksa pasif) → geri al → `Undone` olayı. `MainWindowViewModel`, `Applied` / `Undone` sonrası taşıma / çöp modunda mevcut klasörleri yeniden tarar (analiz önbellekten gelir).

Onay penceresi: modal, başlık "Onayla", gövde `ConfirmationText`, düğmeler "Vazgeç" (varsayılan, Esc) ve "Devam et" (accent). Uygularken ilerleme metni; hatalar durum çubuğunda ve günlükte.

- [ ] **Step 1: Failing testler (VM, sahte servis):** onay `false` → servis çağrılmaz; `true` → istekler doğru (elenenler, sebepler, XMP modunda önerilenler; taşıma modunda önerilenler yok); istek yokken `ApplyCommand` pasif; uygula sonrası `UndoCommand` etkin, geri al sonrası pasif; `Applied` olayı taşıma modunda tetiklenir.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS; derleme 0 / 0. Commit: `feat(app): uygula, onay penceresi, geri al`.

---

### Task 7: Arayüz — SD kart içe aktarma akışı

**Files:**
- Create: `src/Ayikla.App/ViewModels/ImportViewModel.cs`, `src/Ayikla.App/Views/ImportView.axaml(.cs)`
- Modify: `MainWindowViewModel.cs` (`LoadPathsAsync`: çıkarılabilir kaynak → içe aktarma), `MainWindow.axaml(.cs)` (hedef klasör seçici)
- Test: `tests/Ayikla.App.Tests/ImportViewModelTests.cs`

Davranış: bırakılan / seçilen yollardan biri çıkarılabilir sürücüdeyse analiz başlamaz; içe aktarma katmanı açılır: "SD kart algılandı · 412 fotoğraf · 18,4 GB", hedef klasör (seçici; son seçilen hatırlanır — oturum içi), yapı önizlemesi `Hedef/2026-06-13/`, "Kopyala ve içe aktar". Kopyalama sırasında ilerleme çubuğu, `214/412 · 87 MB/sn · 12 atlandı · 0 hata`, iptal. Bitince oluşan gün klasörleri normal akışla taranır ve analiz edilir. Ruling: analiz kopyalama bitince başlar (spec "başlayabilir" diyor; akışlı analiz ileriye bırakıldı).

- [ ] **Step 1: Failing testler (VM, sahte servis):** çıkarılabilir yol → içe aktarma görünümü açık, keşif / analiz çağrılmaz; sabit disk yolu → mevcut akış; hedef seçilmeden "Kopyala" pasif; ilerleme metni biçimi; bitince `LoadPathsAsync(hedef gün klasörleri)` çağrılır; iptal → durum metni.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(app): SD kart içe aktarma akışı`.

---

### Task 8: Kabul

**Files:**
- Create: `tests/Ayikla.App.Tests/NoPermanentDeleteTests.cs`
- Modify: `THIRD-PARTY-NOTICES.md` yalnız gerekiyorsa

- [ ] **Step 1: Failing test önce yazılır, mutasyonla doğrulanır:** `src/` (bin / obj hariç) içinde `File.Delete(`, `Directory.Delete(`, `.Delete()` (FileInfo / DirectoryInfo), `FileSystem.DeleteFile(` geçmez (`SHFileOperationW` FO_DELETE + FOF_ALLOWUNDO tek izinli çöp yolu, yalnız `WindowsTrashService` içinde); geçici bir `File.Delete` satırı eklenince test kırmızı olur, kaldırılır.
- [ ] **Step 2: Elle doğrulama:** demo setinde (kopya klasör) üç modun her biri: uygula → onay penceresi → dosyalar / sidecar'lar beklenen yerde → `Ctrl+Z` → her şey eski yerinde ve hash'ler aynı (PowerShell ile hash karşılaştırması); kart içe aktarma, sabit diskteki bir klasörü `IsRemovable` sahtesiyle değil, gerçek akışla sınamak mümkün değilse (bu makinede SD kart yok) VM testleri + servis testleriyle yetinilir ve raporlanır. Ekran görüntüleri: onay penceresi, uygulama sonrası, içe aktarma katmanı.
- [ ] **Step 3:** Derleme 0 / 0, tüm testler yeşil. Commit: `test: kalıcı silme yok kabul testi`.
