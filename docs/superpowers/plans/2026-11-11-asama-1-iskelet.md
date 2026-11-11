# Aşama 1: İskelet — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Klasör/dosya sürüklenince desteklenen fotoğrafları RAW+JPEG çiftleri tek öğe olacak şekilde listeleyen, koyu temalı Avalonia uygulamasının iskeletini kurmak.

**Architecture:** Gruplama kuralları saf fonksiyon olarak `Ayikla.Core`'da (`PhotoGrouper`), dosya sistemi taraması `Ayikla.Infrastructure`'da (`FileDiscoveryService : IFileDiscoveryService`) yaşar. `Ayikla.App` ince bir MVVM katmanıdır: View sürükle-bırak/klasör seçiciden yolları alır, ViewModel servisi arka planda çağırır ve sonucu tek seferde listeye atar. DI konteyneri yok; `App` bileşimi elle kurar.

**Tech Stack:** .NET 10 (LTS), Avalonia 11.3.23 + Fluent tema + Avalonia.Fonts.Inter, CommunityToolkit.Mvvm 8.4.2, xUnit 2.9.3. (OpenCvSharp4, Sdcb.LibRaw, MetadataExtractor, Microsoft.Data.Sqlite, System.IO.Hashing bu aşamada yalnızca eklenir ve yüklenebildikleri doğrulanır.)

**Spec:** `CLAUDE.md` (Bölüm 2, 3, 4, 7.1, 9.1–9.3, 10 / Aşama 1)

## Global Constraints

