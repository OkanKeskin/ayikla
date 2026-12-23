namespace Ayikla.Imaging.Tests.Samples;

using Ayikla.Core.Review;

public class WeddingShootTests
{
    [Fact]
    public void Marks_are_inside_the_frame_and_left_of_right()
    {
        Assert.All(WeddingShoot.Faces.SelectMany(f => f.Value), face =>
        {
            Assert.InRange(face.LeftEye.X, 0.0, 1.0);
            Assert.InRange(face.LeftEye.Y, 0.0, 1.0);
            Assert.InRange(face.RightEye.X, 0.0, 1.0);
            Assert.InRange(face.RightEye.Y, 0.0, 1.0);
            Assert.True(face.LeftEye.X < face.RightEye.X);
        });
    }

    [WeddingShootFact]
    public void Marked_faces_are_found()
    {
        // Aşama 10: 6 → 9 / 29 (kural tabanlı). Aşama 26: yerel YuNet modeliyle 29 / 29. Eşleşmeyen aday artık çoğunlukla
        // işaretsiz gerçek yüzler (arka plandaki konuklar, 09451–09459 serisinin küçük yüzleri): ölçülen 68, sınır gevşek.
        var report = WeddingShoot.Evaluate(CullSettings.Default);
        Assert.True(report.Marked >= 29, $"işaretli {report.Marked}");
        Assert.True(report.Found >= 27, $"bulunan {report.Found} / {report.Marked}");
        Assert.True(report.UnmatchedCandidates <= 80, $"eşleşmeyen aday {report.UnmatchedCandidates}");
    }

    [WeddingShootFact]
    public void Open_marked_faces_are_not_flagged_closed()
    {
        // Bulgu kare düzeyindedir: başka yüzü kapalı işaretli bir karedeki "kapalı" bulgusu açık yüze yazılmaz.
        var report = WeddingShoot.Evaluate(LabeledShoot.High);
        var wrong = report.Rows.Where(r => r.Face.Eyes == EyeMark.Open && r.Reasons.Contains(CullReason.ClosedEyes)
            && !report.Rows.Any(o => o.File == r.File && o.Face.Eyes == EyeMark.Closed)).Select(r => r.File).ToList();
        Assert.Empty(wrong);
    }

    [WeddingShootFact]
    public void Closed_marked_faces_score_below_open_marked_faces()
    {
        var report = WeddingShoot.Evaluate(CullSettings.Default);
        var open = report.Rows.Where(r => r.Face.Eyes == EyeMark.Open && r.Openness is not null).Select(r => r.Openness!.Value).Order().ToList();
        var closed = report.Rows.Where(r => r.Face.Eyes == EyeMark.Closed && r.Openness is not null).Select(r => r.Openness!.Value).ToList();
        Assert.NotEmpty(open);
        Assert.NotEmpty(closed);
        var median = open[open.Count / 2];
        Assert.True(closed.Average() < 0.5 * median, $"kapalı ort. {closed.Average():F2}, açık medyan {median:F2}");
    }

    [WeddingShootFact]
    public void Blurry_frames_are_caught_among_sharp_frames()
    {
        // Aşama 11: gerçek çekimde bulanık kare net karelerin arasındadır. Her bulanık kare net kareler referansına eklenince
        // Orta'da yakalanır. Klasör tek başına (farklı düğünlerden, çoğu sorunlu) değerlendirilince yalnız 09657 yakalanıyor:
        // göreceli eşiğin bilinen sınırı.
        var missed = WeddingShoot.BlurryFiles
            .Where(f => !WeddingShoot.FindingsAgainstSharp(f, CullSettings.Default).Any(x => x.Reason == CullReason.Blurry))
            .ToList();

        Assert.Empty(missed);
    }

    [WeddingShootFact]
    public void Sharp_frames_are_not_flagged_blurry_among_sharp_frames()
    {
        var flagged = WeddingShoot.SharpFiles
            .Where(f => WeddingShoot.FindingsAgainstSharp(f, CullSettings.Default).Any(x => x.Reason == CullReason.Blurry))
            .ToList();

        Assert.Empty(flagged);
    }

