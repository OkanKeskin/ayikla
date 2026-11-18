# Aşama 15: Açılış Seçenekleri ve Önemli Kişilere Odaklanma — Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Uygulama açılınca iki iş akışı sunulur:

1. **Fotoğrafları yükle ve ayıkla:** bugünkü akış.
2. **Önemli kişileri seç ve onlara odaklan:**
   - Yüklenen fotoğraflardaki yüzlerden kullanıcı önemli kişileri seçer (ör. gelin ve damat) ve isteğe bağlı olarak adlandırır.
   - Göz kapalı kontrolü yalnız bu kişilere bakar; diğer kişilere bakılmaz.
   - Seçenekler genişletilebilir bir listedir; yeni iş akışı eklemek tek bir kayıt eklemektir.

**Architecture:**

- **Görünüm imzası (Imaging).** Kişiyi karelerde tanımak için eğitilmiş model yoktur (Bölüm 2.1). Her yüz için 1024 px analiz karesinde kural tabanlı bir görünüm imzası hesaplanır:
  - kıyafet bölgesinin (yüzün altı) HS histogramı;
  - saç bölgesinin (yüzün üstü) HS histogramı;
  - ten rengi (Cr, Cb ortalaması).
- **Eşleme (Core).** Kişi eşleme imzalar arasındaki histogram uzaklığıdır. Seçim değişince yeniden analiz yapılmaz, yalnız eşik motoru yeniden çalışır (Bölüm 6.7).
- **Kişi seçimi ekranı (App).**
  - Yüzler görünümlerine göre kümelenir; her kümeden en büyük yüz, önizlemeden kesilerek gösterilir.

**Tech Stack:** .NET 10, Avalonia 11.3, CommunityToolkit.Mvvm, OpenCvSharp4 (yalnız imgproc / core), xUnit.

**Spec:** `CLAUDE.md` Bölüm 2, 5.4, 5.5, 5.6, 6.7, 9. Kullanıcı isteği (2026-11-19): "ikinci seçenekte yüklenen fotolarda önemli olan kişileri seçip onlara odaklanacak, başka kişilere odaklanmayacak; seçenekler geliştirilebilir olsun".

## Benim eklediklerim (kullanıcı "sen de üstüne birkaç şey ekle" dedi)

1. **Kişiye ad verme.** Bulgu "soldan 2. kişi" yerine "Gelin: göz kapalı (olası)" der.
2. **Önerilen kare.** Seride önerilen kare, önemli kişilerin gözü açık olan kare olur. Diğer kişilerin gözü hesaba katılmaz.
3. **Büyük önizleme.** Space ile yakınlaştırma en büyük yüze değil, önemli kişinin yüzüne gider.
4. **Kişi filtresi.** Sol panelde "Önemli kişiler görünen kareler" filtresi bulunur.
5. **Kalıcılık.** Son seçilen iş akışı ayarlarda saklanır. Üst çubuktan iş akışı değiştirilebilir.

## Global Constraints

- Yapay zekâ / makine öğrenmesi yok, eğitilmiş model yok; yüz tanıma yok. Eşleme renk histogramıyla yapılır ve sonuç "olası eşleşme"dir (Bölüm 2.1).
- Göz sonucu her zaman "olası"dır, tek başına eleme sebebi olmaz (Bölüm 5.5).
- Seçim ya da ad değişince yeniden analiz yapılmaz, sonuç < 100 ms güncellenir (Bölüm 6.7).
- İmza analiz sırasında hesaplanır ve önbellekte saklanır. `AnalysisVersion.Current` 9 olur.
- Hız: 1000 kare < 60 sn (Bölüm 7.5). İmza 1024 px karede hesaplanır ve ek tam çözme gerektirmez.
- Kişi seçimi ekranındaki yüz kesitleri önizlemeden yalnız gösterilecek yüzler için çıkarılır.
- Önemli kişi seçilmemişse davranış bugünküyle aynıdır.
- Commit mesajları Türkçe, `git add` açık yol listesiyle. Kullanıcı fotoğrafları commit edilmez.

## Review Focus

1. **Yanlış eşleşme.**
   - Benzer giyinmiş misafir önemli kişi sanılabilir: göz bulgusu yanlış kişiye yazılır.
   - Önemli kişi eşleşmeyebilir: kapalı gözü kaçar.
   - Eşik iki yönde de sentetik testle sınanır (Task 2).
2. **Kıyafet bölgesi kareden taşar** (yakın plan, kadrajın altı). İmza saç ve ten bölgesiyle sınırlı kalır, hata vermez (Task 1).
3. **Önbellekteki eski analizlerde imza yok.** Sürüm artışı yeniden analizi zorlar. İmzası olmayan yüz önemli sayılmaz ve hata vermez (Task 1, Task 2).
4. **Kişi seçimi ekranında yüz yoksa** (manzara seti) ekran bunu söyler ve kullanıcı bugünkü akışa devam edebilir (Task 4).
5. **İş akışı değiştirme analiz sürerken yapılırsa** analiz bozulmaz. Seçim analiz bitince uygulanır (Task 3).

