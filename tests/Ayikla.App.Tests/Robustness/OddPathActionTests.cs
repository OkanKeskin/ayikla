using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;
using Ayikla.Infrastructure.Files;

namespace Ayikla.App.Tests.Robustness;

/// <summary>Türkçe karakterli, çok uzun ve salt okunur yollarda gerçek dosya işlemleri ve geri alma (Aşama 7.2, Task 1).</summary>
public sealed class OddPathActionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ayikla-oddpath").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true); // yalnızca testin geçici klasörü
    }

    private FileActionService Service() =>
        new(new OperationJournalStore(Path.Combine(_root, "günlük")), TrashServiceFactory.Create(), new DriveInfoProvider(), NullAppLog.Instance,
            journalInterval: TimeSpan.Zero);

    private static string WriteRandom(string path, int seed)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[8192];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task Move_and_undo_round_trip_on_unicode_long_and_readonly_paths()
    {
        var shoot = Path.Combine(_root, "Düğün ğüşiöçİı");
        var turkish = WriteRandom(Path.Combine(shoot, "Gelin çıkışı ŞÖ.JPG"), 1);
        var deep = shoot;
        while (deep.Length < 300)
        {
            deep = Path.Combine(deep, "çok-uzun-bir-klasör-adı-ğüş");
        }

        var longJpeg = WriteRandom(Path.Combine(deep, "uzun.JPG"), 2);
        var raw = WriteRandom(Path.Combine(shoot, "salt-okunur.CR2"), 3);
        var companion = WriteRandom(Path.Combine(shoot, "salt-okunur.JPG"), 4);
        File.SetAttributes(raw, FileAttributes.ReadOnly);
        File.SetAttributes(companion, FileAttributes.ReadOnly);
        var before = EndToEnd.Fingerprint(shoot);

        var items = (await new FileDiscoveryService().DiscoverAsync([shoot], CancellationToken.None)).Items;
        Assert.Equal(3, items.Count);
        var service = Service();
        var applied = await service.ApplyAsync(items.Select(i => new ActionRequest(i, ActionKind.Reject, [CullReason.Blurry])).ToList(),
            ActionMode.MoveToRejectFolder, CancellationToken.None);

        Assert.Empty(applied.Failures);
        Assert.Equal(3, applied.Processed);
        Assert.False(File.Exists(turkish));
        Assert.False(File.Exists(longJpeg));
        Assert.False(File.Exists(raw));

        var undone = await service.UndoAsync(applied.Journal, CancellationToken.None);

        Assert.Empty(undone.Failures);
        Assert.Equal(before, EndToEnd.Fingerprint(shoot));
    }

    [Fact(Skip = "Bulgu F1: Task 4")]
    public async Task Xmp_beside_a_readonly_sidecar_reports_error_and_touches_nothing()
    {
        var shoot = Path.Combine(_root, "Çekim");
        var jpeg = WriteRandom(Path.Combine(shoot, "kare.JPG"), 5);
        var sidecar = Path.Combine(shoot, "kare.xmp");
        File.WriteAllText(sidecar, "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta>");
        File.SetAttributes(sidecar, FileAttributes.ReadOnly);
        var before = EndToEnd.Fingerprint(shoot);

        var items = (await new FileDiscoveryService().DiscoverAsync([shoot], CancellationToken.None)).Items;
        var applied = await Service().ApplyAsync([new ActionRequest(Assert.Single(items), ActionKind.Reject, [CullReason.Blurry])],
            ActionMode.TagXmp, CancellationToken.None);

        Assert.Single(applied.Failures);
        Assert.Equal(new[] { "kare.JPG", "kare.xmp" }, Directory.GetFiles(shoot).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(before, EndToEnd.Fingerprint(shoot));
        Assert.True(File.Exists(jpeg));
    }
}
