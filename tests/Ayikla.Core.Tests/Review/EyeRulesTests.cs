using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class EyeRulesTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);
    private readonly ThresholdEngine _engine = new();

    private static CullSettings Eyes(Sensitivity sensitivity, bool similar = false, bool eyesEnabled = true) =>
        CullSettings.Default with { ClosedEyes = new CategorySettings(eyesEnabled, sensitivity), SimilarEnabled = similar };

    private static FaceMetrics Face(double? openness, double cx = 0.3, double cy = 0.4, double width = 0.2) => new(cx, cy, width, openness);

    /// <summary>Seri karesi: 0,5 sn arayla, aynı dHash; yüzler verilir.</summary>
    private static PhotoMetrics Frame(int i, double sharpness = 500, bool timed = true, params FaceMetrics[] faces) =>
        new($"f{i:D5}.NEF", timed ? Start.AddSeconds(i * 0.5) : null, sharpness, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, 0xABCDUL, faces);

    private static Finding? EyeFinding(ThresholdResult result, int i) =>
        result.Verdicts.FirstOrDefault(v => v.Path == $"f{i:D5}.NEF")?.Findings.FirstOrDefault(f => f.Reason == CullReason.ClosedEyes);

    [Fact]
    public void Nearby_faces_match_the_nearest_track_not_the_first_track()
    {
        var burst = new[] { Frame(0, 500, true, Face(0.8, cx: 0.40), Face(0.3, cx: 0.48)),
            Frame(1, 500, true, Face(0.3, cx: 0.47)) };
        Assert.Null(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Medium)), 1));
    }

    [Fact]
    public void Ambiguous_position_does_not_borrow_another_person_open_eye_baseline()
    {
        var burst = new[] { Frame(0, 500, true, Face(0.8, cx: 0.40), Face(0.3, cx: 0.48)),
            Frame(1, 500, true, Face(0.3, cx: 0.44)) };
        Assert.Null(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Medium)), 1));
    }

    [Fact]
    public void Different_clothing_prevents_comparing_people_who_exchange_positions()
    {
        var burst = new[] { Frame(0, 500, true, Face(0.8) with { Appearance = PeopleTests.Bride }),
            Frame(1, 500, true, Face(0.3) with { Appearance = PeopleTests.Groom }) };
        Assert.Null(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Medium)), 1));
    }

    [Fact]
    public void Gradual_movement_tracks_the_latest_position()
    {
        var burst = new[] { Frame(0, 500, true, Face(0.8, cx: 0.3)),
            Frame(1, 500, true, Face(0.8, cx: 0.38)), Frame(2, 500, true, Face(0.3, cx: 0.46)) };
        Assert.NotNull(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Medium)), 2));
    }

    [Fact]
    public void Frame_with_much_lower_openness_than_its_burst_is_flagged()
    {
        // Kare 2 en keskin ama gözü kapalı: göz kapalı (olası) işaretlenir ve önerilmez.
        var burst = new[]
        {
            Frame(0, 500, true, Face(0.7)),
            Frame(1, 520, true, Face(0.72)),
            Frame(2, 900, true, Face(0.2)),
            Frame(3, 480, true, Face(0.68)),
        };

        var result = _engine.Run(burst, Eyes(Sensitivity.Medium));

        var finding = EyeFinding(result, 2);
        Assert.NotNull(finding);
        Assert.Equal(Confidence.Medium, finding!.Confidence);
        Assert.Equal("Göz açıklığı 0,20; serideki en açık kare 0,72 (olası)", finding.Explanation);
        Assert.Null(EyeFinding(result, 0));
        var group = Assert.Single(result.Bursts);
        Assert.Equal(1, group.Recommended);
        Assert.Equal(["f00001.NEF"], result.RecommendedPaths);
    }

    [Fact]
    public void Closed_eyes_in_a_group_name_the_person()
    {
        // Grup fotoğrafı (tek kare): soldan 3. kişinin gözü kapalı; yüzler karede soldan sağa sırasız verilir.
        var frame = Frame(0, 500, false, Face(0.8, cx: 0.8, width: 0.1), Face(0.8, cx: 0.2, width: 0.1), Face(0.05, cx: 0.6, width: 0.1), Face(0.8, cx: 0.4, width: 0.1));

        var finding = EyeFinding(_engine.Run([frame], Eyes(Sensitivity.Medium)), 0);

        Assert.NotNull(finding);
        Assert.EndsWith(" · soldan 3. kişi", finding!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Couple_tracks_do_not_swap_in_a_burst()
    {
        // Gelin–damat serisi: iki yüz yan yana; 2. karede yalnız sağdaki (damat) gözünü kırpıyor.
        FaceMetrics[] Couple(double right) => [Face(0.8, cx: 0.40, width: 0.15), Face(right, cx: 0.58, width: 0.15)];
        var burst = new[] { Frame(0, 500, true, Couple(0.8)), Frame(1, 500, true, Couple(0.1)), Frame(2, 500, true, Couple(0.8)) };

        var result = _engine.Run(burst, Eyes(Sensitivity.Medium));

        Assert.Null(EyeFinding(result, 0));
        Assert.Null(EyeFinding(result, 2));
        var finding = EyeFinding(result, 1);
        Assert.NotNull(finding);
        Assert.EndsWith(" · soldan 2. kişi", finding!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Person_rank_counts_faces_without_eye_result()
    {
        // Grupta soldaki yüzün gözü ölçülemedi (küçük ya da göz bulunamadı): fotoğrafçı onu da kişi olarak görür.
        var frame = Frame(0, 500, false, Face(null, cx: 0.2, width: 0.1), Face(0.8, cx: 0.4, width: 0.1), Face(0.05, cx: 0.6, width: 0.1));

        var finding = EyeFinding(_engine.Run([frame], Eyes(Sensitivity.Medium)), 0);

        Assert.NotNull(finding);
        Assert.EndsWith(" · soldan 3. kişi", finding!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Person_suffix_is_given_when_only_one_face_is_measured()
    {
        var frame = Frame(0, 500, false, Face(0.05, cx: 0.3, width: 0.1), Face(null, cx: 0.6, width: 0.1));

        var finding = EyeFinding(_engine.Run([frame], Eyes(Sensitivity.Medium)), 0);

        Assert.NotNull(finding);
        Assert.EndsWith(" · soldan 1. kişi", finding!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Single_face_finding_has_no_person_suffix()
    {
        var frame = Frame(0, 500, false, Face(0.05));

        var finding = EyeFinding(_engine.Run([frame], Eyes(Sensitivity.Medium)), 0);

        Assert.NotNull(finding);
        Assert.DoesNotContain("kişi", finding!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Ratio_follows_sensitivity()
    {
        // 0,30 / 0,72 = 0,42: Düşük (0,40) işaretlemez, Orta (0,50) işaretler.
        var burst = new[] { Frame(0, 500, true, Face(0.72)), Frame(1, 500, true, Face(0.30)) };

        Assert.Null(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Low)), 1));
        Assert.NotNull(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Medium)), 1));
    }

    [Fact]
    public void Unmatched_face_is_not_compared_within_the_burst()
    {
        // Kare 1'de yüz başka konumda (özne döndü / kadraj kaydı): göreceli kurala girmez; 0,3 tekil eşiğin üstünde.
        var burst = new[] { Frame(0, 500, true, Face(0.7)), Frame(1, 500, true, Face(0.3, cx: 0.8)), Frame(2, 500, true, Face(0.7)) };

        Assert.Null(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.High)), 1));
    }

    [Fact]
    public void Single_frame_uses_absolute_rule_with_low_confidence()
    {
        PhotoMetrics[] frames = [Frame(0, 500, false, Face(0.09)), Frame(1, 500, false, Face(0.20))];

        var result = _engine.Run(frames, Eyes(Sensitivity.Medium));

        var finding = EyeFinding(result, 0);
        Assert.NotNull(finding);
        Assert.Equal(Confidence.Low, finding!.Confidence);
        Assert.Equal("Göz açıklığı çok düşük: 0,09 (olası)", finding.Explanation);
        Assert.Null(EyeFinding(result, 1));
    }

    [Theory]
    [InlineData(Sensitivity.Low, 0.14, true)]
    [InlineData(Sensitivity.Low, 0.17, false)]
    [InlineData(Sensitivity.Medium, 0.17, true)]
    [InlineData(Sensitivity.Medium, 0.20, false)]
    [InlineData(Sensitivity.High, 0.24, true)]
    [InlineData(Sensitivity.High, 0.27, false)]
    public void Single_frame_threshold_follows_real_wedding_eyes(Sensitivity sensitivity, double openness, bool flagged)
    {
        // Aşama 14 (kullanıcı kararı): düğün setinde kapalı göz 0,17 (DSC08881) Orta'da kaçıyordu; en düşük açık göz 0,27.
        // Tekil eşikler Düşük 0,15 · Orta 0,20 · Yüksek 0,25 (spec 0,15 tek değer).
        var result = _engine.Run([Frame(0, 500, false, Face(openness))], Eyes(sensitivity));

        Assert.Equal(flagged, EyeFinding(result, 0) is not null);
    }

    [Fact]
    public void Face_without_eye_analysis_gives_no_finding()
    {
        PhotoMetrics[] frames = [Frame(0, 500, false, Face(null)), Frame(1, 500, true, Face(null)), Frame(2, 500, true, Face(0.7))];

        Assert.Empty(_engine.Run(frames, Eyes(Sensitivity.High)).Verdicts);
    }

    [Fact]
    public void Similar_is_off_by_default_but_recommendation_is_computed()
    {
        var burst = Enumerable.Range(0, 3).Select(i => Frame(i, 500 + (i * 100))).ToArray();

        var result = _engine.Run(burst, CullSettings.Default);

        Assert.False(CullSettings.Default.SimilarEnabled);
        Assert.Empty(result.Verdicts);
        Assert.Equal(["f00002.NEF"], result.RecommendedPaths);
    }

    [Fact]
    public void Similar_marks_non_recommended_members()
    {
        var burst = Enumerable.Range(0, 3).Select(i => Frame(i, 500 + (i * 100))).ToArray();

        var result = _engine.Run(burst, Eyes(Sensitivity.Medium, similar: true));

        Assert.Equal(["f00000.NEF", "f00001.NEF"], result.Verdicts.Select(v => v.Path).Order());
        var finding = Assert.Single(result.Verdicts[0].Findings);
        Assert.Equal(CullReason.Similar, finding.Reason);
        Assert.Equal(Confidence.Low, finding.Confidence);
        Assert.Equal("3 karelik seride önerilen kare: f00002", finding.Explanation);
    }

    [Fact]
    public void Disabled_eye_category_hides_findings_but_still_guides_the_recommendation()
    {
        var burst = new[] { Frame(0, 500, true, Face(0.7)), Frame(1, 900, true, Face(0.1)) };

        var result = _engine.Run(burst, Eyes(Sensitivity.Medium, eyesEnabled: false));

        Assert.Empty(result.Verdicts);
        Assert.Equal(["f00000.NEF"], result.RecommendedPaths);
    }

    [Fact]
    public void Evaluate_returns_the_verdicts_of_run()
    {
        var burst = new[] { Frame(0, 500, true, Face(0.7)), Frame(1, 500, true, Face(0.1)) };

        static string Describe(IEnumerable<Verdict> verdicts) =>
            string.Join(";", verdicts.Select(v => $"{v.Path}:{string.Join(",", v.Findings.Select(f => f.Reason))}"));

        Assert.Equal(Describe(_engine.Run(burst, CullSettings.Default).Verdicts), Describe(_engine.Evaluate(burst, CullSettings.Default)));
        Assert.NotEmpty(_engine.Evaluate(burst, CullSettings.Default));
    }

    private static CullSettings Focus(params ImportantPerson[] people) => Eyes(Sensitivity.Medium) with { Focus = people };

    private static FaceMetrics Person(FaceMetrics face, FaceAppearance? appearance) => face with { Appearance = appearance };

    [Fact]
    public void Unimportant_closed_eyes_are_ignored_when_people_are_chosen()
    {
        // Aşama 15: önemli kişiler seçiliyse misafirin kapalı gözü işaretlenmez.
        var frame = Frame(0, 500, false, Person(Face(0.8, cx: 0.3), PeopleTests.Bride), Person(Face(0.05, cx: 0.7), PeopleTests.Groom));

        Assert.NotNull(EyeFinding(_engine.Run([frame], Eyes(Sensitivity.Medium)), 0));
        Assert.Null(EyeFinding(_engine.Run([frame], Focus(new ImportantPerson("Gelin", PeopleTests.Bride))), 0));
    }

    [Fact]
    public void Important_closed_eyes_are_named()
    {
        var frame = Frame(0, 500, false, Person(Face(0.05, cx: 0.3), PeopleTests.BrideElsewhere), Person(Face(0.8, cx: 0.7), PeopleTests.Groom));

        var finding = EyeFinding(_engine.Run([frame], Focus(new ImportantPerson("Gelin", PeopleTests.Bride))), 0);

        Assert.NotNull(finding);
        Assert.EndsWith(" · Gelin", finding!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Face_without_appearance_is_never_important()
    {
        var frame = Frame(0, 500, false, Face(0.05));

        Assert.Null(EyeFinding(_engine.Run([frame], Focus(new ImportantPerson("Gelin", PeopleTests.Bride))), 0));
    }

    [Fact]
    public void Burst_recommendation_follows_important_eyes()
    {
        // Kare 1 en keskin ve gelinin gözü açık; kare 0'da gelinin gözü kapalı, misafirin açık. Kare 2'de misafirin gözü kapalı
        // ama misafir önemli değil: önerilen kare gelinin gözü açık olan en keskin kare (2).
        var burst = new[]
        {
            Frame(0, 500, true, Person(Face(0.1, cx: 0.3), PeopleTests.Bride), Person(Face(0.8, cx: 0.7), PeopleTests.Groom)),
            Frame(1, 520, true, Person(Face(0.7, cx: 0.3), PeopleTests.Bride), Person(Face(0.8, cx: 0.7), PeopleTests.Groom)),
            Frame(2, 900, true, Person(Face(0.72, cx: 0.3), PeopleTests.Bride), Person(Face(0.1, cx: 0.7), PeopleTests.Groom)),
        };

        var result = _engine.Run(burst, Focus(new ImportantPerson("Gelin", PeopleTests.Bride)));

        Assert.Equal(["f00002.NEF"], result.RecommendedPaths);
        Assert.NotNull(EyeFinding(result, 0));
        Assert.Null(EyeFinding(result, 2));
    }

    /// <summary>Aşama 26: yerel modelin ölçtüğü yüz (göz kapağı noktalarından EAR); kural tabanlı ölçü varsa <paramref name="rule"/>.</summary>
    private static FaceMetrics ModelFace(double openness, double? rule = null, double cx = 0.3) =>
        new(cx, 0.4, 0.2, openness, ByModel: true, RuleOpenness: rule);

    [Fact]
    public void Model_measure_alone_never_flags_a_single_frame()
    {
        // Açık sette gülümseyen, gözü doğal olarak dar ya da gözlüklü kişilerde göz kapağı oranı açık gözde de çok düşük
        // (grup fotoğrafında 7 kişiden 5'i 0,00–0,07). Mutlak eşik kişiden kişiye genellenmiyor.
        var single = Frame(0, 500, false, ModelFace(0.0));

        Assert.Null(EyeFinding(_engine.Run([single], Eyes(Sensitivity.High)), 0));
    }

    [Fact]
    public void Model_and_rule_measures_agreeing_flag_a_single_frame()
    {
        // İki bağımsız yöntem aynı fikirdeyse (düğün setinde DSC08881: model 0,00, kural tabanlı 0,17) tekil işaret verilir.
        var single = Frame(0, 500, false, ModelFace(0.0, rule: 0.17));

        var finding = EyeFinding(_engine.Run([single], Eyes(Sensitivity.Medium)), 0);

        Assert.NotNull(finding);
        Assert.Equal(Confidence.Low, finding.Confidence);
    }

    [Fact]
    public void Model_measures_compare_the_same_person_within_a_burst()
    {
        // Kişinin kendi açık hali taban: dar gözlü / gülümseyen kişi kendi serisinde açık sayılır, kırpan kare işaretlenir.
        var burst = new[]
        {
            Frame(0, 500, true, ModelFace(0.30)),
            Frame(1, 500, true, ModelFace(0.32)),
            Frame(2, 500, true, ModelFace(0.02)),
        };

        var result = _engine.Run(burst, Eyes(Sensitivity.Medium));

        Assert.NotNull(EyeFinding(result, 2));
        Assert.Null(EyeFinding(result, 0));
        Assert.Null(EyeFinding(result, 1));
    }

    [Fact]
    public void Model_and_rule_measures_are_not_compared_with_each_other()
    {
        // İki ölçü farklı ölçekte: aynı kişinin bir karede kural tabanlı 0,70, ötekinde model 0,30 ölçüsü kapalı göz değildir.
        var burst = new[]
        {
            Frame(0, 500, true, Face(0.70)),
            Frame(1, 500, true, ModelFace(0.30)),
        };

        Assert.Null(EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Medium)), 1));
    }

    [Fact]
    public void Burst_with_model_and_rule_faces_compares_on_the_rule_scale()
    {
        // Son inceleme (Aşama 26): YuNet seride kapalı gözlü kareyi kaçırınca o kare kural yüzü, ötekiler model yüzü kalıyordu;
        // eşleşmedikleri için ana dalda yakalanan 0,30 / 0,70 kapalı göz kaçıyordu. Model yüzünün kural ölçüsüyle karşılaştırılır.
        var burst = new[]
        {
            Frame(0, 500, true, ModelFace(0.80, rule: 0.70)),
            Frame(1, 500, true, ModelFace(0.82, rule: 0.72)),
            Frame(2, 500, true, Face(0.30)),
        };

        var finding = EyeFinding(_engine.Run(burst, Eyes(Sensitivity.Medium)), 2);

        Assert.NotNull(finding);
        Assert.Equal(Confidence.Medium, finding.Confidence);
    }

    [Fact]
    public void Model_burst_of_near_zero_openness_is_not_flagged()
    {
        // Son inceleme: gülümseyen / dar gözlü kişide açık gözde de açıklık ~0; {0,05; 0; 0} izinde her 0 "en açığın yarısının
        // altında" sayılıp Orta güvenle işaretleniyordu. Model izinde en açık kare gerçekten açık olmalı ve fark belirgin olmalı.
        var burst = new[]
        {
            Frame(0, 500, true, ModelFace(0.05)),
            Frame(1, 500, true, ModelFace(0.0)),
            Frame(2, 500, true, ModelFace(0.0)),
        };

        var result = _engine.Run(burst, Eyes(Sensitivity.Medium));

        Assert.All(new[] { 0, 1, 2 }, i => Assert.Null(EyeFinding(result, i)));
    }

    [Fact]
    public void Model_burst_needs_a_clear_gap_to_the_open_frame()
    {
        var small = new[] { Frame(0, 500, true, ModelFace(0.32)), Frame(1, 500, true, ModelFace(0.20)) };
        var clear = new[] { Frame(0, 500, true, ModelFace(0.60)), Frame(1, 500, true, ModelFace(0.05)) };

        Assert.Null(EyeFinding(_engine.Run(small, Eyes(Sensitivity.High)), 1)); // 0,20 < 0,6 × 0,32 değil; fark 0,12 da az
        Assert.NotNull(EyeFinding(_engine.Run(clear, Eyes(Sensitivity.Medium)), 1));
    }
}