- Hedef çatı `net10.0` (kullanıcı kararı, 2026-11-11: .NET 8 desteği 10 Kasım 2026'da bitti). CLAUDE.md Bölüm 3 buna göre güncellenir.
- Avalonia **11.3.x** kullanılır (12 değil, kullanıcı kararı).
- Yapay zekâ / ML / eğitilmiş model paketi yok: ONNX, TensorFlow, ML.NET, dlib, MediaPipe, OpenCV DNN, Haar/LBP cascade dosyaları eklenmez.
- `File.Delete` hiçbir yerde kullanılmaz. Bu aşamada hiçbir kod yolu kaynak klasöre yazmaz (SD kart salt okunur kuralı).
- Desteklenen RAW uzantıları: `.cr2 .cr3 .nef .arw .raf .orf .rw2 .dng .pef`; JPEG: `.jpg .jpeg`. Karşılaştırmalar büyük/küçük harf duyarsız.
- RAW + JPEG çifti: aynı klasör + aynı dosya adı (uzantı hariç) → tek öğe.
- Tüm metin karşılaştırmaları `StringComparison.OrdinalIgnoreCase` / `StringComparer.OrdinalIgnoreCase` ile yapılır; asla kültüre duyarlı `ToLower()/ToUpper()/CurrentCultureIgnoreCase` kullanılmaz (Türkçe I/ı sorunu).
- Renkler: arka plan `#161616`, panel `#1F1F1F`, yüzey `#2A2A2A`, kenarlık `#333333`, metin `#EDEDED`, ikincil metin `#9A9A9A`, vurgu `#4C8DFF`, uyarı `#F5A524`, eleme `#E5484D`, önerilen `#30A46C`. Köşe yarıçapı 8 px. Yazı tipi Inter (gömülü), başlıklar SemiBold.
- Simgeler: Lucide (ISC lisansı), 24×24 görünüm kutusu, çizgi (stroke) tabanlı `Path`, kalınlık 2. Lisans `THIRD-PARTY-NOTICES.md`'de.
- Çözüm dosyası `Ayikla.sln` (SDK 10 varsayılanı `.slnx` olduğu için `--format sln` kullanılır).
- Paket sürümleri `Directory.Packages.props` içinde merkezi yönetilir.

## Review Focus

1. **Türkçe kültür:** Makine `tr-TR` iken `IMG_0001.CR2` ile `img_0001.jpg` eşleşmeli (kültüre duyarlı karşılaştırmada `I`≠`i`). → Task 2 testi.
2. **Canon klasör devri:** `100CANON/IMG_0001.CR2` ile `101CANON/IMG_0001.JPG` farklı klasörde olduğu için **eşleşmemeli**. → Task 2 testi.
3. **SD kart çöpü:** macOS'un bıraktığı `._IMG_0001.JPG` dosyaları, gizli/sistem klasörleri (`System Volume Information`) ve erişilemeyen klasörler çökme yaratmadan atlanmalı. → Task 3 testi.
4. **Önceki elemeler geri gelmemeli:** Bırakılan klasörün içindeki `_Elenenler` alt klasörü taranmamalı (kullanıcı `_Elenenler`'i doğrudan bırakırsa taranır). → Task 3 testi.
5. **Çakışan bırakma:** Bir klasör ve içindeki bir dosya (veya üst+alt klasör) birlikte bırakılırsa her fotoğraf bir kez listelenmeli. → Task 3 testi.

---

### Task 1: Depo, çözüm iskeleti ve paketler

**Files:**
- Create: `.gitignore`, `Directory.Build.props`, `Directory.Packages.props`, `Ayikla.sln`
- Create: `src/Ayikla.App/Ayikla.App.csproj`, `src/Ayikla.Core/Ayikla.Core.csproj`, `src/Ayikla.Imaging/Ayikla.Imaging.csproj`, `src/Ayikla.Infrastructure/Ayikla.Infrastructure.csproj`
- Create: `tests/Ayikla.Core.Tests/Ayikla.Core.Tests.csproj`, `tests/Ayikla.Imaging.Tests/Ayikla.Imaging.Tests.csproj`, `tests/Ayikla.Infrastructure.Tests/Ayikla.Infrastructure.Tests.csproj`
- Create: `tests/Ayikla.Imaging.Tests/NativeLibrarySmokeTests.cs`
- Modify: `CLAUDE.md` (Bölüm 3 tablo satırı: `C# / .NET 8` → `C# / .NET 10 (LTS)`; Bölüm 4 ağacına `Ayikla.Infrastructure.Tests/` eklenir)

**Interfaces:**
- Produces: proje referansları — `Core` ← `Imaging`, `Core` ← `Infrastructure`, `Core`+`Imaging`+`Infrastructure` ← `App`; her test projesi kendi src projesini referans alır.

- [ ] **Step 1:** `git init`, `.gitignore` (standart .NET: `bin/ obj/ .vs/ *.user TestResults/` + `tests/samples/`).
- [ ] **Step 2:** `Directory.Build.props`: `TargetFramework=net10.0`, `Nullable=enable`, `ImplicitUsings=enable`, `LangVersion=latest`, `ManagePackageVersionsCentrally=true` (Packages.props'ta).
- [ ] **Step 3:** `Directory.Packages.props` sürümleri:
  `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`, `Avalonia.Diagnostics` = `11.3.23`; `CommunityToolkit.Mvvm` = `8.4.2`; `OpenCvSharp4` ve `OpenCvSharp4.runtime.win` = `4.13.0.20260627`; `Sdcb.LibRaw` = `0.21.1.7`, `Sdcb.LibRaw.runtime.win64` = `0.21.1`; `MetadataExtractor` = `2.9.3`; `Microsoft.Data.Sqlite` = `10.0.15`; `System.IO.Hashing` = `10.0.15`; `xunit` = `2.9.3`; `xunit.runner.visualstudio` = `3.1.5`; `Microsoft.NET.Test.Sdk` = `18.12.0`.
- [ ] **Step 4:** Projeleri oluştur ve sln'e ekle. Paket dağılımı: App → Avalonia*, CommunityToolkit.Mvvm (Diagnostics yalnızca `Debug`); Imaging → OpenCvSharp4(+runtime.win), Sdcb.LibRaw(+runtime.win64), MetadataExtractor; Infrastructure → Microsoft.Data.Sqlite, System.IO.Hashing; Core → paket yok. App csproj: `OutputType=WinExe`, `BuiltInComInteropSupport=true`, `AvaloniaUseCompiledBindingsByDefault=true`, `ApplicationManifest=app.manifest`.
- [ ] **Step 5: Duman testi yaz** — `NativeLibrarySmokeTests`:
  - `OpenCv_native_library_loads`: `Assert.StartsWith("4.13", Cv2.GetVersionString())`
  - `LibRaw_native_library_loads`: Sdcb.LibRaw'ın yerel `libraw_version` karşılığını çağır (paketteki tam üye adını bul), `Assert.StartsWith("0.21", version)`.
- [ ] **Step 6:** `dotnet build Ayikla.sln` → `0 Hata`. `dotnet test Ayikla.sln` → 2 test geçti. (Türkçe karakterli yolda derleme bu adımda doğrulanmış olur.)
- [ ] **Step 7:** CLAUDE.md güncellemesi, commit: `chore: Aşama 1 çözüm iskeleti ve paketler`.

---

### Task 2: Desteklenen formatlar ve RAW+JPEG gruplama (Core)

**Files:**
- Create: `src/Ayikla.Core/Files/SupportedFormats.cs`, `src/Ayikla.Core/Files/PhotoItem.cs`, `src/Ayikla.Core/Files/PhotoGrouper.cs`, `src/Ayikla.Core/AppConstants.cs`
- Test: `tests/Ayikla.Core.Tests/Files/PhotoGrouperTests.cs`, `tests/Ayikla.Core.Tests/Files/SupportedFormatsTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  namespace Ayikla.Core;
  public static class AppConstants { public const string RejectFolderName = "_Elenenler"; }

  namespace Ayikla.Core.Files;
  public static class SupportedFormats {
      public static IReadOnlySet<string> RawExtensions { get; }   // OrdinalIgnoreCase, noktalı
      public static IReadOnlySet<string> JpegExtensions { get; }
      public static bool IsRaw(string path); public static bool IsJpeg(string path); public static bool IsSupported(string path);
  }
  public enum PhotoKind { Raw, Jpeg, RawPlusJpeg }
  public sealed record PhotoItem(string? RawPath, string? JpegPath) {
      // ikisi de null ise ArgumentException
      public PhotoKind Kind { get; }
      public string PrimaryPath { get; }      // RawPath ?? JpegPath
      public string BaseName { get; }         // PrimaryPath'in uzantısız adı
      public string DirectoryPath { get; }
      public IReadOnlyList<string> Files { get; }   // önce RAW, sonra JPEG
      public string FormatLabel { get; }      // "CR2 + JPG", "NEF", "JPEG" — uzantı, noktasız, ToUpperInvariant
  }
  public static class PhotoGrouper { public static IReadOnlyList<PhotoItem> Group(IEnumerable<string> filePaths); }
  ```

- [ ] **Step 1: Failing testleri yaz** (`PhotoGrouperTests`; yollar `Path.Combine(root, ...)` ile, dosya oluşturmaya gerek yok):
  - `Pairs_raw_and_jpeg_with_same_base_name`: `a/IMG_0001.CR2`, `a/IMG_0001.JPG` → 1 öğe, `Kind == RawPlusJpeg`, `FormatLabel == "CR2 + JPG"`, `Files` = [cr2, jpg].
  - `Pairing_ignores_extension_and_name_case_under_turkish_culture`: `CultureInfo.CurrentCulture = new("tr-TR")` (try/finally ile geri al), `a/IMG_0001.CR2` + `a/img_0001.jpeg` → 1 çift.
  - `Does_not_pair_across_directories`: `100CANON/IMG_0001.CR2` + `101CANON/IMG_0001.JPG` → 2 öğe, biri `Raw` biri `Jpeg`.
  - `Ignores_unsupported_extensions`: `a/clip.MP4`, `a/notes.txt`, `a/IMG_1.nef` → 1 öğe.
  - `Deduplicates_same_path_given_twice`: aynı yol iki kez + farklı büyük/küçük harfle bir kez → 1 öğe.
  - `Extra_files_with_same_base_name_become_separate_items`: `a/X.CR2`, `a/X.DNG`, `a/X.JPG` → 2 öğe; çift `X.CR2 + X.JPG` (ordinal-ignore-case sıraya göre ilk RAW ile ilk JPEG), `X.DNG` tekil.
  - `Orders_by_directory_then_base_name`: girdi karışık sırada; çıktı `DirectoryPath`, sonra `BaseName` (OrdinalIgnoreCase) sırasında.
  - `SupportedFormatsTests`: 9 RAW uzantısının hepsi büyük/küçük harfle `IsRaw == true`; `.jpg/.JPEG` `IsJpeg`; `.heic`, `.tif`, uzantısız → `IsSupported == false`.
- [ ] **Step 2:** `dotnet test tests/Ayikla.Core.Tests` → derleme hatası/FAIL (tipler yok).
- [ ] **Step 3:** Tipleri yukarıdaki imzalarla uygula. `Group`: yolları `Path.GetFullPath` ile normalize et, OrdinalIgnoreCase ile tekilleştir, desteklenmeyenleri at, `(DirectoryPath, BaseName)` anahtarıyla grupla; grup içinde RAW'lar ve JPEG'ler ayrı ayrı ordinal-ignore-case sıralanır, `raw[0]`+`jpeg[0]` çift olur, kalanlar tekil öğe.
- [ ] **Step 4:** `dotnet test tests/Ayikla.Core.Tests` → tümü PASS.
- [ ] **Step 5:** Commit: `feat(core): desteklenen formatlar ve RAW+JPEG gruplama`.

---

### Task 3: Dosya keşif servisi (Infrastructure)

**Files:**
- Create: `src/Ayikla.Core/Files/IFileDiscoveryService.cs`, `src/Ayikla.Core/Files/DiscoveryResult.cs`
- Create: `src/Ayikla.Infrastructure/Files/FileDiscoveryService.cs`
- Test: `tests/Ayikla.Infrastructure.Tests/Files/FileDiscoveryServiceTests.cs` (her test kendi geçici klasörünü `Path.GetTempPath()` altında oluşturur ve `IDisposable` ile temizler — temizlik `Directory.Delete(recursive)` ile yalnızca test geçici klasöründe; ürün kodunda silme yok)

**Interfaces:**
- Consumes: `PhotoGrouper.Group`, `SupportedFormats.IsSupported`, `AppConstants.RejectFolderName` (Task 2)
- Produces:
  ```csharp
  namespace Ayikla.Core.Files;
  public sealed record DiscoveryResult(IReadOnlyList<PhotoItem> Items, int SkippedFileCount, IReadOnlyList<string> MissingPaths) {
      public int PairCount { get; }   // Kind == RawPlusJpeg sayısı
  }
  public interface IFileDiscoveryService {
      Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct);
  }
  namespace Ayikla.Infrastructure.Files;
  public sealed class FileDiscoveryService : IFileDiscoveryService { }
  ```

Kurallar: bırakılan dosya → desteklenirse alınır, değilse `SkippedFileCount++`. Bırakılan klasör → özyinelemeli taranır; **alt** klasörlerden gizli/sistem olanlar, adı `.` ile başlayanlar ve adı `_Elenenler` olanlar (OrdinalIgnoreCase) atlanır; erişilemeyen klasörler sessizce atlanır. Gizli/sistem dosyalar ve adı `._` ile başlayan dosyalar sessizce yok sayılır (sayılmaz). Var olmayan yol → `MissingPaths`. Tarama `Task.Run` içinde, her klasör/dosyada `ct.ThrowIfCancellationRequested()`. Hiçbir yazma işlemi yok.

- [ ] **Step 1: Failing testleri yaz:**
  - `Finds_photos_recursively_and_pairs_them`: `DCIM/100CANON/IMG_0001.CR2`, `IMG_0001.JPG`, `IMG_0002.NEF`, `DCIM/101CANON/IMG_0003.jpg` (0 baytlık dosyalar yeterli); kökü bırak → 3 öğe, `PairCount == 1`.
  - `Counts_unsupported_files_as_skipped`: `clip.MP4`, `notes.txt`, `IMG_1.CR2` → 1 öğe, `SkippedFileCount == 2`.
  - `Skips_apple_double_files`: `._IMG_0001.JPG`, `IMG_0001.JPG` → 1 öğe, `SkippedFileCount == 0`.
  - `Skips_hidden_subdirectories`: alt klasör `.Trashes` ve `System Volume Information` (ikincisine `File.SetAttributes(..., Hidden | System)`), her birinde bir `.CR2` → 0 öğe.
  - `Skips_reject_subfolder_but_scans_it_when_dropped_directly`: `shoot/IMG_1.CR2`, `shoot/_Elenenler/IMG_2.CR2`; `shoot` bırakılınca 1 öğe; `shoot/_Elenenler` doğrudan bırakılınca 1 öğe (`IMG_2`).
  - `Overlapping_drops_list_each_photo_once`: `shoot` + `shoot/IMG_1.CR2` + `shoot/sub` birlikte bırakılır → her dosya bir kez.
  - `Reports_missing_paths`: var olmayan yol + geçerli klasör → `MissingPaths` 1 eleman, öğeler yine bulunur.
  - `Honors_cancellation`: önceden iptal edilmiş token → `OperationCanceledException` (veya alt türü).
  - `Does_not_modify_source_folder`: tarama öncesi ve sonrası `Directory.GetFileSystemEntries(root, "*", AllDirectories)` listesi ve her dosyanın `LastWriteTimeUtc` değeri aynı.
- [ ] **Step 2:** `dotnet test tests/Ayikla.Infrastructure.Tests` → FAIL.
- [ ] **Step 3:** `FileDiscoveryService`'i uygula (klasör budaması isme göre yapıldığı için `EnumerationOptions` + elle özyineleme veya `FileSystemEnumerable` — uygulayıcının seçimi; `UnauthorizedAccessException`/`IOException` alt klasör bazında yakalanır).
- [ ] **Step 4:** `dotnet test tests/Ayikla.Infrastructure.Tests` → tümü PASS.
- [ ] **Step 5:** Commit: `feat(infrastructure): dosya keşif servisi`.

---

### Task 4: Uygulama kabuğu, koyu tema ve boş durum ekranı

**Files:**
- Create: `src/Ayikla.App/Program.cs`, `App.axaml`, `App.axaml.cs`, `app.manifest`
- Create: `src/Ayikla.App/Theme/Colors.axaml` (renk + `SolidColorBrush` kaynakları: `BackgroundBrush`, `PanelBrush`, `SurfaceBrush`, `BorderBrush`, `TextBrush`, `SecondaryTextBrush`, `AccentBrush`, `WarningBrush`, `RejectBrush`, `RecommendedBrush`; `CornerRadius` kaynağı `ControlCornerRadius = 8`)
- Create: `src/Ayikla.App/Theme/Icons.axaml` (`StreamGeometry`: `IconFolderOpen`, `IconImport` (Lucide "download"), `IconSettings`)
- Create: `src/Ayikla.App/Theme/Styles.axaml` (Button, ListBox öğesi, başlık metni stilleri)
- Create: `src/Ayikla.App/Views/MainWindow.axaml`, `MainWindow.axaml.cs`
- Create: `THIRD-PARTY-NOTICES.md` (Lucide ISC, Inter OFL)

**Interfaces:**
- Produces: `MainWindow` düzeni — `Grid` satırları: üst çubuk (48 px, `PanelBrush`), içerik (`BackgroundBrush`), durum çubuğu (28 px, `PanelBrush`). Kaynak anahtarları yukarıdaki adlarla.

- [ ] **Step 1:** `Program.cs`: `AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace()`. `App.axaml`: `RequestedThemeVariant="Dark"`, `FluentTheme` + `ColorPaletteResources` (Dark) `Accent="#4C8DFF"`, `RegionColor="#1F1F1F"`; varsayılan `FontFamily` Inter (`fonts:Inter` / `avares://Avalonia.Fonts.Inter/Assets#Inter`).
- [ ] **Step 2:** `MainWindow`: başlık `Ayıkla`, varsayılan 1280×800, min 960×600, `Background="{StaticResource BackgroundBrush}"`. Üst çubuk: solda "Ayıkla" (SemiBold 15), ortada boş (ileride analiz durumu), sağda `İçe aktar` butonu (`IconImport` + metin, `ToolTip="Klasör seç (Ctrl+O)"`) ve `Ayarlar` simge butonu (`IsEnabled=False`, ToolTip "Ayarlar (yakında)"). Durum çubuğu: sol hizalı ikincil metin, 12 px.
- [ ] **Step 3: Boş durum alanı** (içerik ortasında, 560×320, kesik çizgi için `Border` değil `Rectangle` + `StrokeDashArray="6,4"`, `RadiusX/Y=8`, `Stroke=BorderBrush` 2 px, dolgu `PanelBrush`). İçerik: `IconFolderOpen` (48 px, `SecondaryTextBrush`), başlık **"SD kart klasörünü veya fotoğrafları buraya sürükle"** (SemiBold 18, `TextBrush`), alt metin **"RAW (CR2, CR3, NEF, ARW, RAF, ORF, RW2, DNG, PEF) ve JPEG desteklenir"** (13, `SecondaryTextBrush`), buton **"Klasör seç…"**. Sürükleme vurgusu için sınıf: `Classes.dragover` → `Stroke=AccentBrush`, dolgu `SurfaceBrush`, simge `AccentBrush`; geçiş 150 ms (`Transitions` ile `Brush` geçişi).
- [ ] **Step 4:** `dotnet build` → 0 hata. Uygulamayı çalıştır, pencerenin ekran görüntüsünü al (scratchpad'deki PowerShell yakalama betiği: süreç `MainWindowHandle` → `GetWindowRect` → `CopyFromScreen`), görüntüyü oku ve renk/yerleşimi şartnameyle karşılaştır.
- [ ] **Step 5:** Commit: `feat(app): uygulama kabuğu, koyu tema ve boş durum ekranı`.

---

### Task 5: Sürükle-bırak, klasör seçici ve dosya listesi

**Files:**
- Create: `src/Ayikla.App/ViewModels/MainWindowViewModel.cs`
- Modify: `src/Ayikla.App/App.axaml.cs` (bileşim + komut satırı argümanları), `Views/MainWindow.axaml(.cs)`

**Interfaces:**
- Consumes: `IFileDiscoveryService`, `DiscoveryResult`, `PhotoItem` (Task 2–3); `FileDiscoveryService` (Task 3)
- Produces:
  ```csharp
  namespace Ayikla.App.ViewModels;
  public partial class MainWindowViewModel : ObservableObject {
      public MainWindowViewModel(IFileDiscoveryService discovery);
      [ObservableProperty] IReadOnlyList<PhotoItem> items = [];   // her taramada tek atama (5.000 öğede 5.000 bildirim olmasın)
      public bool HasItems { get; }                                // Items değişince bildirilir
      [ObservableProperty] bool isScanning;
      [ObservableProperty] bool isDragOver;
      [ObservableProperty] string statusText = "Hazır";
      public Task LoadPathsAsync(IReadOnlyList<string> paths);    // önceki taramayı iptal eder
  }
  ```

- [ ] **Step 1: ViewModel.** `LoadPathsAsync`: önceki `CancellationTokenSource`'u iptal et, `IsScanning=true`, `StatusText="Klasörler taranıyor…"`, servisi çağır; iptal edilirse sessizce dön; sonuçta `Items` **değiştirilir** (yeni bırakma listeyi yeniler, ekleme yapmaz). Durum metni (sayılar `tr-TR` `N0` biçiminde, sıfır olan parça yazılmaz, ayırıcı ` · `):
  - öğe varsa: `"{n} fotoğraf" + " · {p} RAW+JPEG çifti" + " · {s} desteklenmeyen dosya atlandı" + " · {m} yol bulunamadı"`
  - öğe yoksa: `"Desteklenen fotoğraf bulunamadı"` + aynı ekler; liste boş durumda kalır.
  - beklenmeyen hata: `StatusText = "Tarama başarısız: {mesaj}"`, uygulama çökmez.
- [ ] **Step 2: Sürükle-bırak** (`MainWindow.axaml.cs`): pencere kökünde `DragDrop.AllowDrop=True`; `DragEnter/DragOver`: veri dosya içeriyorsa `DragEffects.Copy` + `IsDragOver=true`, değilse `DragEffects.None`; `DragLeave` ve `Drop` → `IsDragOver=false`; `Drop`: `e.Data.GetFiles()` → `TryGetLocalPath()` null olmayanlar → `LoadPathsAsync`. (11.3'te bu API derleyicide "obsolete" uyarısı verirse önerilen yenisini kullan.) Liste görünürken sürükleme: içerik alanının üstünde `AccentBrush` 2 px çerçeveli yarı saydam katman + "Yeni klasörü bırakın — mevcut liste yenilenecek".
- [ ] **Step 3: İçe aktar.** `İçe aktar` ve `Klasör seç…` butonları ile `Ctrl+O` (`KeyBinding`) → `StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = true, Title = "Fotoğraf klasörü seç" })` → yerel yollar → `LoadPathsAsync`.
- [ ] **Step 4: Liste.** `HasItems` true iken boş durum yerine `ListBox` (varsayılan sanallaştırılmış `VirtualizingStackPanel`), satır 40 px: `BaseName` (`TextBrush`), `FormatLabel` rozeti (`SurfaceBrush` zemin, 11 px, köşe 4, RAW+JPEG için metin `AccentBrush`), sağda `DirectoryPath` (`SecondaryTextBrush`, `TextTrimming=CharacterEllipsis`). Tarama sırasında üst çubukta belirsiz `ProgressBar` (120 px).
- [ ] **Step 5: Bileşim ve komut satırı.** `App.OnFrameworkInitializationCompleted`: `new MainWindowViewModel(new FileDiscoveryService())`; `desktop.Args` boş değilse pencere açıldıktan sonra `LoadPathsAsync(args)` (geliştirme ve "Birlikte aç" için).
- [ ] **Step 6: Doğrulama.** Scratchpad'de örnek klasör oluştur (0 baytlık dosyalar): `DCIM/100CANON/{IMG_0001.CR2, IMG_0001.JPG, IMG_0002.CR2, IMG_0003.JPG, img_0004.nef, IMG_0004.jpg, ._IMG_0001.JPG, clip.MP4}`, `DCIM/100CANON/_Elenenler/IMG_0099.CR2`, `DCIM/101CANON/IMG_0001.CR2`. Uygulamayı `DCIM` argümanıyla çalıştır, ekran görüntüsü al. Beklenen: 5 satır (`IMG_0001 CR2 + JPG`, `IMG_0002 CR2`, `IMG_0003 JPG`, `img_0004 NEF + JPG`, `101CANON/IMG_0001 CR2`), durum çubuğu **"5 fotoğraf · 2 RAW+JPEG çifti · 1 desteklenmeyen dosya atlandı"**.
- [ ] **Step 7:** Commit: `feat(app): sürükle-bırak, klasör seçici ve dosya listesi`.

---

### Task 6: Aşama sonu doğrulaması

- [ ] **Step 1:** `dotnet build Ayikla.sln -c Release` → 0 hata, uyarılar listelenir.
- [ ] **Step 2:** `dotnet test Ayikla.sln` → tümü PASS, sayı raporlanır.
- [ ] **Step 3:** Yasak arama: `File.Delete`, `Directory.Delete` (yalnızca test temizliğinde izinli), `CascadeClassifier`, `Dnn`, `onnx`, `TensorFlow`, `Microsoft.ML` → `src/` altında 0 eşleşme.
- [ ] **Step 4:** Kullanıcıya rapor: kabul kriteri (klasör bırakılınca desteklenen dosyalar listelenir, RAW+JPEG tek öğe), test sonuçları, ekran görüntüleri, verilen kararlar. Gerçek sürükle-bırakın kullanıcı tarafından elle denenmesi istenir (otomatikleştirilemiyor).
