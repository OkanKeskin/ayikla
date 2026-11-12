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
}
