using System.Text.RegularExpressions;

namespace Ayikla.App.Tests;

/// <summary>
/// Kesin kural 3 (Bölüm 2) ve Aşama 6 kabulü: hiçbir kod yolunda kalıcı silme yok. Çöp kutusuna gönderme tek izinli
/// silme yoludur ve yalnız <c>WindowsTrashService</c> içinde, <c>FOF_ALLOWUNDO</c> ile yapılır.
/// </summary>
public partial class NoPermanentDeleteTests
{
    // Parçalı yazılır: bu dosya src dışında olsa da arama metni kendini tanımlamasın.
    private static readonly Regex[] Forbidden =
    [
        new(@"\bFile\s*\.\s*" + "Delete" + @"\s*\(", RegexOptions.Compiled),
        new(@"\bDirectory\s*\.\s*" + "Delete" + @"\s*\(", RegexOptions.Compiled),
        new(@"\.\s*" + "Delete" + @"\s*\(\s*\)", RegexOptions.Compiled),                // FileInfo / DirectoryInfo.Delete()
        new(@"\.\s*" + "Delete" + @"\s*\(\s*(true|false|recursive)", RegexOptions.Compiled), // DirectoryInfo.Delete(true)
        new(@"\b" + "DeleteFile" + @"(W|A)?\s*\(", RegexOptions.Compiled),                 // VB FileSystem.DeleteFile, Win32 DeleteFileW
        new(@"\b" + "RemoveDirectory" + @"(W|A)?\s*\(", RegexOptions.Compiled),
    ];

    [Fact]
    public void Source_has_no_permanent_delete()
    {
        var root = RepositoryRoot();
        var hits = SourceFiles(root)
            .SelectMany(file => File.ReadAllLines(file)
                .Select((line, index) => (file, line, index))
                .Where(x => !x.line.TrimStart().StartsWith("//", StringComparison.Ordinal) && !x.line.TrimStart().StartsWith("///", StringComparison.Ordinal))
                .Where(x => Forbidden.Any(rx => rx.IsMatch(x.line)))
                .Select(x => $"{Path.GetRelativePath(root, x.file)}:{x.index + 1}: {x.line.Trim()}"))
            .ToList();

        Assert.Empty(hits);
    }

    [Fact]
    public void Recycle_bin_call_is_confined_to_the_trash_service_and_always_undoable()
    {
        var root = RepositoryRoot();
        var users = SourceFiles(root).Where(f => File.ReadAllText(f).Contains("SHFileOperation", StringComparison.Ordinal)).ToList();

        var file = Assert.Single(users);
        Assert.Equal("WindowsTrashService.cs", Path.GetFileName(file));
        var text = File.ReadAllText(file);
        Assert.Contains("FofAllowUndo", text);
        Assert.Contains("FofWantNukeWarning", text);
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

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
