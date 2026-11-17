# Aşama 10: Gerçek Düğün Karelerinde Yüz Bulma — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Kullanıcının sorunlu düğün karelerinde yüzü bulmak. Göz kapalı tespiti ve yüz odağı bu kareler için yüze bağlı olduğundan hedef, bulunan yüzlerde gözü yeniden ölçmektir.

**Architecture:**
- **Doğruluk verisi (bekçi):** Yeni klasördeki yeterince büyük yüzlerin iki göz konumu ve göz durumu (açık / kapalı) elle işaretlenir. Klasör yoksa atlanan bekçi testleri kurulur.
- **Düzeltme yöntemi:** Göz çifti geçişi (`EyePairFaceFinder`) gerçek göz çiftini hangi denetimde eliyor? Bu, işaretli gözlerle ölçülür. Kayıp yüzlerin çoğunu açıklayan denetimler gevşetilir ya da düzeltilir.
- **Sahte yüz sınırı:** Mevcut açık set ve etiketli çekim bekçileri sahte yüzü sınırlar.

**Tech Stack:** .NET 10, OpenCvSharp4 (yalnız `imgproc` / `core`), xUnit.

**Spec:** `CLAUDE.md` Bölüm 2.1, 5.4, 5.5, 7.5. Önceki aşamalar: `docs/superpowers/plans/2026-11-15-asama-8-yuz-bulma.md`, `docs/superpowers/plans/2026-11-16-asama-9-goz-kapali.md`.

## Ön ölçüm (2026-11-17)

**Veri:** Kullanıcının `foto ayıklama uyulaması için fotoğraflar/` klasörü.
- 52 JPEG, işaretsiz; kullanıcıya göre çoğu sorunlu.
- 6000×4000 civarı kareler, farklı düğünlerden.
- Kullanıcı kararları: öncelik yüz bulma; ışık parlaması (flare) kategorisi yok. DSC07340'ın parlaklığı kabul edilebilir, sorunu gelinin gözleri.

**Yüz bulma sonucu:** Kişi görünen kareler elle işaretlendi (yüz merkezi, 69 yüz). Bunların yalnız 6'sı bulunuyor.

**Ten aralığı:** 69 yüzün 52'sinde yüz merkezi ten kutusunun içinde. Renkli ışık yüzü kutudan çıkarmıyor. Kutu dışında kalan 4 yüz kırmızı / turuncu sahne ışığında.

**Bileşen geçişi neden düşüyor (yüzün ten bileşeni):**

| Sebep | Yüz | Açıklama |
|---|---|---|
| Geniş | 22 | Sıcak ışıkta krem duvar, beyaz gelinlik ve dekor ten sayılıyor; DSC01509'da karenin %75'i ten. |
| Küçük | 14 | Çoğu 09451–09459 serisi, yüz ~36 px. |
| Yassı / doluluk / uzun / kenar | 22 | Yüz boyna, omuza, saça ya da ele bağlı. |
| Ten yok | 4 | Kırmızı / turuncu sahne ışığı. |
| Şekil geçiyor | 7 | Ama göz boşluğu yok. |

**Göz çifti geçişi:**
- Yüzlerin büyütülmüş görüntüsünde göz adayları (yerel tenden koyu, doldurulmuş ten içinde) gözleri açıkça içeriyor. Örneğin DSC01509'da damadın iki gözü düzgün halka olarak görünüyor.
- Yüz merkezine yakın çiftler çoğunlukla geometri denetimlerinde düşüyor: eğiklik, genişlik benzerliği, dar leke. Bunların bir kısmı rastgele çiftler.
- Gerçek çiftin hangi denetimde düştüğü göz konumu işaretlenmeden kesin değil. Task 2 bunu ölçer.

**Yüz boyutu:** Analiz karesinde (1024 px) çoğu yüz 80–150 px. Göz analizi sınırı 60 px.

## Global Constraints

- Yapay zekâ / makine öğrenmesi yok, eğitilmiş model yok (Bölüm 2.1); eşikler ölçüm dağılımlarından elle seçilir.
- Göz sonucu her zaman "olası"dır, tek başına eleme sebebi olmaz (Bölüm 5.5).
- Sahte yüz sınırları:
  - açık set `False_faces_stay_bounded` ≤ 17;
  - etiketli çekim `Face_targets` sahte yüz 0, bulunan yüz ≥ 21;
  - diğer `LabeledShootTests` / `OpenShootTests` hedefleri gerilemez.
- Açık göz kapalı sayılmaz: `Closed_eyes_never_flag_open_eyes` ve `Only_closed_or_squinting_frames_are_flagged_closed` 0 ihlalde kalır.
- Hız: 1000 dosya, `--analyze 7` < 60 sn (Bölüm 7.5; Aşama 9 sonrası 56,1 sn).
- Yeni klasör git'e girmez (`.gitignore`). Commit mesajları Türkçe, `git add` açık yol listesiyle. `Tmp*` dosyaları commit edilmez.
- Yüz bulma ya da göz ölçüsü değişirse `AnalysisVersion.Current` artar (önbellek).

