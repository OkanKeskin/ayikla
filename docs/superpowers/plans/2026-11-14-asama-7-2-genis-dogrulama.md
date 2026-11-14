# Aşama 7.2: Geniş Doğrulama — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Kullanıcının yeni fotoğraf veremediği durumda, uygulamayı garip dosyalar, kontrollü bozulmalar, açık lisanslı farklı fotoğraflar, uzun çalışma ve gerçek kurulum altında sınayıp bulunan kusurları TDD ile düzeltmek.

**Architecture:** Yeni ürün özelliği yok; çıktının çoğu test ve ölçüm aracı. Uçtan uca testler gerçek bileşenlerle (`CompositePreviewExtractor` + `FrameAnalyzer` + `AnalysisPipeline` + `FileActionService`) `Ayikla.App.Tests` içinde çalışır (tüm katmanlara referansı olan tek test projesi). Ölçüm araçları `LabeledShoot` desenini izler: fotoğraf yoksa atlanır, rapor `tests/samples/` altına yazılır. Kusur bulunursa düzeltme, onu yakalayan testle (RED→GREEN) Task 4'te yapılır.

**Tech Stack:** .NET 10, xUnit, OpenCvSharp4, Magick.NET (test görseli üretimi), Wikimedia Commons API (açık fotoğraf indirme), Velopack.

**Spec:** `CLAUDE.md` (Bölüm 2, 5, 6, 7, 8, 11). Önceki aşama: `docs/superpowers/plans/2026-11-13-asama-7-1-gercek-foto-dogruluk.md`.

## Global Constraints

- Yapay zekâ / makine öğrenmesi yok; eğitilmiş model, cascade dosyası yok (Bölüm 2.1). Eşik ayarı kural tabanlı kalır.
- Kaynak dosyalara asla yazılmaz; analiz sonrası her kaynak dosya bayt bayt, boyut, değiştirilme zamanı ve öznitelikleriyle aynı kalır (Bölüm 2.2).
- `src/` içinde `File.Delete` yok; testler ve araçlar da kullanıcının dosyalarını silmez (Bölüm 2.3). Geçici test klasörleri `Path.GetTempPath()` altında, mevcut `CacheTestBase` / `ActionTestBase` deseniyle.
- Eşikler göreceli kalır (Bölüm 6); bir düzeltme kullanıcının etiketli setindeki (`LabeledShootTests`) hiçbir hedefi geriletemez.
- Kullanıcı fotoğrafları ve indirilen açık fotoğraflar git'e girmez (`tests/samples/`, `/FOTO AYIKLAMA PROJE/` zaten `.gitignore`'da).
- Dışarıya giden isteklerde kullanıcı bilgisi yok: Commons isteklerinde genel `User-Agent: AyiklaTestFetcher/1.0 (test fixture download)`.
- Kurulum testi kullanıcının `%LocalAppData%\Ayikla` veri klasörüne dokunmaz; öncesinde salt kopyayla yedeklenir, sonrasında SHA256 ile karşılaştırılır.
- Commit mesajları Türkçe, açık yol listesiyle `git add`.

## Review Focus

1. Yerel kitaplığı (LibRaw / Magick / OpenCV) çökerten bir dosya, yakalanabilir istisna yerine süreci öldürebilir → her RAW uzantısında rastgele bayt ve yarım kesilmiş gerçek RAW gerçek çıkarıcıdan geçer, süreç ayakta kalır, dosya "önizleme alınamadı" olur (Task 1 `Corrupt_raw_files_fail_softly`).
2. Analiz kaynak dosyayı değiştirmemeli: salt okunur öznitelikli dosya dahil, çalıştırmadan sonra hash + boyut + mtime + öznitelik aynı (Task 1 `Sources_are_untouched_after_analysis`).
3. Dev boyutlu görüntü (16000×12000 PNG) belleği patlatmamalı, makul sürede analiz edilmeli ya da kibarca reddedilmeli (Task 1 `Huge_png_is_analyzed_within_memory`).
4. Sabit renkli kareler (tam siyah, tam beyaz, düz gri) NaN / sonsuz metrik üretmemeli; önbelleğe yazılıp geri okunabilmeli, açıklama metninde "NaN" / "∞" geçmemeli (Task 1 `Constant_frames_give_finite_metrics`).
5. EXIF zamanı olmayan karışık klasör tek segment olur; iyi yayınlanmış fotoğrafların Orta'da toptan elenmemesi gerekir (Task 3 `Published_photos_are_rarely_flagged_at_medium`).

