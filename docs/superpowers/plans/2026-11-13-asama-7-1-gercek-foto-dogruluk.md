# Aşama 7.1: Gerçek Fotoğraflarda Doğruluk — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Kullanıcının etiketli gerçek çekiminde (33 JPEG, `FOTO AYIKLAMA PROJE`) bulanık, karanlık, patlak ve göz kapalı kareleri yakalamak. Bugün varsayılan ayarlarla 33 karenin hiçbiri işaretlenmiyor.

**Architecture:** Önce etiketli seti ölçen, yalnızca örnekler varken çalışan bir değerlendirme aracı kurulur. Her düzeltme bu araçla ölçülüp kabul edilir. Düzeltmeler kural tabanlıdır ve model içermez:
- **Pozlama:** göreceli kuralın ek koşulu gevşetilir (kullanıcı onayladı).
- **Yüz bulma:** ten maskesi kenarlarla bölünür, boyut ve oran filtreleri genişletilir.
- **Bulanıklık:** yüz bölgesi ölçek normalize keskinlikle ayrıca değerlendirilir.
- **Göz:** gerçek yüzlerde ölçülür, gerekirse ayarlanır.

**Tech Stack:** .NET 10, OpenCvSharp4 (yalnız `imgproc` / `core`), xUnit.

**Spec:** `CLAUDE.md` (Bölüm 5.2–5.6, 6, 11).

**Kullanıcı kararları (2026-11-13):**
1. Düzeltme planı yazılsın.
2. Pozlama kuralında spec 5.3'ten sapmaya izin var ("gevşet").
3. ÇOK KARANLIK NET1 ve NET2 yalnızca **Yüksek** hassasiyette "karanlık" olsun, Orta'da olmasın.

**Bilinen sınırlar (kullanıcıya söylendi):**
- **Aşırı uyum riski:** Set tek kişi, tek çekim ve 33 kare. Eşikler bu sete göre ayarlanır.
- **Spec dışı kategoriler:** "AĞIZ YÜZ YAMUK", "ELLER YÜZ KAPATMIŞ" ve "YÜZÜ BELLİ OLMAYAN" spec'te yok, aranmaz. Bu kareler yalnızca yanlışlıkla bulanık / karanlık / patlak işaretlenmemeli.

## Global Constraints

- Yapay zekâ / makine öğrenmesi yok: ONNX, DNN, Haar / LBP cascade ve eğitilmiş model kullanılmaz (Bölüm 2.1).
- `File.Delete` yok, kaynak salt okunur (Bölüm 2.2–2.3).
- Eşikler çekim setine göre görecelidir: robust z, k = Düşük 3.5 / Orta 2.5 / Yüksek 1.8 (Bölüm 6).
- Göz sonucu her zaman "olası"dır ve tek başına otomatik eleme sebebi sayılmaz (Bölüm 5.5).
- Analiz 1024 px'te yapılır. Göz ve yüz ayrıntısı tam çözünürlüklü önizlemeden kırpılır (Bölüm 5.1, 5.5.1).
- Kullanıcının fotoğrafları git'e girmez: `tests/samples/` ve `/FOTO AYIKLAMA PROJE/` `.gitignore`'da olmalı.

## Review Focus

1. **Low-key / high-key çekim:** Gevşetilen pozlama kuralı, çoğunluğu karanlık olan sette her kareyi işaretlememeli. → Task 2 testi.
2. **Yüzü olmayan çekimler (manzara, ürün):** Bulanıklık sonucu öncekiyle birebir aynı kalmalı. → Task 4 testi.
3. **Sıcak tonlu manzara / ürün kareleri:** Ten maskesi sahte dev "yüz" üretmemeli. → Task 3 örnek testi (9 RAW + HEIC).
4. **Çok yüzlü kare:** Yüz keskinliği en büyük yüzden (özne) alınmalı, arka plandaki küçük yüzlerden değil. → Task 4 testi.
5. **Önbellek:** Algoritma değişince eski analizler kullanılmamalı. `AnalysisVersion.Current` 3'e çıkar. → Task 3 testi.

