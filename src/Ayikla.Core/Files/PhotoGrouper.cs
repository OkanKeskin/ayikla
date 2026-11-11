namespace Ayikla.Core.Files;

/// <summary>Dosya yollarını kullanıcının gördüğü fotoğraf öğelerine dönüştürür (RAW + JPEG çiftleri tek öğe).</summary>
public static class PhotoGrouper
{
    private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    public static IReadOnlyList<PhotoItem> Group(IEnumerable<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);

        var groups = filePaths
            .Where(SupportedFormats.IsSupported)
            .Select(Path.GetFullPath)
            .Distinct(Comparer)
            .GroupBy(
                path => (Directory: Path.GetDirectoryName(path) ?? string.Empty, Name: Path.GetFileNameWithoutExtension(path)),
                new GroupKeyComparer());

        var items = new List<PhotoItem>();
        foreach (var group in groups)
        {
            var raws = group.Where(SupportedFormats.IsRaw).Order(Comparer).ToList();
            var jpegs = group.Where(SupportedFormats.IsJpeg).Order(Comparer).ToList();

            if (raws.Count > 0 && jpegs.Count > 0)
            {
                items.Add(new PhotoItem(raws[0], jpegs[0]));
                raws.RemoveAt(0);
                jpegs.RemoveAt(0);
            }

            items.AddRange(raws.Select(raw => new PhotoItem(raw, null)));
            items.AddRange(jpegs.Select(jpeg => new PhotoItem(null, jpeg)));
        }

        return items
            .OrderBy(i => i.DirectoryPath, Comparer)
            .ThenBy(i => i.BaseName, Comparer)
            .ThenBy(i => i.PrimaryPath, Comparer)
            .ToList();
    }

    private sealed class GroupKeyComparer : IEqualityComparer<(string Directory, string Name)>
    {
        public bool Equals((string Directory, string Name) x, (string Directory, string Name) y) =>
            Comparer.Equals(x.Directory, y.Directory) && Comparer.Equals(x.Name, y.Name);

        public int GetHashCode((string Directory, string Name) key) =>
            HashCode.Combine(Comparer.GetHashCode(key.Directory), Comparer.GetHashCode(key.Name));
    }
}