---

### Task 1: Garip dosyalar ve yollar, uçtan uca

**Files:**
- Create: `tests/Ayikla.App.Tests/Robustness/OddFiles.cs` (geçici klasöre garip dosya üreten yardımcı)
- Create: `tests/Ayikla.App.Tests/Robustness/EndToEnd.cs` (gerçek bileşenlerle keşif + analiz + önbellek yardımcısı)
- Create: `tests/Ayikla.App.Tests/Robustness/OddFilesTests.cs`
- Create: `tests/Ayikla.App.Tests/Robustness/OddPathActionTests.cs`

**Interfaces:**
- Produces: `EndToEnd.AnalyzeFolderAsync(string folder, string cacheRoot) : Task<IReadOnlyList<PhotoAnalysisResult>>` — `FileDiscoveryService` + App'teki gibi kurulmuş `CompositePreviewExtractor` (ExifTool yedeği varsa) + `FrameAnalyzer.CreateDefault()` + `SqlitePhotoCache` + `FileThumbnailStore`, son toplu sonuçtaki tüm sonuçları döner. `EndToEnd.Fingerprint(string folder) : IReadOnlyDictionary<string,(string Sha256,long Length,DateTime MtimeUtc,FileAttributes Attr)>`.
- Produces: `OddFiles` statik üreticileri (her biri `string folder` alır, yazdığı yolu döner): `ZeroByte`, `TruncatedJpeg`, `RandomBytes(ext)`, `JpegRenamedAs(ext)`, `GrayscaleJpeg`, `CmykJpeg`, `ProgressiveJpeg`, `Png16Bit`, `PngWithAlpha`, `PalettePng`, `OnePixelJpeg`, `PanoramaJpeg(12000×400)`, `HugePng(16000×12000)`, `ConstantJpeg(byte gray)`, `JpegWithOrientation(int 1..8)`, `JpegWithBrokenExif`, `TruncatedRaw(sampleFile)`. Kaynak görüntü `TestImages` / Magick ile üretilir.

- [ ] **Step 1: Testleri yaz**

`OddFilesTests`:
- `Every_odd_file_ends_with_a_result_or_an_error` — klasöre yukarıdaki tüm üreticilerden birer dosya (HugePng hariç); `AnalyzeFolderAsync` istisnasız biter; desteklenen her dosya için tam bir sonuç vardır; `Analysis != null` ya da `Error` dolu. Bozuk olanlar (ZeroByte, TruncatedJpeg ilk yarısı, RandomBytes) `Error` taşır; GrayscaleJpeg, CmykJpeg, ProgressiveJpeg, Png16Bit, PngWithAlpha, PalettePng, OnePixelJpeg, PanoramaJpeg analiz edilir (`Analysis != null`).
- `Corrupt_raw_files_fail_softly` — `.CR2 .CR3 .NEF .ARW .RAF .ORF .RW2 .DNG .PEF` her biri için `RandomBytes` + mevcut örneklerden `TruncatedRaw` (örnek yoksa yalnız rastgele bayt); hepsi `Error` ile biter, test süreci ayakta.
- `Jpeg_renamed_as_raw_is_still_analyzed_or_reported` — `.NEF` uzantılı JPEG: istisna yok, sonuç ya analiz ya hata.
- `Orientation_is_applied_for_all_eight_values` — 1600×1200 kaynak, yön 1–4 → analiz 1024×768, yön 5–8 → 768×1024.
- `Broken_exif_does_not_block_analysis` — analiz edilir, meta veri boş.
- `Constant_frames_give_finite_metrics` — gray 0, 128, 255: tüm metrikler (`Sharpness`, `MeanLuma`, oranlar, hücre skorları, `FaceSharpness`) `double.IsFinite`; önbellekten ikinci çalıştırmada aynı değerler; bu karelerle 30 karelik sette `ThresholdEngine` açıklamalarında `"NaN"`, `"∞"`, `"Infinity"` yok.
- `Huge_png_is_analyzed_within_memory` — 16000×12000 PNG; süreç özel bellek artışı < 1,5 GB (`Process.PrivateMemorySize64` önce / sonra, GC sonrası tepe örnekleme 100 ms), süre < 30 sn, sonuç analiz ya da hata.
- `Sources_are_untouched_after_analysis` — tüm garip dosyalar + biri `FileAttributes.ReadOnly` + biri gizli; çalıştırma öncesi ve sonrası `Fingerprint` eşit; ikinci (önbellekli) çalıştırma sonrası da eşit.
- `Unicode_and_long_paths_are_analyzed` — `Düğün ğüşiöçİı/Çekim 1/` altında JPEG ve 260 karakteri aşan yolda (iç içe klasörler) JPEG: ikisi de analiz edilir.

