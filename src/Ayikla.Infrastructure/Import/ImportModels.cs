namespace Ayikla.Infrastructure.Import;

/// <param name="Copied">Doğrulanarak kopyalanan dosya sayısı.</param>
/// <param name="Skipped">Hedefte aynı içerikte (aynı hash) zaten olduğu için atlanan dosya sayısı.</param>
/// <param name="Total">Kaynaktaki dosya sayısı (RAW ve JPEG ayrı sayılır).</param>
/// <param name="Current">Şu an kopyalanan dosyanın adı.</param>
public sealed record ImportProgress(
    int Copied,
    int Skipped,
    int Failed,
    int Total,
    long BytesCopied,
    double MegabytesPerSecond,
    string? Current);

public sealed record ImportFailure(string Source, string Message);

/// <param name="DestinationFolders">Fotoğrafların yerleştiği gün klasörleri (kopyalanan ya da zaten var olan).</param>
public sealed record ImportResult(
    IReadOnlyList<string> DestinationFolders,
    int Copied,
    int Skipped,
    IReadOnlyList<ImportFailure> Failures,
    bool Cancelled);

/// <summary>İçe aktarma öncesi kaynak özeti ("412 fotoğraf · 18,4 GB").</summary>
public sealed record ImportPlan(int Photos, int Files, long Bytes);

/// <summary>SD karttan doğrulamalı içe aktarma (Bölüm 8.1).</summary>
public interface ICardImportService
{
    Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct);

    Task<ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<ImportProgress>? progress, CancellationToken ct);
}

/// <summary>Tek dosya kopyası; testte hata enjekte edilebilsin diye arayüz.</summary>
public interface IFileCopier
{
    /// <summary>Kaynağı yalnız okur; hedefi oluşturur ya da üzerine yazar.</summary>
    Task CopyAsync(string source, string destination, CancellationToken ct);
}

public sealed class FileCopier : IFileCopier
{
    private const int BufferSize = 1024 * 1024;

    public async Task CopyAsync(string source, string destination, CancellationToken ct)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        await input.CopyToAsync(output, BufferSize, ct).ConfigureAwait(false);
    }
}
