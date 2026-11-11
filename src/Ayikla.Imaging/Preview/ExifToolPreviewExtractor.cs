using System.Diagnostics;
using System.Text;
using Ayikla.Core.Imaging;

namespace Ayikla.Imaging.Preview;

/// <summary>
/// LibRaw başarısız olduğunda yedek: önce <c>-b -JpgFromRaw</c>, sonra <c>-b -PreviewImage</c> (Bölüm 7.1).
/// Argümanlar komut satırından değil standart girişten UTF-8 olarak verilir (<c>-@ -</c>); böylece
/// Türkçe karakterli yollar Windows kod sayfasına takılmaz ve diske geçici dosya yazılmaz.
/// </summary>
public sealed class ExifToolPreviewExtractor(string exifToolPath) : IPreviewExtractor
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly string[] Tags = ["-JpgFromRaw", "-PreviewImage"];

    public async Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            throw new PreviewExtractionException("Dosya bulunamadı.", isTransient: true);
        }

        foreach (var tag in Tags)
        {
            var bytes = await RunAsync(path, tag, ct).ConfigureAwait(false);
            if (bytes.Length > 0 && JpegInfo.TryReadSize(bytes, out var width, out var height))
            {
                return new PreviewImage(bytes, width, height, PreviewSource.ExifTool);
            }
        }

        throw new PreviewExtractionException("ExifTool dosyada önizleme bulamadı.");
    }

    private async Task<byte[]> RunAsync(string path, string tag, CancellationToken ct)
    {
        var start = new ProcessStartInfo(exifToolPath)
        {
            ArgumentList = { "-@", "-" },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new PreviewExtractionException($"ExifTool başlatılamadı: {ex.Message}", ex, isTransient: true);
        }

        try
        {
            await process.StandardInput.WriteAsync($"-charset\nfilename=utf8\n-b\n{tag}\n{path}\n").ConfigureAwait(false);
            process.StandardInput.Close();

            using var output = new MemoryStream();
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token).ConfigureAwait(false);
            await stderr.ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return output.ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new PreviewExtractionException("ExifTool zaman aşımına uğradı.", isTransient: true);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
