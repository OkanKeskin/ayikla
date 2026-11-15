# Aşama 8: Yüz Bulma Dayanıklılığı — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ten bölgesi boyun, saç, el ya da ten renkli arka planla birleştiğinde ve gözler kapalıyken de yüzü bulmak (bulgu F7), sahte yüz sayısını kabul edilebilir sınırda tutarak.

**Architecture:** `FaceRegionFinder`'a üçüncü bir geçiş eklenir: `EyePairFaceFinder`. Bileşenin şekline (en/boy, doluluk, genişlik) bakmaz; ten bölgesinin içinde, çevresindeki tenden belirgin koyu, yatay iki lekeyi (göz / kapalı gözün kirpik çizgisi) eşler, yüz kutusunu göz aralığından kurar ve yüzün yapısıyla doğrular (gözler arası köprü ten, gözlerin altı ten ve pürüzsüz, gözler yanaklardan koyu, ağız bandı koyu, kutuda fazla leke yok). Eski iki geçiş aynen kalır; yeni geçişin adayı yalnız eski adaylarla örtüşmüyorsa eklenir.

**Tech Stack:** .NET 10, OpenCvSharp4 (yalnız `imgproc` / `core`), xUnit.

**Spec:** `CLAUDE.md` (Bölüm 2.1, 5.4, 5.5, 7.5, 11). Önceki aşama: `docs/superpowers/plans/2026-11-14-asama-7-2-genis-dogrulama.md` (bulgular F5, F7).

## Ön ölçüm (prototip, 2026-11-15)

Açık sette etiketli 119 yüz (portre, grup, goz-kapali); eski bulucu 24'ünü buluyor, 286 karede 11 sahte yüz.

