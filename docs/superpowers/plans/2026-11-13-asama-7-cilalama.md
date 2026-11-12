# Aşama 7: Cilalama ve Paketleme — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Büyük önizleme (loupe: %100 yakınlaştırma en keskin hücreye / yüze, odak haritası, histogram ve EXIF özeti), şartnamedeki tüm klavye kısayolları ve fare kullanmadan tam iş akışı, kısa geçiş animasyonları, ayarların kalıcı saklanması (ten maskesi eşikleri dahil), self-contained Windows yayını ve Velopack kurulum paketi.

**Architecture:** Klavye yönlendirmesi görünüm modelinde (`MainWindowViewModel.HandleKey(Key, KeyModifiers)`), pencere yalnızca iletir; böylece klavye iş akışı testle doğrulanır (gerçek tuş gönderimi kullanıcının o anki penceresine gidebileceği için kullanılmaz). Loupe `LoupeViewModel` + saf hesaplar (`LoupeMath`: odak noktası, ısı haritası renkleri, histogram eğrisi) ayrı ve testli. Ayarlar `SettingsStore` (JSON, `%LocalAppData%/Ayikla/settings.json`); yüz bulma eşikleri analiz önbelleğinin sürüm anahtarına parmak iziyle girer (değişince yeniden analiz). Paketleme `tools/publish.ps1`: `dotnet publish` (win-x64, self-contained) + yerel araç `vpk pack`.

**Tech Stack:** mevcut yığın + `Velopack` 1.2.161 (NuGet, uygulama içi kurulum kancası) ve yerel araç `vpk` 1.2.161 (`.config/dotnet-tools.json`).

**Spec:** `CLAUDE.md` (Bölüm 3 (paketleme), 5.4 (ten maskesi ayarlardan), 9.1 (animasyon 150–200 ms), 9.3 (loupe, odak haritası, histogram, EXIF, ayarlar), 9.4 (kısayollar, fare olmadan iş akışı), 10 / Aşama 7)

## Global Constraints

- Önceki kısıtlar geçerli (ML yok, `File.Delete` yok, karta yazılmaz, kullanıcı onayı olmadan dosyaya dokunulmaz).
- Kısayollar (Bölüm 9.4): `← → ↑ ↓` gezinme, `P` tut, `X` ele, `U` işareti kaldır, `Space` %100 yakınlaştır / geri dön, `F` odak haritası, `C` karşılaştırma, `Enter` büyük önizlemeyi aç / kapat, `Ctrl+Z` geri al, `Ctrl+Enter` onaylananları uygula. Metin kutusunda yazarken kısayollar çalışmaz.
- Loupe: `Space` ile %100, otomatik olarak **yüze** (varsa) yoksa **en keskin ızgara hücresine** odaklanır; `F` 6×6 hücre skorlarından ısı haritası; sağ altta histogram (256 kutu) ve EXIF özeti (ISO, enstantane, diyafram, odak uzaklığı).
- Animasyon: geçişler **150–200 ms**, sade (opaklık / hafif ölçek); abartılı animasyon yok.
- Ayarlar kalıcı: hassasiyetler, kategori anahtarları, segment boşluğu, işlem modu, küçük resim boyutu, son içe aktarma hedefi, ten maskesi eşikleri (Cr / Cb / Y aralıkları — değişince analiz yeniden yapılır, kullanıcıya söylenir).
- Paket: `dotnet publish -r win-x64 --self-contained`, Velopack kurulum paketi; ExifTool, LibRaw, OpenCV, Magick yerel kitaplıkları dahil; tam üçüncü taraf lisans bildirimi pakette. İmzalama yok (sertifika yok; raporlanır).

## Review Focus

1. **Metin girerken kısayol:** segment boşluğu / ten eşiği kutusuna yazarken `X`, `P`, `C`, `Space` kare kararını değiştirmemeli. → Task 2 testi.
2. **Boş liste / filtre sonucu boş / seçim yokken kısayol:** gezinme ve P/X/U istisna fırlatmaz, bir şey yapmaz. → Task 2 testi.
3. **Önizlemesi alınamayan kare loupe'ta:** hata metni gösterilir, gezinme sürer; hızlı ok basışlarında eski yükleme yeni kareyi ezmez. → Task 3 testi.
4. **Bozuk / eski sürüm ayar dosyası:** uygulama varsayılanlarla açılır, dosya ezilmeden önce okunamadığı günlüğe yazılır. → Task 1 testi.
5. **Ten eşiği değişince önbellek:** eski yüz sonuçları kullanılmaz (yeniden analiz), değişmeyince tam önbellek isabeti. → Task 1 testi.

