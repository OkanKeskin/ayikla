namespace Ayikla.Imaging.Tests.Samples;

/// <summary>
/// tests/samples altındaki gerçek RAW örneklerine erişim (git'e eklenmez, tests/get-samples.ps1 ile indirilir).
/// </summary>
public static class SampleFiles
{
    public const string SkipReason = "Örnek dosyalar yok: tests/get-samples.ps1 çalıştırın.";

    public static readonly string[] RawFileNames =
    [
        "canon_5d4.CR2", "canon_r6.CR3", "nikon_z6.NEF", "sony_a7m3.ARW", "fuji_xt3.RAF",
        "olympus_em1m2.ORF", "panasonic_g9.RW2", "pentax_k1.PEF", "pentax_k1.DNG",
    ];

    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string Directory { get; } = System.IO.Path.Combine(RepositoryRoot, "tests", "samples");

    public static bool Available => RawFileNames.All(name => File.Exists(Path(name)));

    public static string? ExifToolPath
    {
        get
        {
            var path = System.IO.Path.Combine(RepositoryRoot, "tools", "exiftool", "exiftool.exe");
            return File.Exists(path) ? path : null;
        }
    }

    public static TheoryData<string> AllRaw => new(RawFileNames);

    public static string Path(string fileName) => System.IO.Path.Combine(Directory, fileName);

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "Ayikla.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Ayikla.sln bulunamadı.");
    }
}

/// <summary>Örnek dosyalar yoksa atlanan test.</summary>
public sealed class SampleFactAttribute : FactAttribute
{
    public SampleFactAttribute()
    {
        if (!SampleFiles.Available)
        {
            Skip = SampleFiles.SkipReason;
        }
    }
}

/// <summary>Örnek dosyalar veya paketli ExifTool yoksa atlanan test.</summary>
public sealed class ExifToolFactAttribute : FactAttribute
{
    public ExifToolFactAttribute()
    {
        if (!SampleFiles.Available)
        {
            Skip = SampleFiles.SkipReason;
        }
        else if (SampleFiles.ExifToolPath is null)
        {
            Skip = "ExifTool yok: tools/get-exiftool.ps1 çalıştırın.";
        }
    }
}

/// <summary>Örnek dosyalar yoksa atlanan veri odaklı test.</summary>
public sealed class SampleTheoryAttribute : TheoryAttribute
{
    public SampleTheoryAttribute()
    {
        if (!SampleFiles.Available)
        {
            Skip = SampleFiles.SkipReason;
        }
    }
}
