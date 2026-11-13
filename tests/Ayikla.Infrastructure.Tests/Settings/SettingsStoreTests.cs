using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Settings;

namespace Ayikla.Infrastructure.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ayikla-settings").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    private string File_ => Path.Combine(_dir, "settings.json");

    private sealed class ListLog : IAppLog
    {
        public List<string> Warnings { get; } = [];

        public void Info(string message)
        {
        }

        public void Warn(string message, Exception? exception = null) => Warnings.Add(message);
    }

    [Fact]
    public void Roundtrips_every_field()
    {
        var store = new SettingsStore(File_, NullAppLog.Instance);
        var settings = AppSettings.Default with
        {
            Cull = CullSettings.Default with
            {
                Blurry = new CategorySettings(false, Sensitivity.High),
                SegmentGap = TimeSpan.FromMinutes(42),
                ClosedEyes = new CategorySettings(true, Sensitivity.Low),
                SimilarEnabled = true,
            },
            Mode = ActionMode.TagXmp,
            TileSize = 260,
            ImportTarget = @"D:\Arşiv",
            Face = new FaceDetectionOptions(CrMin: 138, YMin: 40),
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(settings, loaded);
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        Assert.Equal(AppSettings.Default, new SettingsStore(File_, NullAppLog.Instance).Load());
    }

    [Fact]
    public void Corrupt_file_gives_defaults_is_logged_and_left_untouched()
    {
        File.WriteAllText(File_, "{ yarım");
        var log = new ListLog();

        var loaded = new SettingsStore(File_, log).Load();

        Assert.Equal(AppSettings.Default, loaded);
        Assert.Single(log.Warnings);
        Assert.Equal("{ yarım", File.ReadAllText(File_));
    }

    [Fact]
    public void Partial_file_keeps_what_it_has_and_defaults_the_rest()
    {
        // Ayrıştırılabilen ama eksik dosya (elle düzenleme, eski / yeni sürüm) açılışı çökertmemeli.
        File.WriteAllText(File_, """
            {"Version":1,"Cull":{"SegmentGap":"00:20:00","Blurry":null},"Mode":"TagXmp","TileSize":200,"Face":{"CrMin":140}}
            """);

        var loaded = new SettingsStore(File_, NullAppLog.Instance).Load();

        Assert.Equal(CullSettings.Default.Blurry, loaded.Cull.Blurry);
        Assert.Equal(CullSettings.Default.Dark, loaded.Cull.Dark);
        Assert.Equal(CullSettings.Default.Bright, loaded.Cull.Bright);
        Assert.Equal(CullSettings.Default.ClosedEyes, loaded.Cull.ClosedEyes);
        Assert.Equal(TimeSpan.FromMinutes(20), loaded.Cull.SegmentGap);
        Assert.Equal(ActionMode.TagXmp, loaded.Mode);
        Assert.Equal(140, loaded.Face.CrMin);
        Assert.Equal(new FaceDetectionOptions().CrMax, loaded.Face.CrMax);
    }

    [Fact]
    public void Stored_face_options_keep_only_the_skin_thresholds()
    {
        // Aşama 7'de kaydedilen dosya o günkü iç eşikleri de taşır (alan %0,5, doluluk 0,5); kullanıcı yalnızca ten maskesini
        // değiştirebilir, gerisi her sürümün kendi varsayılanından gelmeli (Aşama 7.1 yüz bulma).
        File.WriteAllText(File_, """
            {"Version":1,"Cull":{"Blurry":{"Enabled":true,"Sensitivity":"Medium"},"Dark":{"Enabled":true,"Sensitivity":"Medium"},
             "Bright":{"Enabled":true,"Sensitivity":"Medium"},"SegmentGap":"00:15:00"},"Mode":"MoveToRejectFolder","TileSize":180,
             "Face":{"CrMin":136,"CrMax":170,"CbMin":80,"CbMax":125,"YMin":45,"MinAreaRatio":0.005,"MinAspect":1.0,"MaxAspect":1.8,
                     "MinFill":0.5,"MinEyeGap":0.25,"MaxEyeGap":0.55,"MinEyeAnalysisWidth":60}}
            """);

        var loaded = new SettingsStore(File_, NullAppLog.Instance).Load();

        Assert.Equal(
            new FaceDetectionOptions() with { CrMin = 136, CrMax = 170, CbMin = 80, CbMax = 125, YMin = 45 },
            loaded.Face);
    }

    [Fact]
    public void Unknown_version_gives_defaults()
    {
        var store = new SettingsStore(File_, NullAppLog.Instance);
        store.Save(AppSettings.Default with { Version = 99, TileSize = 300 });

        Assert.Equal(AppSettings.Default, store.Load());
    }
}
