namespace Ayikla.Infrastructure.Files;

public static class FolderSize
{
    /// <summary>Klasördeki tüm dosyaların toplam boyutu (alt klasörler dahil).</summary>
    public static long Of(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
}