    [WeddingShootFact]
    public void Bright_flags_follow_the_photographers_judgement()
    {
        // Aşama 12 (kullanıcı kararı): DSC07340 yalnız gökyüzü patlak, DSC08682 flaşta beyaz gömlek patlak ama yüzler doğru
        // pozlanmış: işaretlenmez. DSC02669'da gelinin yüzü de patlak: işaretlenir.
        var findings = WeddingShoot.Findings(CullSettings.Default);

        Assert.DoesNotContain(CullReason.Bright, findings["DSC07340.JPG"]);
        Assert.DoesNotContain(CullReason.Bright, findings["DSC08682.JPG"]);
        Assert.Contains(CullReason.Bright, findings["DSC02669.JPG"]);
    }

    [WeddingShootFact]
    public void Dark_flags_follow_the_photographers_judgement()
    {
        // Aşama 13: DSC08962 gece fonunda ışıkla aydınlanmış gelin (karanlık oran %45,4): işaretlenmez. Gerçekten karanlık
        // kareler işaretlenmeye devam eder.
        var findings = WeddingShoot.Findings(CullSettings.Default);

        Assert.DoesNotContain(CullReason.Dark, findings["DSC08962.JPG"]);
        Assert.All(new[] { "DSC02950.JPG", "DSC02971.JPG", "DSC03361.JPG", "DSC03380.JPG", "DSC_4738.JPG" }, f => Assert.Contains(CullReason.Dark, findings[f]));
    }

    [WeddingShootFact]
    public void Closed_eyes_are_caught_at_medium()
    {
        // Aşama 14: tekil eşik Orta 0,20. DSC03301 (0,05) ve DSC08881 (0,17) Orta'da yakalanır.
        var findings = WeddingShoot.Findings(CullSettings.Default);

        Assert.Contains(CullReason.ClosedEyes, findings["DSC03301.JPG"]);
        Assert.Contains(CullReason.ClosedEyes, findings["DSC08881.JPG"]);
    }

    [WeddingShootFact]
    public void Focus_point_score_separates_blurry_from_sharp_frames()
    {
        // Aşama 24: odak noktasındaki skor, bulanık etiketli karede net etiketli kareden düşük olmalı. Varyans / parlaklık²
        // ölçüsüyle (Aşama 23) çiftlerin %75'i doğru sıralanıyordu; ayrıntı oranıyla (kayan nokta, ön yumuşatma, gürültü
        // telafisi) %78. Örneklem küçük (5 bulanık): kazanç gerçek veride küçük, oranın asıl kazancı kontrast / gürültüye
        // dayanıklılık (FocusDetailTests). Bu test eski ölçünün gerisine düşmeyi yakalar.
        var scores = WeddingShoot.FocusScores();
        var blurry = WeddingShoot.BlurryFiles.Select(f => scores[f]).OfType<double>().ToList();
        var sharp = WeddingShoot.SharpFiles.Select(f => scores[f]).OfType<double>().ToList();

        var ordered = blurry.Sum(b => sharp.Count(s => s > b)) / (double)(blurry.Count * sharp.Count);

        Assert.True(ordered >= 0.75, $"doğru sıralanan çift oranı {ordered:P0} ({blurry.Count} bulanık, {sharp.Count} net)");
    }

    [WeddingShootFact]
    public void Dark_but_sharp_frames_are_not_flagged_blurry()
    {
        // Aşama 38: üçü de gözle net (aydınlatılmış kesitte takı, dantel seçiliyor); düşük skor karanlıktan geliyordu.
        var findings = WeddingShoot.Findings(LabeledShoot.High);

        Assert.All(new[] { "DSC02950.JPG", "DSC02971.JPG", "DSC03380.JPG" }, f =>
        {
            Assert.DoesNotContain(CullReason.Blurry, findings[f]);
            Assert.Contains(CullReason.Dark, findings[f]);
        });
    }
}