---

### Task 1: Kalıcı ayarlar ve ten maskesi eşikleri

**Files:**
- Create: `src/Ayikla.Infrastructure/Settings/AppSettings.cs`, `SettingsStore.cs`
- Modify: `AppDataPaths.cs` (+ `SettingsFile`), `ReviewViewModel.cs`, `MainWindowViewModel.cs`, `ImportViewModel.cs`, `App.axaml.cs`, `SettingsPanel.axaml` ("Gelişmiş: ten maskesi" bölümü), `SqlitePhotoCache.cs` / `AnalysisPipeline` (analiz sürüm anahtarı), `FrameAnalyzer` (seçenekler)
- Test: `tests/Ayikla.Infrastructure.Tests/Settings/SettingsStoreTests.cs`, `tests/Ayikla.App.Tests/SettingsPersistenceTests.cs`, `tests/Ayikla.Infrastructure.Tests/Caching/AnalysisCacheTests.cs`

**Interfaces:** `public sealed record AppSettings(int Version, CullSettings Cull, ActionMode Mode, double TileSize, string? ImportTarget, FaceDetectionOptions Face)` + `static AppSettings Default`; `SettingsStore(string path, IAppLog log)` — `AppSettings Load()` (yok / bozuk / bilinmeyen sürüm → varsayılan + günlük), `void Save(AppSettings)` (atomik). Analiz önbelleği: satırın `version` değeri `AnalysisVersion.Current * 100000 + FaceFingerprint(options)` (5 basamaklı, kararlı FNV-1a) — ruling; okuma aynı formülle eşleşir.

- [ ] **Step 1: Failing testler:** gidiş-dönüş tüm alanlar; dosya yok → varsayılan; bozuk JSON → varsayılan, günlükte uyarı, dosya ezilmez (yalnız sonraki `Save` yazar); VM: ayar değişince 300 ms içinde (debounce) kaydedilir, yeniden açılınca kaydırıcılar / mod / küçük resim boyutu geri gelir; önbellek: varsayılan seçeneklerle yazılan analiz aynı seçeneklerle okunur, `CrMin` değişince okunmaz (yeniden analiz).
- [ ] **Step 2:** FAIL. **Step 3:** Uygula; ayarlarda "Gelişmiş: ten maskesi" (Cr, Cb, Y alt / üst) + "Değişiklik fotoğrafların yeniden analizini gerektirir" notu ve "Varsayılana dön". **Step 4:** PASS. Commit: `feat: kalıcı ayarlar ve ten maskesi eşikleri`.

---

### Task 2: Klavye ile tam iş akışı

