using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

public class TrashModeTests : ActionTestBase
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Trash_then_undo_restores_files_byte_for_byte()
    {
        var raw = Write("IMG_0001.CR2");
        var jpg = Write("IMG_0001.JPG");
        File.WriteAllText(In("IMG_0001.xmp"), XmpSidecar.Create(ActionKind.Recommend));
        var xmp = File.ReadAllBytes(In("IMG_0001.xmp"));
        var service = Service();

        var result = await service.ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), In("IMG_0001.JPG")), CullReason.Dark)],
            ActionMode.MoveToTrash,
            None);

        Assert.Empty(result.Failures);
        Assert.Equal(3, Trash.Trashed.Count);
        Assert.All(result.Journal.Steps, s => Assert.Equal(JournalStepKind.Trashed, s.Kind));
        Assert.False(File.Exists(In("IMG_0001.CR2")));

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Empty(undo.Failures);
        Assert.Equal(raw, File.ReadAllBytes(In("IMG_0001.CR2")));
        Assert.Equal(jpg, File.ReadAllBytes(In("IMG_0001.JPG")));
        Assert.Equal(xmp, File.ReadAllBytes(In("IMG_0001.xmp")));
    }

    [Fact]
    public async Task Pair_is_not_split_when_one_file_cannot_be_trashed()
    {
        var raw = Write("IMG_0001.CR2");
        Write("IMG_0001.JPG");
        Trash.FailOn = path => path.EndsWith(".JPG", StringComparison.OrdinalIgnoreCase);

        var result = await Service().ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), In("IMG_0001.JPG")))],
            ActionMode.MoveToTrash,
            None);

        Assert.Single(result.Failures);
        Assert.Empty(result.Journal.Steps);
        Assert.Equal(raw, File.ReadAllBytes(In("IMG_0001.CR2"))); // çöpe giden RAW geri yüklendi
    }

    [Fact]
    public async Task Undo_does_not_restore_over_a_new_file()
    {
        Write("IMG_0001.CR2");
        var service = Service();
        var result = await service.ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.MoveToTrash, None);
        File.WriteAllText(In("IMG_0001.CR2"), "yeni");

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Single(undo.Failures);
        Assert.Equal("yeni", File.ReadAllText(In("IMG_0001.CR2")));
    }

    [Fact]
    public async Task Undo_restores_all_trashed_files_in_one_batch()
    {
        // Aşama 22: her dosya ayrı geri yükleniyordu; Windows'ta her biri çöpün tamamını geziyordu (yüzlerce karede dakikalar).
        var originals = Enumerable.Range(1, 3).Select(i => (Raw: Write($"IMG_000{i}.CR2"), Jpg: Write($"IMG_000{i}.JPG"))).ToList();
        var service = Service();
        var result = await service.ApplyAsync(
            Enumerable.Range(1, 3).Select(i => Reject(new PhotoItem(In($"IMG_000{i}.CR2"), In($"IMG_000{i}.JPG")))).ToList(),
            ActionMode.MoveToTrash,
            None);

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Empty(undo.Failures);
        Assert.Equal(6, undo.Restored);
        Assert.Equal([6], Trash.RestoreAllBatches);
        for (var i = 1; i <= 3; i++)
        {
            Assert.Equal(originals[i - 1].Raw, File.ReadAllBytes(In($"IMG_000{i}.CR2")));
            Assert.Equal(originals[i - 1].Jpg, File.ReadAllBytes(In($"IMG_000{i}.JPG")));
        }
    }

    [Fact]
    public async Task One_file_missing_from_the_trash_is_reported_and_the_rest_come_back()
    {
        Write("IMG_0001.CR2");
        var second = Write("IMG_0002.CR2");
        var service = Service();
        var result = await service.ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), null)), Reject(new PhotoItem(In("IMG_0002.CR2"), null))],
            ActionMode.MoveToTrash,
            None);
        var emptied = result.Journal.Steps.Single(s => s.Source == In("IMG_0001.CR2")).Destination!;
        File.Move(emptied, emptied + ".bosaltildi"); // kullanıcı çöpten kalıcı sildi

        var undo = await service.UndoAsync(result.Journal, None);

        var failure = Assert.Single(undo.Failures);
        Assert.Equal(In("IMG_0001.CR2"), failure.Path);
        Assert.Equal("Çöpte yok.", failure.Message);
        Assert.Equal(1, undo.Restored);
        Assert.Equal(second, File.ReadAllBytes(In("IMG_0002.CR2")));
    }

    [Fact]
    public async Task Undo_still_refuses_to_restore_over_a_new_file_in_a_batch()
    {
        Write("IMG_0001.CR2");
        var second = Write("IMG_0002.CR2");
        var service = Service();
        var result = await service.ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), null)), Reject(new PhotoItem(In("IMG_0002.CR2"), null))],
            ActionMode.MoveToTrash,
            None);
        File.WriteAllText(In("IMG_0001.CR2"), "yeni");

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Equal("yeni", File.ReadAllText(In("IMG_0001.CR2")));
        Assert.Equal(In("IMG_0001.CR2"), Assert.Single(undo.Failures).Path);
        Assert.Equal(second, File.ReadAllBytes(In("IMG_0002.CR2")));
        Assert.Equal([1], Trash.RestoreAllBatches);
    }
}
