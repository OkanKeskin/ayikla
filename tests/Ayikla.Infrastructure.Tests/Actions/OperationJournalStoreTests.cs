using Ayikla.Core.Actions;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

public class OperationJournalStoreTests : ActionTestBase
{
    [Fact]
    public void Roundtrips_every_field()
    {
        var store = new OperationJournalStore(JournalDirectory);
        var at = new DateTime(2026, 11, 12, 21, 30, 15, DateTimeKind.Utc);
        var journal = new ActionJournal(
            Guid.NewGuid(),
            at,
            ActionMode.TagXmp,
            [
                new JournalStep(JournalStepKind.Moved, @"C:\Çekim\IMG_1.CR2", @"C:\Çekim\_Elenenler\IMG_1.CR2", null, null, at),
                new JournalStep(JournalStepKind.XmpUpdated, @"C:\Çekim\IMG_2.xmp", null, "<eski/>", "<yeni/>", at.AddSeconds(1)),
            ],
            Undone: false);

        store.Save(journal);
        var loaded = Assert.Single(store.LoadAll());

        Assert.Equal(journal.Id, loaded.Id);
        Assert.Equal(journal.StartedUtc, loaded.StartedUtc);
        Assert.Equal(DateTimeKind.Utc, loaded.StartedUtc.Kind);
        Assert.Equal(journal.Mode, loaded.Mode);
        Assert.Equal(journal.Steps, loaded.Steps);
        Assert.False(loaded.Undone);
    }

    [Fact]
    public void Saving_again_replaces_the_same_journal()
    {
        var store = new OperationJournalStore(JournalDirectory);
        var journal = new ActionJournal(Guid.NewGuid(), DateTime.UtcNow, ActionMode.MoveToRejectFolder, [], false);

        store.Save(journal);
        store.Save(journal with { Undone = true });

        Assert.True(Assert.Single(store.LoadAll()).Undone);
    }

    [Fact]
    public void Valid_json_with_missing_journal_fields_does_not_break_startup()
    {
        Directory.CreateDirectory(JournalDirectory);
        File.WriteAllText(Path.Combine(JournalDirectory, "empty.json"), "{}");
        File.WriteAllText(Path.Combine(JournalDirectory, "null.json"), "null");
        Assert.Empty(new OperationJournalStore(JournalDirectory).LoadAll());
        Assert.Null(Service().LastUndoable([]));
        Assert.Empty(Service().Interrupted());
    }

    [Fact]
    public void Older_journals_without_recovery_fields_remain_undoable()
    {
        Directory.CreateDirectory(JournalDirectory);
        File.WriteAllText(Path.Combine(JournalDirectory, "old.json"),
            """
            {"Id":"ef2bb62d-73b0-4d4f-9c09-d79e276f2455","StartedUtc":"2026-01-01T00:00:00Z",
            "Mode":"MoveToRejectFolder","Steps":[{"Kind":"Moved","Source":"a.jpg","Destination":"b.jpg",
            "PreviousContent":null,"WrittenContent":null,"AtUtc":"2026-01-01T00:00:00Z"}],"Undone":false}
            """);
        var action = Assert.Single(new OperationJournalStore(JournalDirectory).LoadAll());
        Assert.False(action.InProgress);
        Assert.False(action.UndoInProgress);
        Assert.False(Assert.Single(action.Steps).Pending);
        Assert.NotNull(Service().LastUndoable([]));
    }

    [Fact]
    public void Corrupt_journal_files_are_ignored()
    {
        var store = new OperationJournalStore(JournalDirectory);
        Directory.CreateDirectory(JournalDirectory);
        File.WriteAllText(Path.Combine(JournalDirectory, "bozuk.json"), "{ yarım");

        Assert.Empty(store.LoadAll());
    }
}
