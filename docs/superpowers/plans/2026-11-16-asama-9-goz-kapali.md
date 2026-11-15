# Aşama 9: Göz Kapalı Tespiti — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gözü kapalı kişiyi gerçek fotoğraflarda bulmak. Öncelik: grupta gözünü kapatan tek kişi ve gelin–damat (çift) portreleri; asıl yük seride aynı kişiyi karşılaştıran kurala biner.

**Architecture:**
- `EyeStateAnalyzer` göz kutusuna artık güvenmez.
- Yüzün tam çözünürlüklü kesitinde gözü yeniden bulur (`EyeLocator`). Göz, yüzün üst yarısında, kaşın altındaki, koyu çekirdekli, simetrik bir çift olarak aranır.
- Açıklığı iki ölçüyle hesaplar:
  - Koyu çekirdeğin biçimi: iris yuvarlak, kirpik çizgisi ince ve uzun.
  - Göz akı payı: tende ten dışı, açık renkli bölge.
- Göz bulunamazsa ya da göz tek kare kararı için çok küçükse göz sonucu yoktur. Yanlış yeri ölçmek yerine hiç ölçülmez.
- Göz kapalı bulgusunun açıklaması gruptaki kişiyi belirtir ("soldan 2. kişi").

**Tech Stack:** .NET 10, OpenCvSharp4 (yalnız `imgproc` / `core`), xUnit.

**Spec:** `CLAUDE.md` Bölüm 2.1, 5.4.5, 5.5, 5.6, 7.5. Önceki aşama: `docs/superpowers/plans/2026-11-15-asama-8-yuz-bulma.md`.

## Ön ölçüm (prototip, 2026-11-16)

Veri: açık setteki 59 gerçek yüz (≥ 60 px) ve kullanıcının etiketli çekimi (aynı kişi; açık, kapalı ve göz kırpma kareleri).

- **Bugünkü durum:**
  - Göz kutusu çoğu yüzde yanlış yerde: saç, kulak, kaş ya da gözlük çerçevesi.
  - Göz akı ölçüsü (HSV, S < 50, V > 160, ten hariç) gerçek gözlerde hemen hep 0.
  - Açıklık açık gözde 0,24–0,67, kapalı gözde 0,34–0,59: ayrım yok.
  - Açık sette kapalı gözlü 29 kare var; Yüksek'te hiçbiri işaretlenmiyor.
- **Göz konumu:** Yeni yöntem, yüz kesitinde serbest konumlu simetrik çift ve en alttaki koyu çekirdekli çifti seçiyor. Sonuç:
  - Kullanıcının çekiminde 22 yüzün 16'sında, gruplarda 20 yüzün 16'sında gözü doğru buluyor.
  - Portrelerde 6 yüzün 1'inde buluyor, çünkü yüz kutusu boyun ve saçla kayık.
- **Açık ile kapalının ayrımı:** Kullanıcının çekiminde iki ölçü ayırıyor:

  | Ölçü | Açık gözler | Kapalı (gözlüklü) |
  |---|---|---|
  | Koyu çekirdek yükseklik / genişlik | çoğunlukla ≥ 0,45 | 0,34 / 0,36 |
  | Göz akı payı | çoğunlukla ≥ 0,07 | ≤ 0,013 |

  Göz kırpma karesinde iki göz ayrı ayrı doğru ölçülüyor (sol 0,71 / sağ 0,22).
- **Küçük gözlerde ayrım yok:** Commons 1920 px küçük resimlerde göz ~25 px. Orada açık göz de kapalı gibi ölçülüyor (çekirdek 0,2–0,4, göz akı 0). Kullanıcının 24 MP karelerinde göz ~150 px. Bu yüzden tek kare (mutlak) kararı yalnız kaynakta en az 40 px genişliğindeki gözlerde verilir.
- **Doğrulanamayan:** Düğün serilerinde gerçek isabet. Kullanıcıdan seri yok, Commons'ta grup / çift kapalı göz örneği yok. Seri kuralı sentetik testlerle sınanır.