## Review Focus

1. Gevşetilen göz çifti denetimleri kalabalık, dekor, ışık zinciri ya da çiçek dokusunda sahte yüz üretir; sahte yüzde göz analizi açık gözü "kapalı" ölçebilir. Açık set / etiketli çekim sahte yüz bekçileri ve düğün setindeki sahte aday sayısı bekçisi (Task 2) kapsar.
2. Daha çok leke ve çift denenince analiz yavaşlar; 1000 kare hız ölçümü (Task 4).
3. Önbellekte eski yüz sonuçları kalır; `AnalysisVersion.Current = 6` (Task 2).
4. Yarı profil ya da eğik yüz göz çiftinden bulunur; göz bulucu yanlış yeri ölçer ve açık göz kapalı işaretlenir. Düğün setinde açık işaretli yüzlerin kapalı işaretlenmemesi bekçisi (Task 3).
5. Bileşen geçişi değişirse yüz keskinliği de değişir ve bulanık / net kararları kayar. Etiketli çekimin bulanıklık hedefleri ve `DegradationCurveTests` kapsar (her task'ın sonunda tam paket).

---

### Task 1: Düğün seti doğruluk verisi ve bekçi düzeni

**Files:**
- Modify: `.gitignore` (klasör satırı)
- Create: `tests/Ayikla.Imaging.Tests/Samples/WeddingShoot.cs`
- Create: `tests/Ayikla.Imaging.Tests/Samples/WeddingShootTests.cs`
- Modify: `src/Ayikla.Imaging/Analysis/EyeLocator.cs:306` (OCVS003 uyarısı)

**Interfaces:**
- Produces:
  - `public enum EyeMark { Open, Closed, Unsure }`
  - `public sealed record MarkedFace(Point2d LeftEye, Point2d RightEye, EyeMark Eyes)`: koordinatlar EXIF yönüyle düzeltilmiş karenin genişlik / yükseklik oranı (0–1).
  - `public static class WeddingShoot`:
    - `string Directory`: `RepositoryRoot/foto ayıklama uyulaması için fotoğraflar`
    - `bool Available`
    - `IReadOnlyDictionary<string, MarkedFace[]> Faces`
    - `WeddingReport Evaluate(CullSettings settings)`
  - `public sealed record WeddingReport(int Marked, int Found, int UnmatchedCandidates, IReadOnlyList<WeddingFaceRow> Rows)`
  - `public sealed record WeddingFaceRow(string File, MarkedFace Face, bool Found, double? Openness, IReadOnlyList<CullReason> Reasons)`
  - `WeddingShootFactAttribute`: klasör yoksa Skip.

Kurallar:
- Bir işaretli yüz, sınır kutusu iki işaretli gözü de içeren bir aday varsa "bulundu" sayılır.
- `UnmatchedCandidates` hiçbir işaretli gözü içermeyen adayların sayısıdır.
- Analiz `LabeledShoot.AnalyzeAll` ile aynı yoldan yapılır: `JpegFilePreviewExtractor`, `MetadataReader`, `FrameAnalyzer.CreateDefault()`; `Lazy`, `Parallel.For`.

- [ ] **Step 1: Gözleri işaretle.** Kapsam:
  - Analiz karesinde yaklaşık en az 60 px genişliğinde ve iki gözü görünen her yüz.
  - Yarı profilde iki göz görünüyorsa dahil; tam profil ve arkası dönük dahil değil.
  - Durumu belirsiz gözler (aşağı bakan, kısık) `Unsure` işaretlenir. Bu yüzler bulma hedefine girer, göz bekçilerine girmez.

  Yöntem: yüz kesitlerinin kılavuzlu büyütmesi (scratchpad betiği). Sayı ve listeyi ledger'a yaz.

- [ ] **Step 2: Bekçi testlerini yaz.**

```csharp
[WeddingShootFact]
public void Baseline_is_measured()          // Task 1'de bugünkü durumu sabitler; Task 2 yükseltir
{
    var report = WeddingShoot.Evaluate(CullSettings.Default);
    Assert.True(report.Marked >= 30, $"işaretli {report.Marked}");
    Assert.True(report.Found >= 1, $"bulunan {report.Found} / {report.Marked}");
}
```

  `Parse`-benzeri birim testi yoktur; işaretlerin geçerliliği için ayrıca şu test yazılır: `Marks_are_inside_the_frame_and_left_of_right`. Her işaret için 0 < x, y < 1 ve `LeftEye.X < RightEye.X`.

- [ ] **Step 3: Çalıştır.** Ölçülen `Marked` / `Found` / `UnmatchedCandidates` değerlerini ledger'a yaz.

  Run: `dotnet test tests/Ayikla.Imaging.Tests -c Release --filter "FullyQualifiedName~WeddingShootTests"`
  Expected: PASS (2/2)

- [ ] **Step 4: OCVS003 uyarısını gider.** `EyeLocator.cs:306` döngüde `Mat.Col()` çağırıyor. Sütun yükseklikleri tek geçişte hesaplanır: `Cv2.Reduce(mask, …, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S)` ile sütun toplamları alınır, 255'e bölünür. Davranış aynı kalır; `EyeStateAnalyzerTests` değişmeden geçer.

  Run: `dotnet build -c Release` → Expected: `0 Uyarı`.

- [ ] **Step 5: Commit**

```bash
git add .gitignore tests/Ayikla.Imaging.Tests/Samples/WeddingShoot.cs tests/Ayikla.Imaging.Tests/Samples/WeddingShootTests.cs src/Ayikla.Imaging/Analysis/EyeLocator.cs
git commit -m "test: düğün seti göz işaretleri ve bekçi düzeni (Aşama 10)"
```

### Task 2: Gerçek göz çiftini eleyen denetimleri düzelt

**Files:**
- Modify: `src/Ayikla.Imaging/Analysis/EyePairFaceFinder.cs` (ölçüme göre `FaceRegionFinder.cs` da)
- Modify: `src/Ayikla.Core/Analysis/AnalysisModels.cs` (`AnalysisVersion.Current = 6`, açıklama "6: düğün setinde göz çifti denetimleri (Aşama 10)")
- Modify: `tests/Ayikla.Core.Tests/Analysis/FaceModelsTests.cs` (sürüm 6)
- Test: `tests/Ayikla.Imaging.Tests/Samples/WeddingShootTests.cs`, `tests/Ayikla.Imaging.Tests/Analysis/EyePairFaceFinderTests.cs`

**Interfaces:**
- Consumes: `WeddingShoot.Evaluate`, `MarkedFace` (Task 1)
- Produces: `FaceRegionFinder.Find` imzası değişmez.

- [ ] **Step 1: Teşhis (commit edilmez).**
  - `EyePairFaceFinder`'ın ölçüm kopyasını `tests/.../Samples/Tmp*` altına çıkar.
  - Her işaretli yüz için "gerçek çift" şudur: merkezleri işaretli gözlere `0.25·d` yakın iki leke (`d` işaretli göz aralığı).
  - Sırayla yaz:
    1. leke var mı ve hangi leke filtresi düşürdü;
    2. çift geometri denetimlerinden hangisi düşürdü;
    3. `Verify` içinde hangi denetim düşürdü.
  - Denetim başına kayıp yüz sayısını ledger'a yaz.

- [ ] **Step 2: Hedef testi yaz (kırmızı).**

```csharp
[WeddingShootFact]
public void Marked_faces_are_found()
{
    var report = WeddingShoot.Evaluate(CullSettings.Default);
    Assert.True(report.Found >= report.Marked / 2, $"bulunan {report.Found} / {report.Marked}");
    Assert.True(report.UnmatchedCandidates <= UnmatchedLimit, $"eşleşmeyen aday {report.UnmatchedCandidates}");
}
```

  `UnmatchedLimit` = Task 1'de ölçülen değer + düğün setindeki gerçek ama işaretlenmemiş yüz sayısı (küçük / profil). Bu yüzler Task 1 Step 1'de ayrıca sayılıp ledger'a yazılır.

  `Baseline_is_measured` bu testle değiştirilir.

- [ ] **Step 3: Çalıştır.** Expected: FAIL (`bulunan 6 / N` civarı).

- [ ] **Step 4: Düzelt.** Step 1'de en çok yüz kaybettiren denetimden başla; her değişiklikten sonra şu üç bekçiyi çalıştır:
  - `WeddingShootTests`
  - `OpenShootTests.False_faces_stay_bounded`
  - `LabeledShootTests.Face_targets`

  Her değişiklik bir sentetik testle sabitlenir: `EyePairFaceFinderTests` içinde, değişen denetimin kabul ettiği gerçek durumu taklit eden çizim. Örneğin halka biçimli açık göz, kirpik çizgisi kapalı göz ya da ten renkli arka planla birleşmiş yüz.

  Her eşik değişikliği ledger'a `Ruling:` olarak yazılır: ölçülen dağılım ve bedeli. Hedef (yarısı) sahte yüz bekçilerini bozmadan tutmuyorsa:
  - ulaşılan en iyi değer sabitlenir;
  - hedef ledger'da `Ruling:` ile düşürülür;
  - kalan kayıp sebepler yüz sayısıyla raporlanır.

- [ ] **Step 5: `AnalysisVersion.Current = 6`.** `FaceModelsTests` sürüm testini 6'ya çek: önce kırmızı, sonra yeşil.

- [ ] **Step 6: Tam paket.**

  Run: `dotnet test -c Release`
  Expected: tümü geçer.

- [ ] **Step 7: Commit**

```bash
git add src/Ayikla.Imaging/Analysis/EyePairFaceFinder.cs src/Ayikla.Core/Analysis/AnalysisModels.cs tests/Ayikla.Core.Tests/Analysis/FaceModelsTests.cs tests/Ayikla.Imaging.Tests/Analysis/EyePairFaceFinderTests.cs tests/Ayikla.Imaging.Tests/Samples/WeddingShootTests.cs
git commit -m "feat: düğün karelerinde göz çifti ile yüz bulma (Aşama 10)"
```

  `FaceRegionFinder.cs` değiştiyse o da listeye eklenir.

### Task 3: Bulunan yüzlerde göz durumu

**Files:**
- Test: `tests/Ayikla.Imaging.Tests/Samples/WeddingShootTests.cs`
- Modify (ölçüm gerektirirse): `src/Ayikla.Imaging/Analysis/EyeLocator.cs`, `src/Ayikla.Imaging/Analysis/EyeStateAnalyzer.cs`

**Interfaces:**
- Consumes: `WeddingReport.Rows` (`Found`, `Openness`, `Reasons`), `EyeMark` (Task 1)

- [ ] **Step 1: Bekçileri yaz.**

```csharp
[WeddingShootFact]
public void Open_marked_faces_are_not_flagged_closed()
{
    var report = WeddingShoot.Evaluate(LabeledShoot.High);
    var wrong = report.Rows.Where(r => r.Face.Eyes == EyeMark.Open && r.Reasons.Contains(CullReason.ClosedEyes)
        && !report.Rows.Any(o => o.File == r.File && o.Face.Eyes == EyeMark.Closed)).ToList();
    Assert.Empty(wrong);
}

[WeddingShootFact]
public void Closed_marked_faces_score_below_open_marked_faces()
{
    var report = WeddingShoot.Evaluate(CullSettings.Default);
    var open = report.Rows.Where(r => r.Face.Eyes == EyeMark.Open && r.Openness is not null).Select(r => r.Openness!.Value).ToList();
    var closed = report.Rows.Where(r => r.Face.Eyes == EyeMark.Closed && r.Openness is not null).Select(r => r.Openness!.Value).ToList();
    Assert.NotEmpty(closed);
    Assert.True(closed.Average() < 0.5 * Median(open), $"kapalı ort. {closed.Average():F2}, açık medyan {Median(open):F2}");
}
```

  Bulgu kare düzeyindedir: başka yüzü kapalı işaretli bir karedeki "kapalı" bulgusu açık yüze yazılmaz.

- [ ] **Step 2: Çalıştır.** Sonucu, kapalı ve açık açıklık dağılımlarıyla ledger'a yaz.
  - Geçerse Step 4'e geç.
  - Düşerse Step 3'e geç.

- [ ] **Step 3: Düzelt.** Ölçüme göre yalnız yanlış ölçülen yüzlerin sebebini düzelt: göz bulucunun yanlış çifti seçmesi, kesit ya da ölçek. Her değişiklik bir sentetik testle sabitlenir. Etiketli çekim ve açık set göz bekçileri 0 ihlalde kalır. Açık sette yakalanan kapalı göz sayısı ≥ 1 kalır.

- [ ] **Step 4: Tam paket ve commit.**

  Run: `dotnet test -c Release` → Expected: tümü geçer.

```bash
git add tests/Ayikla.Imaging.Tests/Samples/WeddingShootTests.cs [değişen kaynaklar]
git commit -m "test: düğün setinde göz durumu bekçileri (Aşama 10)"
```

### Task 4: Hız ve kapanış ölçümü

**Files:**
- Değişiklik beklenmez; hız aşılırsa `src/Ayikla.Imaging/Analysis/EyePairFaceFinder.cs`.

- [ ] **Step 1: Hız.** 1000 kullanıcı JPEG'i hard link (Aşama 8/9 yöntemi) üzerinde `--analyze 7`.
  - Expected: < 60 sn. Değeri ledger'a yaz.
  - Aşılırsa en pahalı adım ölçülür, eşdeğer daha hızlı yol seçilir ve yeniden ölçülür.

- [ ] **Step 2: Kapanış raporu.** Bu aşamada önce ve sonra yan yana ledger'a yazılır:
  - düğün seti: bulunan / işaretli yüz, yakalanan kapalı göz, sahte aday;
  - açık set: sahte yüz;
  - etiketli çekim: bulunan yüz.

- [ ] **Step 3: Tam paket.** `dotnet test -c Release`; değişiklik yoksa commit yok.
