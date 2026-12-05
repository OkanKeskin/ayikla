using System.Text.Json;
using System.Text.Json.Serialization;
using Ayikla.Core.Actions;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// İşlem günlüğü (Bölüm 8.3): her işlem uygulama veri klasöründe bir JSON dosyası. Yazma atomiktir (geçici dosya +
/// yer değiştirme); günlük dosyaları hiçbir zaman silinmez, geri alınınca <see cref="ActionJournal.Undone"/> işaretlenir.
/// </summary>
public sealed class OperationJournalStore(string directory)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public void Save(ActionJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{journal.StartedUtc:yyyyMMdd-HHmmss}-{journal.Id:N}.json");
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, journal, Options);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Okunabilen tüm günlükler; bozuk dosyalar atlanır.</summary>
    public IReadOnlyList<ActionJournal> LoadAll()
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var journals = new List<ActionJournal>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<ActionJournal>(File.ReadAllText(file), Options) is { Steps: not null } journal
                    && journal.Id != Guid.Empty && Enum.IsDefined(journal.Mode)
                    && journal.Steps.All(s => s is not null && !string.IsNullOrWhiteSpace(s.Source) && Enum.IsDefined(s.Kind)))
                {
                    journals.Add(journal);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
            {
                // Bozuk ya da yarım günlük: geri alınacak işlem olarak sunulmaz.
            }
        }

        return journals;
    }
}