## Global Constraints

- Yapay zekâ / makine öğrenmesi yok, eğitilmiş model yok (Bölüm 2.1). Eşikler ölçüm dağılımlarından elle seçilir.
- Göz sonucu her zaman "olası"dır ve tek başına eleme sebebi olmaz (Bölüm 5.5).
- Açık göz kapalı sayılmaz: açık setteki `Closed_eyes_never_flag_open_eyes` 0 ihlalde kalır; kapsamı gruplara genişletilir.
- Göz bölgesi tam çözünürlüklü önizlemeden kırpılır (Bölüm 5.5.1). Yeni tam çözme eklenmez; mevcut çözme paylaşılır.
- Hız: 1000 dosya, 7 analiz iş parçacığında < 60 sn (Bölüm 7.5; Aşama 8 sonrası 55,3 sn).
- `LabeledShootTests` hiçbir hedefi geriletmez. Yüz bulma (Aşama 8) değişmez.
- Commit mesajları Türkçe, açık yol listesiyle `git add`. `tests/samples/` ve kullanıcı fotoğrafları git'e girmez.

## Review Focus

1. Gözlük çerçevesi, kaş, ağız ya da burun deliği çifti göz sanılırsa açık göz kapalı ölçülür → sentetik gözlük / ağız testleri (Task 1) ve açık setteki açık göz bekçisi (Task 3).
2. Küçük gözde ölçü güvenilmez → kaynakta < 40 px göz için sonuç yok (Task 1 testi).
3. Seride aynı kişinin bir karede göz konumu bulunup diğerinde bulunamaması: bulunamayan karede sonuç yoktur, karşılaştırmaya girmez (Task 1, `EyeRules` mevcut davranışı).
4. Çift ya da grupta yan yana iki kişinin seride izleri karışırsa yanlış kişi karşılaştırılır → `EyeRules` eşleşme testi (Task 2).
5. Analiz sürümü değişmezse eski açıklıklar önbellekten gelir → `AnalysisVersion.Current = 5` (Task 1).

---