---

### Task 1: Etiketli değerlendirme aracı

**Files:**
- Create:
  - `tests/Ayikla.Imaging.Tests/Samples/LabeledShoot.cs` (etiket çıkarımı, değerlendirici, rapor)
  - `tests/Ayikla.Imaging.Tests/Samples/LabeledShootTests.cs`
- Modify: `.gitignore` (`/FOTO AYIKLAMA PROJE/` eklenir)
- Veri: `FOTO AYIKLAMA PROJE/*.JPG` → `tests/samples/ayiklama/` **kopyalanır**. Taşınmaz; özgün klasöre dokunulmaz.

**Interfaces — Produces:**
- `LabeledShoot.Directory` = `tests/samples/ayiklama`.
- `[LabeledShootFact]`: klasör yoksa ya da boşsa testi atlar.
- `record ShootLabel(string File, CullReasonSet MediumExpected, CullReasonSet HighOnly, CullReasonSet MustNotAtMedium, bool FaceVisible)` ve `static ShootLabel LabeledShoot.Parse(string fileName)`.
- `LabeledShootReport LabeledShoot.Evaluate(CullSettings settings)`:
  - Gerçek çıkarıcı + `FrameAnalyzer.CreateDefault()` + `ThresholdEngine` ile çalışır.
  - Rapor alanları: dosya başına bulgular, yüz sayısı, en büyük yüz genişliği oranı, göz açıklığı, `FaceSharpness`.
  - Sayaçlar: `Hits(CullReason)`, `Misses(CullReason)`, `FalsePositives(CullReason)`, `FacesFound`, `FaceVisibleCount`, `ImplausibleFaces`.
  - `string ToMarkdown()`.
- `CullReasonSet` = `IReadOnlySet<CullReason>`.

**Etiket kuralı** (dosya adı büyük harfe çevrilir, tr-TR):

| Ad | Orta'da beklenen | Yalnız Yüksek'te | Orta'da olmamalı |
|---|---|---|---|
| `BULANIK*` | Blurry | — | — |
| `ÇOK KARANLIK NET3` | Dark | — | Bright |
| `ÇOK KARANLIK NET1`, `NET2` | — | Dark | Dark, Bright |
| `ÇOK PARLAK NET1`, `NET2` | Bright | — | Dark |
| `ÇOK PARLAK NET3` | — | Bright | Dark |
| `GÖZ KAPALI*` | ClosedEyes | — | — |
| `GÖZ AÇIK*` | — | — | ClosedEyes |
| adında `NET` geçen her dosya | — | — | Blurry |
| `ÇOK KARANLIK` / `ÇOK PARLAK` dışındaki her dosya | — | — | Dark, Bright |

`FaceVisible` = false olanlar: `YÜZÜ BELLİ OLMAYAN*`, `ELLER KOLLAY YÜZ KAPATMIŞ*`, `ÇOK KARANLIK NET3`. Diğer tüm dosyalar true.

**Akla yatmayan yüz:** genişliği karenin %60'ından büyük olan ya da merkezi karenin alt %40'ında kalan yüz.

- [ ] **Step 1:** Fotoğrafları `tests/samples/ayiklama/` altına kopyala. `.gitignore`'a `/FOTO AYIKLAMA PROJE/` ekle. `git status` ile hiçbir JPEG'in izlenmediğini doğrula.
- [ ] **Step 2: Failing testler:**
  - `Parse_reads_labels_from_file_names`: tablo satırları. Ör. `"ÇOK KARANLIK NET1.JPG"` → `HighOnly = {Dark}`, `MustNotAtMedium ⊇ {Dark, Bright}`.
  - `[LabeledShootFact] Report_is_written`: `Evaluate(CullSettings.Default)` 33 satır üretir. Rapor `tests/samples/ayiklama/_rapor.md` dosyasına yazılır (git dışı).
