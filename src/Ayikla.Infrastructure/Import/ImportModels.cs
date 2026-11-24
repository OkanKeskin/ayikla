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
    string? Current,
    long BytesDone = 0,
    long TotalBytes = 0)
{
    /// <summary>
    /// İlerleme (0–1, Aşama 19): işlenen bayt / toplam bayt; kopyalanan dosyanın yarısı da sayılır, atlanan ve hatalı
    /// dosyalar boyutlarıyla. Toplam bayt bilinmiyorsa dosya sayısına göre.
    /// </summary>
    public double Fraction => TotalBytes > 0
        ? Math.Clamp((double)BytesDone / TotalBytes, 0, 1)
        : Total > 0 ? Math.Clamp((double)(Copied + Skipped + Failed) / Total, 0, 1) : 0;
}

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
    /// <param name="copied">Bu dosyada şimdiye kadar yazılan bayt (dosya içi ilerleme, Aşama 19).</param>
    Task CopyAsync(string source, string destination, CancellationToken ct, Action<long>? copied = null);
}

public sealed class FileCopier : IFileCopier
{
    private const int BufferSize = 1024 * 1024;

    public async Task CopyAsync(string source, string destination, CancellationToken ct, Action<long>? copied = null)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        var buffer = new byte[BufferSize];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            total += read;
            copied?.Invoke(total);
        }
    }
}