---

### Task 1: Yüz görünüm imzası

**Files:**
- Create: `src/Ayikla.Imaging/Analysis/AppearanceSignature.cs`
- Modify:
  - `src/Ayikla.Core/Analysis/FaceModels.cs` (`FaceAnalysis` + `Appearance`)
  - `src/Ayikla.Imaging/Analysis/FrameAnalyzer.cs`
  - `src/Ayikla.Infrastructure/Caching/FaceJson.cs`
  - `src/Ayikla.Core/Analysis/AnalysisModels.cs` (sürüm 9)
- Test:
  - `tests/Ayikla.Imaging.Tests/Analysis/AppearanceSignatureTests.cs`
  - `tests/Ayikla.Infrastructure.Tests` içinde FaceJson gidiş-dönüş testi

**Interfaces:**
- Produces: `public sealed record FaceAppearance(float[] Clothing, float[] Hair, double SkinCr, double SkinCb)`. Histogramlar 8 (H) × 4 (S) = 32 kutu, L1 normalize; bölge kareden tamamen taşarsa boş dizi.
- Produces: `FaceAnalysis(Rect Bounds, EyeResult? Eyes, FaceAppearance? Appearance = null)`.
- Produces: `public static FaceAppearance AppearanceSignature.Compute(Mat bgr, Rect face)`. Bölgeler:
  - kıyafet: yüzün altı, 2·genişlik × 1,5·yükseklik;
  - saç: yüzün üstü, 1,2·genişlik × 0,4·yükseklik;
  - ten: yüzün orta yarısında, ten maskesindeki piksellerin Cr/Cb ortalaması.

- [ ] **Testler:**
  - `Same_person_in_two_frames_has_close_signatures`: aynı sentetik kişi (beyaz gelinlik, siyah saç) farklı konumda ve ölçekte.
  - `Bride_and_groom_signatures_differ`: beyaz kıyafete karşı siyah takım.
  - `Clothing_outside_the_frame_gives_empty_histogram`
  - FaceJson gidiş-dönüşü.
- [ ] Kırmızıyı gör, uygula, yeşil. `FrameAnalyzer` her yüz için imzayı 1024 px karede hesaplar. Sürüm 9.
- [ ] Commit.

### Task 2: Kişi eşleme ve göz kurallarında odak

**Files:**
- Create: `src/Ayikla.Core/Review/People.cs`
- Modify:
  - `src/Ayikla.Core/Review/PhotoMetrics.cs` (`FaceMetrics` + `Appearance`, `PersonName`)
  - `src/Ayikla.Core/Review/CullSettings.cs` (`Focus`)
  - `src/Ayikla.Core/Review/EyeRules.cs`
  - `src/Ayikla.Core/Review/BurstGrouper.cs` (önerilen kare)
- Test: `tests/Ayikla.Core.Tests/Review/PeopleTests.cs`, `EyeRulesTests.cs`

**Interfaces:**
- Produces: `public sealed record ImportantPerson(string Name, FaceAppearance Reference)`.
- Produces: `CullSettings.Focus : IReadOnlyList<ImportantPerson>` (varsayılan boş = bugünkü davranış).
- Produces: `public static class People`:
  - `double Distance(FaceAppearance a, FaceAppearance b)`: Bhattacharyya; kıyafet 0,5, saç 0,3, ten 0,2 ağırlık; boş bölge ağırlıktan düşer.
  - `ImportantPerson? Match(FaceAppearance? face, IReadOnlyList<ImportantPerson> people)`: en yakın kişi, `Distance < MatchDistance`.
  - `IReadOnlyList<IReadOnlyList<int>> Cluster(IReadOnlyList<FaceAppearance> faces)`: açgözlü, `MatchDistance` ile kümeleme.
- Kural: `Focus` boş değilse `EyeRules` yalnız eşleşen yüzlere bakar. Bulgu adı kişinin adıdır (ad boşsa "önemli kişi N").
- Kural: `Focus` boş değilse önerilen kare yalnız eşleşen yüzlerin gözüyle seçilir.

- [ ] **Testler:**
  - `Unimportant_closed_eyes_are_ignored_when_people_are_chosen`
  - `Important_closed_eyes_are_named`
  - `No_focus_keeps_todays_behaviour`
  - `Burst_recommendation_follows_important_eyes`
  - `Face_without_appearance_is_never_important`
  - Eşleme mesafesi iki yönde: aynı kişi < eşik, farklı kıyafet > eşik.
