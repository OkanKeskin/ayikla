using System.Security.Cryptography;

namespace Ayikla.App.Tests;

/// <summary>
/// Kesin kural 1 (Bölüm 2). Aşama 26'dan beri dar istisna: yalnız <c>models/</c> altında listelenen iki yerel yüz / göz
/// modeli (YuNet, MediaPipe Face Mesh V2), kayıtlı SHA-256'larıyla, ve yalnız onları çalıştıran kaynak dosyasında OpenCV
/// DNN / FaceDetectorYN. Başka model dosyası, cascade, ONNX Runtime ya da ML.NET yoktur.
/// </summary>
public class NoTrainedModelsTests
{
    private static readonly string[] ModelExtensions = [".onnx", ".pb", ".caffemodel", ".tflite", ".dat", ".prototxt", ".weights", ".pt", ".pth", ".task", ".gguf"];
    private static readonly string[] ExcludedDirectories = ["bin", "obj", ".git", ".superpowers", "samples", "exiftool"];

    /// <summary>İzin verilen model dosyaları (depo köküne göre yol → SHA-256). Kaynak ve lisans: models/README.md.</summary>
    private static readonly Dictionary<string, string> AllowedModels = new(StringComparer.OrdinalIgnoreCase)
    {
        [Path.Combine("models", "face_detection_yunet_2023mar.onnx")] = "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4",
        [Path.Combine("models", "face_landmarks_v2.onnx")] = "d16e5a55e6a480284d468ee32469692464049518c311662ab3956681de31e3e9",
    };

    /// <summary>OpenCV DNN / YuNet API'sine izin verilen tek kaynak dosyası.</summary>
    private static readonly string AllowedDnnSource = Path.Combine("src", "Ayikla.Imaging", "Analysis", "LocalFaceModels.cs");

    // Parçalı yazılır: bu dosyanın kendisi taranmasa da aramada kendini bulmasın.
    private static readonly string[] AlwaysForbidden = ["Cascade" + "Classifier", "FaceRecognizer" + "SF", "Onnx" + "Runtime", "Microsoft." + "ML"];
    private static readonly string[] DnnApis = ["Cv2." + "Dnn", "OpenCvSharp." + "Dnn", "Cv" + "Dnn", "FaceDetector" + "YN"];

    [Fact]
    public void Repository_contains_only_the_listed_local_models()
    {
        var root = RepositoryRoot();
        var models = Files(root)
            .Where(f => ModelExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)
                || Path.GetFileName(f).StartsWith("haarcascade", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(f).StartsWith("lbpcascade", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Path: Path.GetRelativePath(root, f), Full: f))
            .ToList();

        var unexpected = models.Where(m => !AllowedModels.ContainsKey(m.Path)).Select(m => m.Path).ToList();
        Assert.Empty(unexpected);
        Assert.All(models, m => Assert.Equal(AllowedModels[m.Path], Sha256(m.Full)));
    }

    [Fact]
    public void Model_based_apis_appear_only_where_allowed()
    {
        var root = RepositoryRoot();
        var hits = Files(Path.Combine(root, "src"))
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".csproj", StringComparison.Ordinal) || f.EndsWith(".props", StringComparison.Ordinal))
            .Concat([Path.Combine(root, "Directory.Packages.props")])
            .SelectMany(f =>
            {
                var relative = Path.GetRelativePath(root, f);
                var text = File.ReadAllText(f);
                var forbidden = string.Equals(relative, AllowedDnnSource, StringComparison.OrdinalIgnoreCase)
                    ? AlwaysForbidden
                    : [.. AlwaysForbidden, .. DnnApis];
                return forbidden.Where(api => text.Contains(api, StringComparison.Ordinal)).Select(api => $"{relative}: {api}");
            })
            .ToList();

        Assert.Empty(hits);
    }

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static IEnumerable<string> Files(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            yield return file;
        }

        foreach (var sub in Directory.EnumerateDirectories(directory).Where(d => !ExcludedDirectories.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)))
        {
            foreach (var file in Files(sub))
            {
                yield return file;
            }
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Ayikla.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Ayikla.sln bulunamadı.");
    }
}
