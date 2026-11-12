using System.Text;

namespace Ayikla.App.Tests;

public class SourceEncodingTests
{
    /// <summary>
    /// Türkçe metin UTF-8 iken ANSI sanılıp yeniden UTF-8 yazılırsa "ı" → "Ä±", "ö" → "Ã¶" olur ve arayüzde
    /// bozuk görünür. Türkçede Ã / Ä / Å harfleri yoktur; kaynakta görünmeleri çift kodlama işaretidir.
    /// </summary>
    [Fact]
    public void Source_files_are_not_double_encoded()
    {
        var root = RepositoryRoot();
        var broken = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f, Encoding.UTF8).IndexOfAny(['Ã', 'Ä', 'Å']) >= 0)
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();

        Assert.Empty(broken);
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