- [ ] Kırmızıyı gör, uygula, yeşil, commit.

### Task 3: Açılış ekranı ve genişletilebilir iş akışları

**Files:**
- Create:
  - `src/Ayikla.App/ViewModels/StartViewModel.cs`
  - `src/Ayikla.App/Views/StartView.axaml(.cs)`
  - `src/Ayikla.App/ViewModels/Workflows.cs`
- Modify: `MainWindow.axaml`, `MainWindowViewModel.cs`, `src/Ayikla.Infrastructure/Settings/AppSettings.cs` (`Workflow`)
- Test: `tests/Ayikla.App.Tests/StartViewModelTests.cs`

**Interfaces:**
- Produces: `public sealed record WorkflowOption(string Id, string Title, string Description, string Icon)`.
- Produces: `public static IReadOnlyList<WorkflowOption> Workflows.All`. Kimlikler `"ayikla"` ve `"kisiler"`; yeni seçenek = yeni kayıt.
- Produces: `MainWindowViewModel.Workflow` (string; `"ayikla"` varsayılan).
- Produces: `MainWindowViewModel.ShowStart` (`!HasItems` iken açılış kartları gösterilir, sürükle-bırak alanı kartların altında kalır).
- Produces: `MainWindowViewModel.ChooseWorkflowCommand`.

Kartlar klavyeyle seçilebilir (1 / 2). Seçim ayarlarda saklanır. Üst çubukta iş akışı adı tıklanınca açılış ekranına dönülür; yüklü klasör varsa onay istenir.

- [ ] **Testler:**
  - `Start_shows_both_workflows`
  - `Choosing_a_workflow_is_saved`
  - `Default_workflow_is_cull`
- [ ] Kırmızıyı gör, uygula, yeşil, commit.

### Task 4: Kişi seçimi ekranı

**Files:**
- Create:
  - `src/Ayikla.App/ViewModels/PeopleViewModel.cs`
  - `src/Ayikla.App/Views/PeopleView.axaml(.cs)`
  - `src/Ayikla.App/Services/FaceCropService.cs`
- Modify: `MainWindowViewModel.cs`, `ReviewViewModel.cs` (Focus'u CullSettings'e geçirir)
- Test: `tests/Ayikla.App.Tests/PeopleViewModelTests.cs`

**Interfaces:**
- Consumes: `People.Cluster`, `ImportantPerson`, `FaceAnalysis.Appearance` (Task 1–2).
- Produces: `PeopleViewModel`:
  - `Candidates` (küme başına: `Bitmap? Crop`, `int Count`, `bool IsSelected`, `string Name`);
  - `ContinueCommand`;
  - `SkipCommand`.
- Produces: `IFaceCropService.CropAsync(PhotoItem, Rect bounds1024, int size, CancellationToken) : Task<Bitmap?>`. Kesit `IPreviewLoader`'dan alınır.

Akış:
1. "kisiler" iş akışında analiz bitince kişi seçimi ekranı açılır.
2. Kümeler en sık görünenden başlayarak, en çok 24 tane listelenir.
3. Kullanıcı kart tıklayarak seçer ve adını yazar (öneriler: "Gelin", "Damat").
4. "Devam" ile seçim `CullSettings.Focus` olur.

Yüz yoksa ekran "Bu fotoğraflarda yüz bulunamadı" der ve "Devam" bugünkü akışa geçer. Seçim sonradan üst çubuktaki "Kişiler" düğmesiyle değiştirilebilir.

- [ ] **Testler:**
  - `Clusters_are_listed_by_frequency`
  - `Continue_sets_focus_with_names`
  - `No_faces_offers_to_continue`
  - `Changing_selection_reevaluates_without_reanalysis`
- [ ] Kırmızıyı gör, uygula, yeşil, commit.

### Task 5: Odaklı inceleme ayrıntıları

**Files:** `LoupeMath.cs`, `LoupeViewModel.cs`, `FilterPanel` / `ReviewViewModel` (kişi filtresi), `ReviewViewModel.cs` (bilgi metni).

- [ ] **Yakınlaştırma:** Space, odak varsa önemli kişinin yüzüne gider (`LoupeMath.FocusPoint(frame, isImportant)`).
- [ ] **Filtre:** Sol panelde "Önemli kişiler" filtresi; eşleşen yüzü olan kareler.
- [ ] **Bilgi metni:** "Kişi eşleme kıyafet / saç / ten rengine göre yapılır; benzer giyinmiş kişiler karışabilir (olası)."
- [ ] **Testler:**
  - `Loupe_focuses_on_the_important_face`
  - `Important_people_filter_lists_matching_frames`
- [ ] Tam paket, uygulamayı çalıştırıp ekran görüntüsüyle kontrol, commit.
