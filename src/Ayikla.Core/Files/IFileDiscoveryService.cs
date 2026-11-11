namespace Ayikla.Core.Files;

/// <summary>Bırakılan dosya ve klasörlerden desteklenen fotoğrafları bulur. Kaynağa asla yazmaz.</summary>
public interface IFileDiscoveryService
{
    Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct);
}