### Task 1: Gözü yeniden bulma ve yeni açıklık ölçüsü

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/EyeLocator.cs`
- Modify: `src/Ayikla.Imaging/Analysis/EyeStateAnalyzer.cs` (yeniden yazılır), `src/Ayikla.Core/Analysis/AnalyzerInterfaces.cs` (`IEyeStateAnalyzer.Analyze` → `EyeResult?`), `src/Ayikla.Imaging/Analysis/FrameAnalyzer.cs` (null sonuç), `src/Ayikla.Core/Analysis/AnalysisModels.cs` (`Current = 5`, açıklama "5: göz yeniden bulma, çekirdek biçimi ve göz akı payıyla açıklık (Aşama 9)")
- Test: `tests/Ayikla.Imaging.Tests/Analysis/EyeStateAnalyzerTests.cs`, `FrameAnalyzerTests.cs`, `tests/Ayikla.Core.Tests/Analysis/FaceModelsTests.cs` (sürüm 5)

**Interfaces:**
- Produces:
  - `internal static class EyeLocator` with `(Rect Left, Rect Right)? Locate(Mat faceCrop, FaceDetectionOptions options)`. It takes the face crop normalized to width `NormalizedWidth` and returns eye rects in crop coordinates.
  - `EyeStateAnalyzer.Analyze(Mat bgr, FaceCandidate face) : EyeResult?`.
- `EyeMeasure` alanları yerinde kalır (önbellek biçimi değişmez), anlamları:

  | Alan | Anlamı |
  |---|---|
  | `ScleraRatio` | göz akı payı |
  | `BlobAspect` | koyu çekirdek yükseklik / genişlik |
  | `DarkBandRatio` | açıklık yüksekliği / göz genişliği |
  | `IrisCircle` | mevcut Hough kanıtı, bilgi amaçlı, ağırlığı 0 |

**Algoritma (prototip değerleri; sabitler `public const`, Türkçe belge yorumlu):**

1. Yüz kutusu tam çözünürlükte kırpılır ve genişliği `NormalizedWidth = 240` px'e ölçeklenir (küçültmede `Area`, büyütmede `Cubic`).
2. Kesitte ten maskesi ayardan alınır. Yerel ten parlaklığı 41 px kutu penceresiyle hesaplanır: `ortalama(Y·ten) / ortalama(ten)`. "Göz malzemesi" = `Y < 0.75 × yerel` ∪ ten dışı, ardından 3×3 açma.
3. Arama bandı kesit yüksekliğinin %15–%50'sidir; bileşen bu bantta etiketlenir. Aday bileşen koşulları:
   - genişlik 0,08W–0,32W,
   - yükseklik ≤ genişlik,
   - kesitin sol / sağ kenarına değmez,
   - en koyu pikseli `< 0.5 × yerel ten` (koyu çekirdek: göz altı gölgesi elenir).
4. Çift koşulları (a solda):
   - aralık `d` ∈ [0,2W, 0,6W],
   - |dy| ≤ 0,25·d,
   - genişlik benzerliği ≥ 0,5,
   - her genişlik ∈ [0,25·d, 0,9·d],
   - yatayda örtüşmez,
   - aradaki köprü (göz yüksekliğinde) en az %50 ten.

   Geçerli çiftlerden göz çizgisi en altta olan seçilir (kaş değil göz). Çift yoksa `null`.
5. Her göz bileşeninde iki ölçü hesaplanır:
   - **Çekirdek:** `Y < min + 0.35·(yerel − min)` olan en büyük parça; `BlobAspect` = yükseklik / genişlik.
   - **Göz akı payı:** bileşende `ten dışı ∧ Y > 0.6 × yerel` piksel oranı.
6. Göz açıklığı = `0.6·clamp((BlobAspect − 0.25) / 0.5) + 0.4·clamp(ScleraRatio / 0.15)`. Yüz açıklığı iki gözün ortalamasıdır.
7. Gözün kaynak genişliği (bileşen genişliği / 240 × kaynak yüz genişliği) `MinEyePixels = 40`'tan küçükse sonuç `null`.

- [ ] **Step 1: Başarısız testler** (`EyeStateAnalyzerTests`; mevcut sıralama testleri korunur, gerekirse yeni eşiğe uyarlanır):
  - `Eye_is_relocated_when_the_candidate_eye_rect_is_on_the_brow`: sentetik açık yüz (2048 tuvalde 400×520), aday göz kutuları kaşların üzerine kaydırılmış. Açıklık ≥ 0,6.
  - `Closed_eyes_score_low_even_with_dark_lashes`: kapalı göz kalın (yüz genişliği / 30) kirpik çizgisiyle çizilir. Açıklık ≤ 0,2.
  - `Mouth_is_not_taken_for_eyes`: gözler ten rengine boyanmış (gözsüz) yüz, ağız yerinde. Sonuç `null`.
  - `Glasses_frame_is_not_taken_for_eyes`: açık gözler ve yuvarlak gözlük çerçevesi (3 px). Açıklık ≥ 0,6.
  - `Small_eyes_give_no_result`: yüz kaynakta 150 px genişliğinde (göz < 40 px). Sonuç `null`.
  - `FrameAnalyzerTests.Face_without_locatable_eyes_has_no_eye_result`: gözsüz sentetik yüz → `Eyes == null`.
- [ ] **Step 2:** Run: `dotnet test tests/Ayikla.Imaging.Tests -c Release --filter "FullyQualifiedName~EyeStateAnalyzerTests|FullyQualifiedName~FrameAnalyzerTests"` → Expected: yeni testler FAIL.
- [ ] **Step 3:** `EyeLocator`, yeni `EyeStateAnalyzer`, nullable arayüz, `FrameAnalyzer`, sürüm 5.
- [ ] **Step 4:** Run: `dotnet test Ayikla.sln -c Release --filter "FullyQualifiedName~EyeStateAnalyzerTests|FullyQualifiedName~FrameAnalyzerTests|FullyQualifiedName~FaceModelsTests|FullyQualifiedName~FaceRegionFinderTests|FullyQualifiedName~EyePairFaceFinderTests"` → Expected: PASS.
- [ ] **Step 5:** Commit: `feat: göz yeniden bulma ve çekirdek / göz akı açıklığı (Aşama 9)`.

### Task 2: Grupta ve çiftte kişiyi söyleyen bulgu

**Files:**
- Modify: `src/Ayikla.Core/Review/EyeRules.cs`
- Test: `tests/Ayikla.Core.Tests/Review/EyeRulesTests.cs`

**Davranış:**
- Karede birden çok açıklığı ölçülmüş yüz varsa, bulgu açıklamasının sonuna kişinin yeri eklenir. Yer, yüz merkezlerinin x sırasıyla belirlenir: `" · soldan 2. kişi"`.
- Tek yüzde ek yoktur.
- Seride yan yana iki kişinin izleri karışmamalı: eşleşme mevcut konum + genişlik kuralıdır.

**Testler:**
- `Closed_eyes_in_a_group_name_the_person`: tek kare, 4 yüz, yalnız soldan 3.'nün açıklığı 0,05 → açıklama "soldan 3. kişi" içerir.
- `Couple_tracks_do_not_swap_in_a_burst`: 3 karelik seri, iki yüz yan yana. Merkezler 0,40 / 0,58, genişlik 0,15. 2. karede yalnız sağdaki 0,1, diğerleri 0,8 → yalnız 2. kare işaretlenir ve açıklama "soldan 2. kişi" içerir.
- `Single_face_finding_has_no_person_suffix`.

- [ ] Step 1: testleri yaz.
- [ ] Step 2: Run `dotnet test tests/Ayikla.Core.Tests -c Release --filter "FullyQualifiedName~EyeRulesTests"` → FAIL.
- [ ] Step 3: uygula.
- [ ] Step 4: aynı komut → PASS.
- [ ] Step 5: commit `feat: göz kapalı bulgusu gruptaki kişiyi belirtir`.

### Task 3: Ölçüm, bekçiler, hız

**Files:**
- Modify: `tests/Ayikla.Imaging.Tests/Samples/OpenShootTests.cs`, `tests/Ayikla.Imaging.Tests/Samples/LabeledShootTests.cs`

**Steps:**

- [ ] **Step 1: Açık göz bekçisini genişlet.** `Closed_eyes_never_flag_open_eyes` portre + goz-kapali + grup üzerinden çalışır, Orta'da 0 ihlal. Kırmızıysa Task 1 sabitleri sıkılaştırılır, bekçi gevşetilmez.
- [ ] **Step 2: Kapalı göz yakalama.**
  - Açık setin kapalı gözlü karelerinin Yüksek'te işaretlenen sayısı ölçülür (önce 0/29) ve `Open_report_is_written` raporuna yazılır.
  - Yeni bekçi `Closed_eyes_are_caught_in_open_set` ölçülen değere sabitlenir.
- [ ] **Step 3: Kullanıcının çekimi.**
  - Yeni `LabeledShootFact` `Closed_eye_frame_scores_below_open_frames`: `GÖZ KAPALI NET1` açıklığı, `GÖZ AÇIK` karelerinin açıklık ortancasının yarısından düşük.
  - Atlanan `Closed_eyes_are_flagged` çalıştırılır: geçiyorsa atlama kaldırılır, geçmiyorsa atlama metni yeni ölçümle güncellenir.
  - `Open_eyes_are_not_flagged_closed` yeşil kalır.
- [ ] **Step 4:** Run: `dotnet test Ayikla.sln -c Release` → Expected: tümü yeşil.
- [ ] **Step 5: Hız.** `tools/make-long-run.ps1 -Count 1000`, `Ayikla.Benchmark --analyze 7` → < 60 sn. Ardından `-Remove`.
- [ ] **Step 6:** Commit: `test: Aşama 9 göz ölçümleri bekçilere sabitlendi`.
