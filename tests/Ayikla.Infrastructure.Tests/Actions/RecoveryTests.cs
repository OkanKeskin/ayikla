using System.Security.Cryptography;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

public sealed class RecoveryTests : ActionTestBase
{
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private ActionJournal Save(JournalStep step)
    {
        var action = new ActionJournal(Guid.NewGuid(), DateTime.UtcNow, ActionMode.MoveToRejectFolder, [step], false, InProgress: true);
        new OperationJournalStore(JournalDirectory).Save(action);
        return action;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Crash_before_or_after_move_is_recovered_without_losing_content(bool moved)
    {
        var bytes = Write("a.CR2");
        var source = In("a.CR2");
        var target = In("_Elenenler", "a.CR2");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Save(new JournalStep(JournalStepKind.Moved, source, target, null, null, DateTime.UtcNow, true, Hash(bytes)));
        if (moved) File.Move(source, target);

        var service = Service();
        var result = await service.UndoAsync(Assert.Single(service.Interrupted()), CancellationToken.None);
        Assert.Empty(result.Failures);
        Assert.Equal(bytes, File.ReadAllBytes(source));
        Assert.Empty(service.Interrupted());
        Assert.Null(service.LastUndoable([]));
    }

    [Fact]
    public async Task Recovery_does_not_move_an_unrelated_replacement_destination()
    {
        var bytes = Write("a.CR2");
        var source = In("a.CR2");
        var target = In("moved.CR2");
        var action = Save(new JournalStep(JournalStepKind.Moved, source, target, null, null, DateTime.UtcNow, true, Hash(bytes)));
        File.Move(source, In("elsewhere.CR2"));
        File.WriteAllText(target, "another photo");
        var result = await Service().UndoAsync(action, CancellationToken.None);
        Assert.Single(result.Failures);
        Assert.Equal("another photo", File.ReadAllText(target));
        Assert.False(File.Exists(source));
        Assert.Single(Service().Interrupted());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Xmp_intent_recovers_before_and_after_write(bool written)
    {
        var previous = XmpSidecar.Create(ActionKind.Recommend);
        var next = XmpSidecar.Create(ActionKind.Reject);
        var source = In("a.xmp");
        File.WriteAllText(source, written ? next : previous);
        var action = Save(new JournalStep(JournalStepKind.XmpUpdated, source, null, previous, next, DateTime.UtcNow, true));
        var result = await Service().UndoAsync(action, CancellationToken.None);
        Assert.Empty(result.Failures);
        Assert.Equal(previous, File.ReadAllText(source));
        Assert.Empty(Service().Interrupted());
    }

    [Fact]
    public async Task Trash_failure_after_side_effect_retains_recoverable_intent()
    {
        var bytes = Write("a.CR2");
        Trash.BeforeTrash = path =>
        {
            File.Move(path, In("unexpected-trash.CR2"));
            throw new IOException("Shell completed the move but failed to return a receipt.");
        };
        var result = await Service().ApplyAsync([Reject(new PhotoItem(In("a.CR2"), null))], ActionMode.MoveToTrash, CancellationToken.None);
        Assert.Single(result.Failures);
        var recoverable = Assert.Single(result.Journal.Steps);
        Assert.Equal(JournalStepKind.Trashed, recoverable.Kind);
        Assert.Equal(Hash(bytes), recoverable.SourceSha256);
        Assert.NotNull(Service().LastUndoable([]));
        Assert.Equal(bytes, File.ReadAllBytes(In("unexpected-trash.CR2")));
    }

    [Fact]
    public async Task Failed_write_clears_persisted_intent()
    {
        Write("a.CR2");
        var path = In("a.xmp");
        File.WriteAllText(path, XmpSidecar.Create(ActionKind.Recommend));
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var result = await Service().ApplyAsync([Reject(new PhotoItem(In("a.CR2"), null))], ActionMode.TagXmp, CancellationToken.None);
            Assert.Single(result.Failures);
            Assert.Empty(Service().Interrupted());
            Assert.Null(Service().LastUndoable([]));
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    [Fact]
    public async Task Interrupted_undo_recognizes_already_restored_files()
    {
        var bytes = Write("a.CR2");
        var action = Save(new JournalStep(JournalStepKind.Moved, In("a.CR2"), In("moved.CR2"), null, null,
            DateTime.UtcNow, SourceSha256: Hash(bytes))) with { UndoInProgress = true };
        new OperationJournalStore(JournalDirectory).Save(action);
        var result = await Service().UndoAsync(action, CancellationToken.None);
        Assert.Empty(result.Failures);
        Assert.Equal(bytes, File.ReadAllBytes(In("a.CR2")));
        Assert.Empty(Service().Interrupted());
    }

    [Fact]
    public async Task Intent_is_on_disk_before_trash_touches_a_photo()
    {
        Write("a.CR2");
        var observed = false;
        Trash.BeforeTrash = _ =>
        {
            var action = Assert.Single(new OperationJournalStore(JournalDirectory).LoadAll());
            Assert.True(action.InProgress);
            Assert.True(Assert.Single(action.Steps).Pending);
            observed = true;
        };
        var result = await Service().ApplyAsync([Reject(new PhotoItem(In("a.CR2"), null))], ActionMode.MoveToTrash, CancellationToken.None);
        Assert.True(observed);
        Assert.Empty(result.Failures);
        Assert.False(result.Journal.InProgress);
        Assert.False(Assert.Single(result.Journal.Steps).Pending);
    }
}