`OddPathActionTests` (gerçek `FileActionService`, Taşı ve XMP modları):
- `Move_and_undo_round_trip_on_unicode_long_and_readonly_paths` — üç dosya (Türkçe karakterli, >260 karakter yol, salt okunur öznitelikli RAW+JPEG çifti); `_Elenenler`'e taşı → geri al; dosyalar özgün yerinde, hash + öznitelikler aynı.
- `Xmp_on_readonly_folder_reports_error_and_touches_nothing` — klasör salt okunur ACL yerine salt okunur öznitelikli mevcut `.xmp`: işlem hata raporlar, `.xmp` ve görüntü değişmez.

- [ ] **Step 2: Çalıştır, gözle**

Run: `dotnet test tests/Ayikla.App.Tests -c Release --filter "FullyQualifiedName~Robustness"`
Expected: Ya hepsi geçer (bulgu yok, ledger'a "Task 1: bulgu yok: <test>") ya da başarısız olan her test bir bulgudur. Başarısızlık test hatasıysa (yanlış beklenti, üretici hatası) test düzeltilir ve ledger'a Ruling yazılır; ürün kusuruysa test olduğu gibi kalır, bulgu `Task 1: finding: <test> — <belirti>` olarak ledger'a, düzeltme Task 4'e. Kırmızı testler Task 4'e kadar `Skip = "Bulgu F<n>: Task 4"` ile işaretlenir (suite yeşil kalır, RED görülmüş olur).

- [ ] **Step 3: Commit**

```bash
git add tests/Ayikla.App.Tests/Robustness/
git commit -m "test: garip dosya ve yollar için uçtan uca dayanıklılık testleri"
```

---

### Task 2: Yapay bozma eğrileri (kullanıcının NET kareleri)

**Files:**
- Create: `tests/Ayikla.Imaging.Tests/Samples/Degradation.cs` (bozma işlemleri)
- Create: `tests/Ayikla.Imaging.Tests/Samples/DegradationCurves.cs` (ölçüm + rapor)
- Create: `tests/Ayikla.Imaging.Tests/Samples/DegradationCurveTests.cs`
- Modify: `tests/Ayikla.Imaging.Tests/Samples/LabeledShoot.cs` (temiz karelerin listesini ve analiz yardımcısını dışa aç)

**Interfaces:**
- Consumes: `LabeledShoot.Parse`, `FrameAnalyzer`, `PhotoMetrics.From`, `ThresholdEngine.Run`.
- Produces: `Degradation.Gaussian(Mat bgr, double sigma1024)`, `Degradation.Motion(Mat bgr, int length1024, double angleDeg)`, `Degradation.Exposure(Mat bgr, double ev)` (sRGB → doğrusal, ×2^ev, kırp, sRGB), `Degradation.Noise(Mat bgr, double sigma, int seed)`, `Degradation.Recompress(Mat bgr, int quality)`; hepsi yeni `Mat` döner, ölçek parametreleri 1024 uzun kenar birimindedir (tam çözünürlükte `× longEdge / 1024`).
- Produces: `DegradationCurves.Measure(string kind, double level, Sensitivity s) : IReadOnlyList<(string File, IReadOnlyList<Finding> Findings, BlurKind Kind)>` — her temiz kare için: temiz karelerin tamamı + o karenin bozulmuş kopyası (ayrı yol, aynı zaman) tek sette motordan geçer; bozulmuş kopyanın bulguları döner.

Temiz kare = etiketi hiçbir sebep beklemeyen kare (`MediumExpected` ve `HighOnly` boş).

- [ ] **Step 1: Testleri yaz** (`[LabeledShootFact]`)

- `Gaussian_blur_curve` — σ ∈ {0.5, 1, 1.5, 2, 3, 4}: σ ≥ 2 → her temiz karede Orta'da `Blurry`; σ = 0.5 → hiçbirinde Orta'da `Blurry` yok; her karede tespit monoton (bir seviyede işaretlendiyse daha güçlü tüm seviyelerde de).
- `Motion_blur_curve` — uzunluk ∈ {3, 5, 9, 15, 25}, açı ∈ {0, 45, 90}: uzunluk ≥ 15 → Orta'da `Blurry`; uzunluk 3 → yok; işaretlenen uzunluk ≥ 15 bulguların en az 2/3'ü `BlurKind.Motion`; monoton.
- `Exposure_curve` — EV ∈ {−2, −1.5, −1, −0.5, −0.25, +0.25, +0.5, +1, +1.5}: ≤ −1 → Orta'da `Dark`; ≥ +1 → Orta'da `Bright`; ±0.25 → hiçbir hassasiyette (Yüksek dahil) işaret yok; yön doğru (koyulaşan kare asla `Bright` değil, tersi de).
- `Noise_does_not_look_sharp_or_blurry` — gürültü σ ∈ {4, 8, 16}: Orta'da `Blurry` yok; gürültü 8 + Gauss σ 2 → yine `Blurry` (Bölüm 5.2.1: 3×3 Gauss gürültünün skoru şişirmesini önler).
- `Recompression_is_not_a_defect` — kalite 60 ve 40: Orta'da hiçbir bulgu yok.
- `Curve_report_is_written` — `tests/samples/bozma-rapor.md`: tür × seviye × hassasiyet için isabet oranı tablosu.

- [ ] **Step 2: Çalıştır, gözle**

Run: `dotnet test tests/Ayikla.Imaging.Tests -c Release --filter "FullyQualifiedName~DegradationCurve"`
Expected: Task 1 Step 2 ile aynı kural: geçen test ölçülen davranışı sabitler; başarısız olan her eşik bir bulgudur (ledger + `Skip = "Bulgu F<n>: Task 4"`). Plandaki bir hedef ölçümle tutarsız ama ürünün hatası değilse (ör. σ = 1.5 kenarda), hedef değiştirilmez; yalnız monotonluk ve uç seviyeler zorunludur.

- [ ] **Step 3: Commit**

```bash
git add tests/Ayikla.Imaging.Tests/Samples/
git commit -m "test: bulanıklık, hareket, pozlama, gürültü bozma eğrileri"
```

---

### Task 3: Açık lisanslı fotoğraflarla ölçüm

**Files:**
- Create: `tests/get-open-photos.ps1` (manifestteki her dosyayı `tests/samples/acik/<set>/` altına indirir; varsa atlar; SHA1'i manifestle doğrular)
- Create: `tests/open-photos.json` (manifest, git'e girer: set, dosya adı, Commons sayfası, indirme URL'si, yazar, lisans, SHA1, etiketler)
- Create: `tests/Ayikla.Imaging.Tests/Samples/OpenShoot.cs` (manifestten etiket okuyup `LabeledShootReport` üreten değerlendirici)
- Create: `tests/Ayikla.Imaging.Tests/Samples/OpenShootTests.cs`
- Modify: `THIRD-PARTY-NOTICES.md` yok — fotoğraflar dağıtılmaz; atıf manifestte.

**Interfaces:**
- Consumes: `LabeledShootReport`, `LabeledRow`, `ShootLabel` (Task 7.1), `LabeledShoot.Plausible`.
- Produces: manifest kaydı `{ "set": string, "file": string, "page": url, "url": url, "author": string, "license": string, "sha1": string, "expect": ["Blurry"|"Dark"|"Bright"|"ClosedEyes"], "mustNot": [...], "faces": [[x,y], ...] }` — `faces` analiz çözünürlüğünde (uzun kenar 1024, yön düzeltilmiş) her görünür yüzün burun kökü; boş dizi = yüz yok. `OpenShoot.Evaluate(string set, CullSettings s) : LabeledShootReport` her set ayrı segment olarak değerlendirilir.

Kaynak: yalnız Wikimedia Commons (lisans her dosyada açık; API: `action=query&generator=categorymembers&prop=imageinfo&iiprop=url|sha1|extmetadata`). Lisans filtresi: CC0, PD, CC BY, CC BY-SA. Setler (her biri 10–40 kare):

| set | Commons kaynağı | sınar |
|---|---|---|
| `etkinlik` | Tek fotoğrafçının aynı gün çektiği bir etkinlik dizisi (özgün dosyalar, EXIF zamanlı) | gerçek çekim, segment, seri kareler |
| `portre` | Farklı ten renklerinden portreler | yüz bulma genellemesi |
| `grup` | Grup fotoğrafları | küçük ve çok yüz |
| `kusurlu` | "Out-of-focus", "Motion blur", "Underexposed", "Overexposed" kategorileri | gerçek kusur tespiti |
| `goz-kapali` | Gözü kapalı kişiler | göz tespiti |
| `yuzsuz` | Manzara, ürün, mimari, çiçek | sahte yüz |
| `gece-stüdyo` | Gece / düşük ışık ve low-key / high-key stüdyo | yanlış karanlık / patlak |

Etiketleme: her kareyi 1024 px kopyasında gözle incele; yüz merkezleri ızgara bindirilmiş kopyada okunur ve bulunan kutuları çizen kontrol görüntüsüyle doğrulanır (7.1 yöntemi). Belirsiz kare manifestten çıkarılır (atılan kareler ledger'da sayılır).

- [ ] **Step 1: İndir ve etiketle**

Run: `pwsh tests/get-open-photos.ps1`
Expected: tüm manifest dosyaları indirildi, SHA1 eşleşti, "N dosya, M set" yazdı.

- [ ] **Step 2: Testleri yaz** (`[OpenShootFact]`: `tests/samples/acik` yoksa atlanır)

- `Faces_are_found_across_people` — `portre` + `grup` + `etkinlik`: görünür yüzlü karelerin en az %60'ında en az bir gerçek yüz bulunur (7.1'de kullanıcı setinde 21/29 = %72).
- `Faceless_sets_have_few_false_faces` — `yuzsuz`: sahte yüz sayısı ≤ kare sayısının %10'u.
- `Published_photos_are_rarely_flagged_at_medium` — `portre`, `grup`, `yuzsuz`, `gece-stüdyo` birlikte tek segment (EXIF zamanları yok sayılarak): Orta'da `Blurry`/`Dark`/`Bright` işaretlenen kare ≤ %10; `mustNot` ihlali yok.
- `Real_defects_are_caught` — `kusurlu`: Orta'da beklenen sebep isabeti ≥ %60, Yüksek'te ≥ %80.
- `Closed_eyes_never_flag_open_eyes` — `goz-kapali` + `portre`: açık gözlü karede `ClosedEyes` işareti yok; kapalı gözlü kare isabeti rapora yazılır (bilinen sınır, zorunlu değil).
- `Open_report_is_written` — `tests/samples/acik-rapor.md`: set başına `LabeledShootReport.ToMarkdown()`.

- [ ] **Step 3: Çalıştır, gözle**

Run: `dotnet test tests/Ayikla.Imaging.Tests -c Release --filter "FullyQualifiedName~OpenShoot"`
Expected: Task 1 Step 2 kuralı. Oran hedefleri bu aşamanın kabul ölçütüdür; tutmayan her hedef bulgu olur.

- [ ] **Step 4: Commit**

```bash
git add tests/get-open-photos.ps1 tests/open-photos.json tests/Ayikla.Imaging.Tests/Samples/OpenShoot.cs tests/Ayikla.Imaging.Tests/Samples/OpenShootTests.cs
git commit -m "test: açık lisanslı Commons fotoğraflarıyla doğruluk ölçümü"
```

---

### Task 4: Bulguları düzelt

**Files:** bulguya göre `src/` (en olası: `Ayikla.Imaging/Preview/*`, `Ayikla.Imaging/Analysis/*`, `Ayikla.Core/Review/ThresholdEngine.cs`); testler Task 1–3'te zaten yazılı.

Her bulgu için, ledger sırasıyla:
- [ ] `Skip`'i kaldır, testin kırmızı olduğunu gör (RED).
- [ ] systematic-debugging ile kök nedeni bul; en küçük düzeltmeyi yap.
- [ ] Bulgunun testi + `LabeledShootTests` + tüm suite yeşil (GREEN).
- [ ] Commit: `git add <yollar>; git commit -m "fix: <bulgu>"`, ledger: `Task 4: fixed F<n> — <test> RED→GREEN`.

Öncelik: (1) çökme, asılı kalma ve dosya güvenliği — her zaman düzeltilir; (2) NaN / yanlış metin; (3) doğruluk oranları. Doğruluk bulgusu kullanıcı setini geriletmeden düzeltilemiyorsa ya da kök neden kural tabanlı yöntemin sınırıysa (ör. renkli cam), düzeltilmez: `Ruling:` + `Skip = "Bilinen sınır: ..."` + rapordaki not. Bir bulgu için üç düzeltme denemesi başarısızsa durulur (systematic-debugging 4.5) ve bilinen sınır olarak yazılır.

---

### Task 5: Uzun çalışma ve kurulum paketi

**Files:**
- Modify: `src/Ayikla.Benchmark/Program.cs` (`--memory` seçeneği)
- Create: `tools/make-long-run.ps1` (bir kaynak klasördeki JPEG'lere hard link vererek N dosyalık klasör kurar; kopya yok, disk harcamaz)
- Create: `tools/installer-smoke.ps1` (kur → çalıştır → kaldır; veri klasörünü yedekler ve karşılaştırır)
- Test: `tests/Ayikla.App.Tests/PackagingTests.cs` (betiğin veri klasörünü yedekleme ve silmeme kuralını sabitleyen metin testi)

**Interfaces:**
- Produces: `Ayikla.Benchmark <klasör> --memory` — her 500 karede bir `GC.GetTotalMemory(true)` ve `Process.PrivateMemorySize64` satırı; sonda `Bellek artışı (1000→son): X MB → KARŞILANDI/KARŞILANMADI` (eşik 150 MB).

- [ ] **Step 1: Güvenlik testini yaz** — `PackagingTests.Long_run_tools_never_delete` : `tools/make-long-run.ps1` ve `tools/installer-smoke.ps1` metninde `Remove-Item` hedefi yalnız betiğin kendi geçici klasörü ve `%LocalAppData%\AyiklaApp`; `%LocalAppData%\Ayikla` için yalnız `Copy-Item` ve `Get-FileHash`. Çalıştır → FAIL (dosyalar yok).
- [ ] **Step 2: Betikleri ve `--memory`'yi yaz**, testi çalıştır → PASS.
- [ ] **Step 3: Uzun çalışma**

Run: `pwsh tools/make-long-run.ps1 -Source tests/samples/ayiklama -Count 5000` ardından `dotnet run -c Release --project src/Ayikla.Benchmark -- <klasör> --memory`
Expected: hata 0, `Bellek artışı ... KARŞILANDI`. Sonra Release uygulamayı bu klasörle aç (`Ayikla.exe <klasör>`), analiz bitene dek bekle, ızgarayı UIA `ScrollPattern` ile baştan sona kaydır; süreç belleği ve kaydırma sırasında pencerenin yanıt verdiği (`UIA` çağrıları < 1 sn) kaydedilir; ekran görüntüsü yalnız uygulamanın kendi penceresinden (PrintWindow).

- [ ] **Step 4: Kurulum paketi**

Run: `pwsh tools/publish.ps1` ardından `pwsh tools/installer-smoke.ps1`
Expected: Kurulum `%LocalAppData%\AyiklaApp` altına; kurulan `Ayikla.exe` açılır ve ana pencere UIA ile bulunur; kapatılır; kaldırma sonrası `%LocalAppData%\AyiklaApp\current` yok; `%LocalAppData%\Ayikla` içindeki her dosyanın SHA256'sı kurulum öncesiyle aynı. Herhangi bir sapma bulgudur (Task 4 kuralı, ama düzeltme bu task'ta).

- [ ] **Step 5: Commit**

```bash
git add src/Ayikla.Benchmark/Program.cs tools/make-long-run.ps1 tools/installer-smoke.ps1 tests/Ayikla.App.Tests/PackagingTests.cs
git commit -m "test: uzun çalışma bellek ölçümü ve kurulum paketi duman testi"
```

---

## Bitiş

Tüm suite (Release, 4 test projesi) yeşil; `src` içinde `File.Delete` yok; üç rapor (`tests/samples/bozma-rapor.md`, `tests/samples/acik-rapor.md`, uzun çalışma ve kurulum çıktısı ledger'da) kullanıcıya özetlenir: bulunan / düzeltilen / bilinen sınır olarak kalan kusurlar.