**Files:**
- Modify: `MainWindowViewModel.cs` (+ `bool HandleKey(Key key, KeyModifiers modifiers, bool textInputFocused)`), `ReviewViewModel.cs` (+ `MoveSelection(int dx, int dy, int columns)`, `SetSelectedDecision(ReviewDecision)`), `Views/MainWindow.axaml(.cs)` (tünel `KeyDown` → VM; mevcut `KeyBinding`'ler VM'e taşınır), `Views/PhotoGrid.axaml.cs` (sütun sayısını VM'e verir, seçimi görünür alana kaydırır)
- Test: `tests/Ayikla.App.Tests/KeyboardTests.cs`

Eşleme: ok tuşları seçimi taşır (yukarı / aşağı sütun sayısı kadar; seçim yoksa ilk karo); `P` / `X` / `U` seçili karoya Tut / Ele / Kaldır (tersine çevirmez, ayarlar); `C` karşılaştırma; `Enter` loupe aç / kapa; `Space` / `F` loupe açıkken; `Esc` sırasıyla loupe → karşılaştırma → içe aktarma katmanı → analiz durdur; `Ctrl+Z`, `Ctrl+Enter`, `Ctrl+O` mevcut komutlar; ek (ruling): `1`–`7` sol paneldeki filtreler, `Ctrl+,` ayarlar, `A` "Tümünü onayla" yerine **`Ctrl+Shift+A`** (yanlışlıkla basılmasın). Metin kutusu odaktayken kısayol yok (yalnız `Esc`).

- [ ] **Step 1: Failing testler:** sağ ok seçimi bir sonraki karoya, 4 sütunda aşağı ok 4 ileri, sınırda durur; seçim yokken ok ilk karoyu seçer; boş listede hiçbir şey olmaz; `X` seçiliyi Ele, ikinci `X` yine Ele (tersine çevirmez), `U` kaldırır; filtre `2` → Bulanık; metin odaklıyken `X` karar değiştirmez; `Esc` önceliği; `Ctrl+Enter` uygula komutunu, `Ctrl+Z` geri alı çalıştırır; **fare olmadan uçtan uca**: aç (`LoadPathsAsync`) → `→` → `X` → `→` → `P` → `Ctrl+Enter` (onay sahte "Devam et") → istek listesi doğru.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat(app): klavye ile tam iş akışı`.

---

### Task 3: Büyük önizleme (loupe) — model ve hesaplar

**Files:**
- Create: `src/Ayikla.App/ViewModels/LoupeViewModel.cs`, `src/Ayikla.Core/Analysis/LoupeMath.cs`, `src/Ayikla.Infrastructure/Previews/PreviewLoader.cs`
- Test: `tests/Ayikla.Core.Tests/Analysis/LoupeMathTests.cs`, `tests/Ayikla.App.Tests/LoupeViewModelTests.cs`

**Interfaces:**
- `LoupeMath.FocusPoint(FrameAnalysis frame) → (double X, double Y)` (0–1 normalize): en büyük yüzün merkezi, yoksa en yüksek skorlu hücrenin merkezi. `LoupeMath.HeatColor(double score, double max) → (byte A, byte R, byte G, byte B)` (soğuk mavi → sıcak sarı / kırmızı, %45 opak); `LoupeMath.HistogramPoints(IReadOnlyList<int> histogram, double width, double height) → IReadOnlyList<(double X, double Y)>` (log ölçek, en yüksek kutu tepeye).
- `IPreviewLoader { Task<byte[]> LoadAsync(PhotoItem item, CancellationToken ct); }` — çıkarıcıdan önizleme alır, yön düzeltilmiş JPEG (uzun kenar en çok 6000) döner; kaynak salt okunur.
- `LoupeViewModel(IPreviewLoader loader)`: `Open(tile)`, `Close()`, `Next()`/`Previous()` (ReviewViewModel.VisibleTiles içinde), `IsZoomed` (Space), `ShowFocusMap` (F), `FocusX/FocusY`, `Image` (Bitmap), `Error`, `ExifText`, `HistogramPoints`, `Cells` (36 ısı karesi). Eski yükleme iptal edilir, sonucu yeni kareyi ezmez.

- [ ] **Step 1: Failing testler:** yüzlü karede odak = yüz merkezi; yüzsüz = en keskin hücre merkezi (`(c + 0,5)/6, (r + 0,5)/6`); ısı rengi en yüksekte sıcak, sıfırda soğuk; histogram noktası sayısı 256, değerleri yükseklik içinde; VM: yükleme hatası → `Error = "Önizleme alınamadı"`, gezinme sürer; yavaş yükleme sürerken `Next()` → eski sonuç atanmaz (sürüm sayacı); `ExifText` = `PhotoMetadataFormatter` çıktısı + çekim zamanı.
- [ ] **Step 2:** FAIL. **Step 3:** Uygula. **Step 4:** PASS. Commit: `feat: büyük önizleme modeli`.

---

### Task 4: Büyük önizleme — görünüm

**Files:**
- Create: `src/Ayikla.App/Views/LoupeView.axaml(.cs)`
- Modify: `MainWindow.axaml` (ızgara + panel üstünde tam alan katman), `PhotoGrid.axaml.cs` (çift tık → loupe), `Theme/Styles.axaml`

Düzen: koyu `#161616` zemin; görüntü sığdır (Uniform) ya da %100 (`ScrollViewer` içinde gerçek boyut, kaydırma odak noktasına ortalanır); ısı haritası 6×6 yarı saydam karelerle görüntünün üstünde; sağ altta yarı saydam panelde histogram (Polyline / Path) ve EXIF satırı; üstte ad, karar çipi, `P / X / U · Space %100 · F odak haritası · Esc kapat` ipucu. Çift tık ızgarada loupe açar.

- [ ] **Step 1:** Uygula. **Step 2: Doğrula:** derleme 0 / 0; ekran görüntüleri (PrintWindow): loupe sığdırılmış, %100 yüze odaklı (sentetik yüzlü seri), odak haritası açık. Commit: `feat(app): büyük önizleme görünümü`.

---

### Task 5: Animasyonlar

**Files:** `Theme/Styles.axaml`, `LoupeView.axaml`, `CompareView.axaml`, `ImportView.axaml`, `PhotoGrid.axaml`

Kararlar: katmanlar (loupe, karşılaştırma, içe aktarma, sürükleme) `IsVisible` yerine `Opacity` 0 ↔ 1 + `IsHitTestVisible`, `DoubleTransition` **180 ms** (CubicEaseOut); loupe açılışında görüntü `ScaleTransform` 0,98 → 1 (180 ms); seçim çerçevesi ve rozet görünürlüğü 150 ms opaklık; karo üzerine gelme mevcut 150 ms. Başka animasyon yok.

- [ ] **Step 1:** Uygula. **Step 2:** Derleme 0 / 0, tüm testler yeşil, ekran görüntüsü (geçiş sonrası durum). Commit: `feat(app): kısa geçiş animasyonları`.

---

### Task 6: Yayın ve kurulum paketi

**Files:**
- Create: `tools/publish.ps1`, `.config/dotnet-tools.json` (vpk 1.2.161), `src/Ayikla.App/Assets/ayikla.ico`, `docs/LICENSES/` (bağımlılık lisans metinleri)
- Modify: `Directory.Packages.props` (+ `Velopack` 1.2.161), `src/Ayikla.App/Ayikla.App.csproj` (sürüm 0.7.0, simge, `Velopack` başvurusu), `Program.cs` (`VelopackApp.Build().Run()` ilk satır), `THIRD-PARTY-NOTICES.md` (tam liste: Avalonia, CommunityToolkit.Mvvm, OpenCvSharp4 + OpenCV, Sdcb.LibRaw + LibRaw, MetadataExtractor, Microsoft.Data.Sqlite + SQLite, System.IO.Hashing, Magick.NET + ImageMagick ve içerdiği kitaplıklar (pakette gelen bildirim dosyası), ExifTool, Inter, Lucide, Velopack), `.gitignore` (`artifacts/`)

`publish.ps1`: `dotnet publish src/Ayikla.App -c Release -r win-x64 --self-contained -o artifacts/publish` → ExifTool varlığı ve yerel kitaplıklar (OpenCvSharpExtern, libraw, Magick.Native) denetlenir → `dotnet tool run vpk pack --packId Ayikla --packVersion 0.7.0 --packDir artifacts/publish --mainExe Ayikla.exe --packTitle Ayıkla --icon … -o artifacts/release`. Kurulum paketi **çalıştırılmaz** (kullanıcının bilgisayarına uygulama kurar; ruling) — yayınlanan klasördeki `Ayikla.exe` temiz bir kopyada demo klasörüyle açılıp ekran görüntüsü alınır.

- [ ] **Step 1:** `tools/publish.ps1` çalışır: `artifacts/release` içinde `Ayikla-win-Setup.exe` ve `.nupkg` oluşur; boyutlar raporlanır. **Step 2:** `artifacts/publish/Ayikla.exe` (sistemde .NET gerektirmeden) demo setini açar, RAW + HEIC + PNG küçük resimleri ve analiz çalışır (ekran görüntüsü). **Step 3:** Tüm testler yeşil, derleme 0 / 0. Commit: `build: self-contained yayın ve Velopack kurulum paketi`.

---

### Task 7: Kabul

- [ ] **Step 1:** Fare kullanmadan iş akışı testi (Task 2) ve tüm testler yeşil; `src/` yasak API / kalıcı silme / model taraması temiz; derleme 0 / 0.
- [ ] **Step 2:** Ekran görüntüleri: ızgara (klavye seçimi), loupe sığdırılmış / %100 yüz / odak haritası + histogram, ayarlar (gelişmiş bölüm), uygulama yeniden açılınca ayarların geri geldiği durum. Commit yok (yalnız doğrulama) ya da gerekirse düzeltmeler.
