namespace Ayikla.App.Tests;

/// <summary>
/// Kesin kural 1 (Bölüm 2) ve Aşama 5 kabulü: eğitilmiş model dosyası ve model tabanlı dedektör API'si kullanılmaz.
/// </summary>
public class NoTrainedModelsTests
{
    private static readonly string[] ModelExtensions = [".onnx", ".pb", ".caffemodel", ".tflite", ".dat", ".prototxt", ".weights", ".pt", ".pth"];
    private static readonly string[] ExcludedDirectories = ["bin", "obj", ".git", ".superpowers", "samples", "exiftool"];

    // Parçalı yazılır: bu dosyanın kendisi taranmasa da aramada kendini bulmasın.
    private static readonly string[] ForbiddenApis = ["Cascade" + "Classifier", "Cv2." + "Dnn", "OpenCvSharp." + "Dnn", "FaceDetector" + "YN", "FaceRecognizer" + "SF", "Onnx" + "Runtime", "Microsoft." + "ML"];

    [Fact]
    public void Repository_contains_no_model_files()
    {
        var root = RepositoryRoot();
        var models = Files(root)
            .Where(f => ModelExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)
                || Path.GetFileName(f).StartsWith("haarcascade", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(f).StartsWith("lbpcascade", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();

        Assert.Empty(models);
    }

    [Fact]
    public void Source_uses_no_model_based_detector_api()
    {
        var root = RepositoryRoot();
        var hits = Files(Path.Combine(root, "src"))
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".csproj", StringComparison.Ordinal) || f.EndsWith(".props", StringComparison.Ordinal))
            .Concat([Path.Combine(root, "Directory.Packages.props")])
            .SelectMany(f => ForbiddenApis.Where(api => File.ReadAllText(f).Contains(api, StringComparison.Ordinal)).Select(api => $"{Path.GetRelativePath(root, f)}: {api}"))
            .ToList();

        Assert.Empty(hits);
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
