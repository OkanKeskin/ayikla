using System.Globalization;
using Ayikla.Core;

namespace Ayikla.App.Services;

/// <summary>Günlük dosyası: %LocalAppData%/Ayikla/logs/ayikla-yyyyMMdd.log (ekleme modunda).</summary>
public sealed class FileAppLog(string directory) : IAppLog
{
    private readonly object _gate = new();

    public void Info(string message) => Write("BİLGİ", message, null);

    public void Warn(string message, Exception? exception = null) => Write("UYARI", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        var now = DateTime.Now;
        var line = $"{now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{level}] {message}";
        if (exception is not null)
        {
            line += $" | {exception.GetType().Name}: {exception.Message}";
        }

        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, $"ayikla-{now:yyyyMMdd}.log"), line + Environment.NewLine);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Günlük yazılamıyorsa uygulama çalışmaya devam eder.
        }
    }
}