- Ten rengi sorun değil: yüzlerin yalnız 1'i ten kutusunun dışında. Kayıplar ayırmada: bileşen çok geniş 23, doluluk 20, en/boy 19, kenar 5, küçük 4, göz çifti bulunamadı 15.
- Göz çifti önce yaklaşımı (yerel ten parlaklığının %72'sinden koyu leke, doldurulmuş ten içinde) yüzlerin 62'sinde doğru çifti üretiyor. Aşağıdaki doğrulama eşikleriyle eski + yeni: 39/119 yüz (kapalı gözlü yüzlerde 2 → 4/30), yeni sahte yüz +13 (yüzsüz sette +5).
- Aynı ölçümler eski bulucunun 11 sahte yüzünü (F5) gerçek yüzleri kaybetmeden ayıramıyor: 9'unu eleyen kural 24 gerçek yüzün 5'ini de eliyor. F5 bu aşamada çözülmez.

## Global Constraints

- Yapay zekâ / makine öğrenmesi yok; eğitilmiş model, cascade dosyası, otomatik eşik öğrenme (karar ağacı vb.) yok (Bölüm 2.1). Eşikler ölçüm dağılımlarına bakılarak elle seçilir ve sabit olarak koda yazılır.
- Analiz 1024 px karede yapılır (Bölüm 5.1); yeni geçiş ek tam çözünürlüklü çözme yaptırmaz.
- Yeni geçiş ten kutusunu kullanıcı ayarından (`FaceDetectionOptions`) alır; ayar değişince önbellek anahtarı zaten değişir.
- Göz sonucu her zaman "olası"dır ve tek başına eleme sebebi olmaz (Bölüm 5.5); bu aşama bu kuralı değiştirmez.
- Kullanıcının etiketli setindeki (`LabeledShootTests`) hiçbir hedef gerilemez; açık setteki "açık göz kapalı sayılmaz" testi 0 ihlalde kalır.
- Hız: 1000 RAW < 60 sn hedefi (Bölüm 7.5) korunur; kare başına analiz süresi en çok %10 artar.
- Commit mesajları Türkçe, açık yol listesiyle `git add`; `tests/samples/` ve kullanıcı fotoğrafları git'e girmez.

## Review Focus

1. Dokulu, ten renkli yüzeyler (manzara, eski araba boyası, ahşap, kalabalık) çok sayıda koyu leke üretir: sahte yüz ve leke sayısının karesiyle büyüyen eşleştirme süresi → `Skin_coloured_texture_is_not_a_face` ve `Pairing_is_bounded_on_dense_texture` (Task 1).
2. Yeni bulunan yüz, gözü açıkken kapalı sayılmamalı → açık setteki `Closed_eyes_never_flag_open_eyes` 0 ihlalde kalır (Task 2).
3. Eski bulucunun kenar kuralları (yan kenardan taşan, alt kenardan yükselen dekor) ve düşük kırmızılıklı dekor reddi yeni geçişte de geçerli olmalı → mevcut `Skin_blob_cut_by_the_side_edge_is_not_a_face`, `Skin_blob_rising_from_the_bottom_edge_in_the_lower_half_is_not_a_face`, `Low_chroma_decor_with_eye_like_gaps_is_not_a_face` yeşil kalır (Task 1).
4. Sahte yüz yüz keskinliği üzerinden keskin kareyi "bulanık" gösterebilir (F5 türü) → açık setteki `Published_photos_are_rarely_flagged_at_medium` ve `Clean_frames_in_defect_categories_are_not_flagged` bekçileri gerilemez (Task 2).
5. Analiz sürümü değişmezse önbellekteki eski yüz sonuçları kullanılmaya devam eder → `AnalysisVersion.Current` 4 olur (Task 1).

---

### Task 1: Göz çifti önce yüz bulma geçişi

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/EyePairFaceFinder.cs`
- Modify: `src/Ayikla.Imaging/Analysis/FaceRegionFinder.cs` (`Find`: üçüncü geçiş; sınıf özeti)
- Modify: `src/Ayikla.Core/Analysis/AnalysisModels.cs` (`AnalysisVersion.Current = 4`, açıklama satırı)
- Test: `tests/Ayikla.Imaging.Tests/Analysis/EyePairFaceFinderTests.cs` (yeni), `tests/Ayikla.Imaging.Tests/Analysis/FaceRegionFinderTests.cs`

**Interfaces:**
- Produces: `internal sealed class EyePairFaceFinder(FaceDetectionOptions options)` ve `IReadOnlyList<FaceCandidate> Find(Mat bgr)`. `FaceCandidate.Bounds` kare içine kırpılmış yüz kutusu, `LeftEye` / `RightEye` koyu lekelerin sınır kutuları, `Fill` kutudaki ten oranı.
- `FaceRegionFinder.Find` çıktısının türü değişmez; `FrameAnalyzer` ve `EyeStateAnalyzer` dokunulmadan yeni adayları kullanır.

**Algoritma (prototipte ölçülen biçimiyle; sabitler `public const`, Türkçe belge yorumlu):**

1. Ten maskesi: ayardaki kutu + `YMin`, 3×3 açma; 7×7 kapama; kapamanın iç boşlukları doldurulur (dış bölge kenardan taşma dolgusuyla silinir) → `filled`.
2. Yerel ten parlaklığı: `BoxFilter(Y·ten) / BoxFilter(ten)`, pencere `LocalWindow = 61`. Göz adayı = `filled` içinde `Y < DarkRatio (0.72) × yerel ten parlaklığı`.
3. Leke filtreleri (bağlı bileşen): alan ≥ 5, genişlik ≥ 3, genişlik ≥ yükseklik, genişlik ≤ 200, kareye değmiyor. Leke sayısı `MaxBlobs = 600`'ü aşarsa en büyük 600'ü tutulur (eşleştirme sınırı).
4. Çift (x'e göre sıralı, a solda): merkez aralığı `d` ∈ [10, 400]; `|dy| ≤ 0.25·d`; genişlik benzerliği ≥ 0.7; her genişlik ∈ [0.3·d, 0.9·d]; lekeler yatayda örtüşmez.
5. Doğrulama (ey = göz çizgisi, mx = orta):
   - Köprü (iki leke arası, leke yüksekliğinde): açılmış tende oranı ≥ 0.85.
   - Yanaklar (her lekenin altında, ey + 0.35·d'den başlayıp 0.35·d yüksekliğinde): ten oranı ≥ 0.6; parlaklık std / ortalama ≤ 0.25.
   - Karşıtlık: lekelerin ortalama parlaklığı ≤ 0.45 × yanak ortalaması.
   - Alt yüz (mx ± 0.6·d, ey + 0.3·d'den 1.0·d yüksekliğinde): `filled` oranı ≥ 0.9.
   - Ağız bandı (mx ± 0.45·d, ey + 0.75·d'den 0.75·d yüksekliğinde): en koyu satır ortalaması ≤ 0.8 × yanak ortalaması.
   - Leke yoğunluğu: mx ± 1.1·d, ey − 0.4·d'den 1.9·d yüksekliğindeki bölgede genişliği ≥ 0.15·d olan leke sayısı ≤ 10.
6. Yüz kutusu: W = 2.4·d, H = 1.3·W, üst = ey − 0.42·H.
7. Eski bulucunun kuralları yeni kutuya da uygulanır: kırpılmamış kutu sol / sağ kenardan taşıyorsa ret; kutu alt kenardan taşıyor ve üstü karenin alt yarısındaysa ret; kutudaki ten piksellerinin Cr ortancası `CrMin + SkinCrMedianMargin` (parlakta `BrightSkinCrAllowance` gevşemesiyle) altındaysa ret.
8. Örtüşmede (IoU > 0.3) karşıtlığı büyük olan kalır.

`FaceRegionFinder.Find`: eski iki geçişin `Distinct` sonucu + yeni geçişin, hiçbir eski adayla IoU > 0.3 olmayan adayları.

- [ ] **Step 1: Yeni geçişin başarısız testlerini yaz** (`EyePairFaceFinderTests`, `SyntheticFaces.Draw` ile):
  - `Face_merged_with_neck_and_body_is_found`: 1024×768 gri tuval; yüz (400, 150, 180, 230), aynı ten renginde boyun (450, 370, 80, 120) ve gövde (300, 480, 380, 288, alt kenara kadar). Eski bulucu boş döner (en/boy > 1.8); `new FaceRegionFinder().Find` tek aday döner ve kutusu gerçek göz orta noktasını içerir.
  - `Face_on_skin_coloured_wall_is_found`: tuvalin tamamı BGR (110, 140, 190) duvar; yüz (420, 200, 180, 230). Tek aday, göz orta noktasını içerir.
  - `Closed_eyes_face_merged_with_neck_is_found`: ilk testin `EyeState.Closed` sürümü.
  - `Skin_coloured_texture_is_not_a_face`: tuval ten rengi; tohumu 7 olan `Random` ile 400 adet 4–14 px koyu (BGR 40, 50, 70) yatay elips. `Find` boş.
  - `Eye_pair_without_mouth_is_not_a_face`: ten elipsi (400, 200, 200, 260) + iki koyu göz, ağız ve burun yok; boyunla birleşik. `Find` boş.
  - `Pairing_is_bounded_on_dense_texture`: 1024×768 tuvalde tohumu 11 olan 5000 küçük koyu nokta; `Find` 500 ms içinde döner (Stopwatch, Release).
- [ ] **Step 2: Testleri çalıştır, kırmızı olduklarını gör**
  Run: `dotnet test tests/Ayikla.Imaging.Tests -c Release --filter "FullyQualifiedName~EyePairFaceFinderTests"`
  Expected: ilk üç test FAIL (aday yok); son üç PASS olabilir (eski bulucu zaten boş döner). Geçenler yeni geçiş eklenince de geçmeli.
- [ ] **Step 3: `EyePairFaceFinder`'ı yaz, `FaceRegionFinder.Find`'a bağla, `AnalysisVersion.Current = 4` yap** (açıklama: "4: göz çifti önce yüz bulma, boyun / arka plan ile birleşen yüzler (Aşama 8)").
- [ ] **Step 4: Yeni testleri ve tüm yüz testlerini çalıştır**
  Run: `dotnet test tests/Ayikla.Imaging.Tests -c Release --filter "FullyQualifiedName~EyePairFaceFinderTests|FullyQualifiedName~FaceRegionFinderTests|FullyQualifiedName~EyeStateAnalyzerTests|FullyQualifiedName~FrameAnalyzerTests"`
  Expected: PASS. Tek bilinen çakışma `Component_wider_than_60_percent_is_rejected`: tuvalin %62'si genişliğinde, gözlü ve ağızlı çizilmiş yüz yeni geçişte gerçek bir yakın plan yüzdür (açık setteki "çok geniş" kayıplarının çoğu tam olarak böyle yakın planlar). Bu test, bileşen geçişinin genişlik kuralını sınayacak biçimde değiştirilir: aynı genişlikte ten renkli **duvar**, üzerinde iki koyu göz lekesi, ağız ve burun yok → boş. Değişiklik ledger'a Ruling olarak yazılır.
- [ ] **Step 5: Commit**
  ```
  git add src/Ayikla.Imaging/Analysis/EyePairFaceFinder.cs src/Ayikla.Imaging/Analysis/FaceRegionFinder.cs src/Ayikla.Core/Analysis/AnalysisModels.cs tests/Ayikla.Imaging.Tests/Analysis/EyePairFaceFinderTests.cs tests/Ayikla.Imaging.Tests/Analysis/FaceRegionFinderTests.cs
  git commit -m "feat: göz çifti önce yüz bulma (boyun / arka planla birleşen yüzler, F7)"
  ```

### Task 2: Açık sette ve gerçek çekimde ölçüm, bekçiler, hız

**Files:**
- Modify: `tests/Ayikla.Imaging.Tests/Samples/OpenShootTests.cs`
- Modify: `tests/Ayikla.Imaging.Tests/Samples/DegradationCurveTests.cs` (yalnız F5 atlama metni, ölçülen sahte yüz sayısı güncellenirse)

**Interfaces:**
- Consumes: Task 1'in `FaceRegionFinder` davranışı; `OpenShoot`, `LabeledShoot` ölçüm altyapısı (değişmez).

- [ ] **Step 1: Yüz bulma bekçisini ölç**: `Faces_are_found_across_people` Task 1 sonrası çalıştırılır, mesajdaki yüz bulunan kare sayısı okunur. Kabul: eski değerden (12 kare) en az %50 fazla (≥ 18 kare); altındaysa Task 1'e dönülür.
- [ ] **Step 2: Açık setin tamamını çalıştır**
  Run: `dotnet test tests/Ayikla.Imaging.Tests -c Release --filter "FullyQualifiedName~OpenShootTests"`
  Expected: PASS. Özellikle: `Faceless_sets_have_few_false_faces` (≤ %10), `Closed_eyes_never_flag_open_eyes` (0), `Published_photos_are_rarely_flagged_at_medium` (≤ 14), `Clean_frames_in_defect_categories_are_not_flagged` (≤ 4), `Real_defects_are_caught` (gerilemez). Biri kırmızıysa eşik değil, yeni geçişin doğrulaması sıkılaştırılır (Task 1 sabitleri) ve sonuç ledger'a yazılır.
- [ ] **Step 3: Ölçülen yeni değerleri bekçilere sabitle**: yüz bulunan kare sayısı, sahte yüz sayısı (rapordan), kapalı göz yakalanan sayısı açık raporda (`acik-rapor.md`). Bekçi alt / üst sınırları ölçülen değerlere çekilir; yorumlarda "ölçülen X, hedef %60" biçimi korunur.
- [ ] **Step 4: Kullanıcının etiketli çekimi ve tüm çözüm**
  Run: `dotnet test Ayikla.sln -c Release`
  Expected: tüm projeler yeşil; `LabeledShootTests` hiçbir hedefi geriletmez.
- [ ] **Step 5: Hız**: Task 1'den önceki ve sonraki commit'te açık setin 286 karesinin analiz süresi (`OpenShoot` yüklemesi, aynı makine, Release, 3 çalıştırmanın ortancası) ölçülür; artış ≤ %10. Ölçüm ledger'a ve son rapora yazılır.
- [ ] **Step 6: Commit**
  ```
  git add tests/Ayikla.Imaging.Tests/Samples/OpenShootTests.cs tests/Ayikla.Imaging.Tests/Samples/DegradationCurveTests.cs
  git commit -m "test: Aşama 8 yüz bulma ölçümleri bekçilere sabitlendi"
  ```