- [ ] **Step 3:** RED → uygula → GREEN.
- [ ] **Step 4:** Başlangıç ölçümünü deftere yaz:
  - Bugün: 0 / 5 bulanık, 0 / 1 karanlık, 0 / 2 patlak, 0 / 3 göz kapalı, yüz 4 / 29 (2'si akla yatmayan).
  - Commit: `test: etiketli gerçek çekim değerlendirme aracı`.

### Task 2: Pozlama — göreceli kuralın ek koşulunu gevşet (spec 5.3'ten onaylı sapma)

**Files:**
- Modify: `src/Ayikla.Core/Review/ThresholdEngine.cs:150-181`
- Test: `tests/Ayikla.Core.Tests/Review/ExposureRelaxationTests.cs`, `LabeledShootTests.Exposure_targets`

**Kural:**
- **Karanlık aday:** `z < −k` ve şunlardan biri:
  - `DarkRatio > %20` (eski koşul), veya
  - `log2(medyan / ortalama) ≥ S(hassasiyet)`.
- **Patlak aday:** `z > k` ve şunlardan biri:
  - `ClippedRatio > %2` (eski koşul), veya
  - `log2(ortalama / medyan) ≥ S`.
- **S değerleri (EV):** Düşük **0,60** · Orta **0,30** · Yüksek **0,25**.
  - Bu değerler setten ölçüldü: segment medyanı 153,5; NET1 / NET2 0,29–0,30 EV koyu; PARLAK 0,26 / 0,32 / 0,40 EV parlak; BULANIK5 0,24; en parlak NET kare 0,16.
- **Açıklama metni:** `"Parlaklık segment ortancasından {x:0.0} EV koyu"` (parlakta "açık").
- Low-key / high-key koruması aynen kalır.

- [ ] **Step 1: Failing testler** (30 karelik segment, ortalama 150 ± 5, `DarkRatio = 0,01`, `ClippedRatio = 0,001`):
  - `Uniformly_underexposed_frame_is_dark_at_medium`: ortalama 34, `DarkRatio = 0,026` → Orta'da Dark.
  - `Slightly_dark_frame_only_at_high`: ortalama 124 → Orta'da yok, Yüksek'te Dark.
  - `Bright_frame_without_clipping_at_medium`: ortalama 191, `Clipped = 0,003` → Orta'da Bright.
  - `Moderately_bright_frame_only_at_high`: 183 → Orta'da yok, Yüksek'te Bright.
  - `Small_deviation_never_flagged`: 171 → Yüksek'te bile yok.
  - `Low_key_set_is_not_flagged_wholesale`: 30 karenin 20'si ortalama 40, `DarkRatio = 0,1`; 34'lük kare Orta'da Dark **değil**.
  - `[LabeledShootFact] Exposure_targets`:
    - Orta'da Dark = {ÇOK KARANLIK NET3}, Bright ⊇ {ÇOK PARLAK NET1, NET2}.
    - Yüksek'te ayrıca ÇOK KARANLIK NET1 / NET2 Dark ve ÇOK PARLAK NET3 Bright.
    - Hiçbir `MustNotAtMedium` ihlali olmaz.
- [ ] **Step 2:** RED → uygula → GREEN, tüm Core testleri yeşil. Commit: `feat: pozlamada göreceli kural EV farkıyla da tetiklenir`.

### Task 3: Yüz bulmayı gerçek çekimlerde sağlamlaştır

**Files:**
- Modify:
  - `src/Ayikla.Imaging/Analysis/FaceRegionFinder.cs`
  - `src/Ayikla.Core/Analysis/FaceModels.cs` (varsayılanlar)
  - `src/Ayikla.Core/Analysis/AnalysisModels.cs` (`AnalysisVersion.Current = 3`)
- Test:
  - `tests/Ayikla.Imaging.Tests/Analysis/FaceRegionFinderTests.cs`
  - `LabeledShootTests.Face_targets`
  - `Samples` RAW testi
  - `AnalysisCacheTests`

**Değişiklikler** (sırayla uygulanır; her adımdan sonra `Face_targets` ölçülür; hedefe ulaşan ilk adımda durulur ve deftere yazılır):
1. **Kenarla bölme:** Ten maskesinden `dilate(Canny(gri, 40, 120), 3×3)` çıkarılır, sonra mevcut açma / kapama uygulanır. Böylece yüz boyundan ve arka plandan konturdan ayrılır.
2. **Varsayılanlar:**
   - `MinAreaRatio` 0,005 → **0,002**: boy çekimde yüz 1024 px'te ~%0,35.
   - `MinAspect` 1,0 → **0,8**: sakal ve gözlük ten bölgesini kısaltıyor.
3. **Dev bileşen reddi:** Genişliği karenin %60'ından büyük bileşen yüz sayılmaz.
4. **İkinci geçiş** (yalnızca 1–3 yetmezse): Dar kutu (Cr 138–168, Cb 85–122) ile ikinci geçiş yapılır, adaylar birleştirilir (IoU > 0,3 olanlardan büyüğü kalır).

- [ ] **Step 1: Failing testler:**
  - `Face_touching_neck_and_warm_background_is_found`: Sentetik. Yüz, aynı ten renginde boyun ve ten renkli kemer arka planına bitişik. Yüz konturu çizili. 1 yüz bulunur.
  - `Small_face_in_full_body_shot_is_found`: 1024 × 683 karede 45 × 56 px yüz.
  - `Component_wider_than_60_percent_is_rejected`.
  - `Cache_ignores_version_2_rows`: `version = 2*100000 + parmak izi` satırı okunmaz.
  - `[SampleFact] No_implausible_faces_on_raw_samples`: 9 RAW + HEIC.
  - `[LabeledShootFact] Face_targets`: `FacesFound ≥ 21` / 29 yüzü görünen kare (%70) ve `ImplausibleFaces == 0`.
- [ ] **Step 2:** RED → değişiklik 1 → ölç → … Mevcut sentetik yüz ve göz testlerinin hepsi yeşil kalmalı.
- [ ] **Step 3:** Hedefe ulaşılamazsa 4. adımdan sonra durulur. Ulaşılan oran ve kalan hatalı kareler kullanıcıya raporlanır; daha fazla ayar denemesi yapılmaz. Commit: `feat: yüz bulma gerçek çekimlerde (kenarla bölme, küçük yüz)`.

### Task 4: Bulanıklıkta özne (yüz) keskinliği

**Files:**
- Modify:
  - `src/Ayikla.Imaging/Analysis/FrameAnalyzer.cs` (tam çözünürlükten yüz keskinliği)
  - `SharpnessAnalyzer.cs` (yeni yöntem)
  - `src/Ayikla.Core/Review/ThresholdEngine.cs` (yüz z'si)
- Test:
  - `tests/Ayikla.Imaging.Tests/Analysis/FaceSharpnessTests.cs`
  - `tests/Ayikla.Core.Tests/Review/FaceBlurRuleTests.cs`
  - `LabeledShootTests.Blur_targets`

**Interfaces:**
- `double? SharpnessAnalyzer.FaceSharpness(Mat fullBgr, Rect faceInFull)`:
  - Yüz kutusu tam çözünürlükten kırpılır ve genişliği **256 px** olacak şekilde ölçeklenir (INTER_AREA).
  - Yüz tam çözünürlükte 128 px'ten darsa `null` döner.
  - Gri → 3×3 Gauss → Laplacian varyansı, yüzün orta %80'inde (kenar arka planı girmesin).
- `SharpnessResult.FaceScore` artık bu değerdir (ölçek normalize) ve **en büyük yüzden** alınır.
- `PhotoMetrics.FaceSharpness` değişmeden bunu taşır.

**Kural** (segment başına):
- `FaceSharpness`'i olan en az 5 kare varsa `faceZ` = log(FaceSharpness) üzerinden robust z hesaplanır.
- `z < −k` **veya** `faceZ < −k` ise Bulanık.
- Açıklama: `"Yüz keskinliği bu segmentin %X'inden düşük"`.
- Yüzü olmayan kare ve 5'ten az yüzlü segment eskisi gibi değerlendirilir.

- [ ] **Step 1: Failing testler:**
  - `Face_sharpness_is_scale_normalized`: Aynı keskin yüz 300 px ve 900 px genişlikte. Skorlar ±%20 içinde.
  - `Face_sharpness_drops_with_blur`: σ 1, 2, 4 ile monoton azalır.
  - `Largest_face_is_used`.
  - `Tiny_face_gives_null`.
  - `Soft_face_with_sharp_background_is_blurry`: Core, sahte metrikler. 30 kare; global keskinlik hepsinde aynı, birinin yüz keskinliği medyanın 1/4'ü → Orta'da Blurry.
  - `Faceless_segment_unchanged`: Yüzsüz 30 karede sonuçlar eski motorla birebir aynı.
  - `[LabeledShootFact] Blur_targets`: Orta'da BULANIK1–5'ten en az 4'ü Blurry; adında `NET` geçen hiçbir kare Orta'da Blurry değil.
- [ ] **Step 2:** RED → uygula → GREEN, tam suite yeşil. Commit: `feat: bulanıklıkta ölçek normalize yüz keskinliği`.

### Task 5: Göz kapalı — gerçek yüzlerde ölçüm ve ayar

**Files:**
- Modify (gerekirse): `src/Ayikla.Imaging/Analysis/EyeStateAnalyzer.cs`
- Test: `LabeledShootTests.Eye_targets`, mevcut `EyeStateAnalyzerTests`

- [ ] **Step 1:** `[LabeledShootFact] Eye_targets` testini yaz:
  - Orta'da GÖZ KAPALI 1–3'ten en az 2'si ClosedEyes.
  - GÖZ AÇIK 1–4'ün hiçbiri ClosedEyes değil.
  - Çalıştır, açıklık değerlerini deftere yaz.
- [ ] **Step 2:** Hedef tutmazsa göz kırpıntıları tam çözünürlükte incelenir. Gözlük çerçevesi ve camdaki yansıma sklera / blob ölçümünü bozuyorsa yalnız şu ayarlar yapılabilir:
  - göz bölgesinin dikey sınırı,
  - camdaki parlak yansımanın (V > 240, S < 20, küçük alan) sklera sayımından çıkarılması,
  - metrik ağırlıkları.
  Her değişiklikte mevcut sentetik göz testleri yeşil kalmalı.
- [ ] **Step 3:** İki denemeden sonra hedef hâlâ tutmazsa durulur ve sınır olarak raporlanır: "gözlüklü yüzde kural tabanlı göz tespiti güvenilmez" (Bölüm 5.5.5 bunu zaten öngörüyor). Commit (değişiklik varsa): `fix: gözlüklü gerçek yüzlerde göz açıklığı`.

### Task 6: Kabul

- [ ] **Step 1:** Tam suite yeşil; etiketli set testleri (`Exposure_targets`, `Face_targets`, `Blur_targets`, `Eye_targets`) sonuçlarıyla birlikte raporlanır. Release derlemesi 0 / 0. `src/` model / silme taraması temiz.
- [ ] **Step 2:** Uygulamada `tests/samples/ayiklama` açılır ve ekran görüntüsü alınır (PrintWindow): Orta ve Yüksek hassasiyette sol panel sayıları ve inceleme paneli.
- [ ] **Step 3:** Kullanıcıya etiket bazında önce / sonra tablosu sunulur. Aşırı uyum uyarısı ve yeni çekimlerle yeniden ölçme önerisi eklenir.
