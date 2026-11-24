using Ayikla.Core.Actions;

namespace Ayikla.Core.Tests.Actions;

public class ActionJournalTests
{
    private static ActionJournal Journal(params string[] sources) => new(
        Guid.NewGuid(),
        DateTime.UtcNow,
        ActionMode.MoveToRejectFolder,
        sources.Select(s => new JournalStep(JournalStepKind.Moved, s, s + ".x", null, null, DateTime.UtcNow)).ToList(),
        false);

    [Fact]
    public void Journal_is_within_the_folder_it_acted_in()
    {
        // Aşama 18: geri alma açık klasörle sınırlı; başka klasördeki işlem sessizce geri alınmaz.
        var journal = Journal(@"C:\Çekim\Düğün\IMG_1.CR2");

        Assert.True(journal.IsWithin([@"C:\Çekim\Düğün"]));
        Assert.True(journal.IsWithin([@"C:\Çekim"])); // alt klasör de kapsanır
        Assert.True(journal.IsWithin([@"c:\çekim\düğün\"])); // büyük / küçük harf ve sondaki ayraç
        Assert.False(journal.IsWithin([@"C:\Çekim\Düğün2"])); // önek ama başka klasör
        Assert.False(journal.IsWithin([@"D:\Başka"]));
    }

    [Fact]
    public void Folder_is_the_directory_of_the_first_step()
    {
        Assert.Equal(@"C:\Çekim\Düğün", Journal(@"C:\Çekim\Düğün\IMG_1.CR2").Folder);
        Assert.Null(new ActionJournal(Guid.NewGuid(), DateTime.UtcNow, ActionMode.TagXmp, [], false).Folder);
    }

    [Fact]
    public void Drive_root_contains_its_journals()
    {
        // Son inceleme: "D:\" kökü açıkken TrimEndingDirectorySeparator kökü değiştirmiyor, "D:\\" ile hiçbir yol eşleşmiyordu.
        Assert.True(Journal(@"D:\Çekim\IMG_1.CR2").IsWithin([@"D:\"]));
        Assert.True(Journal(@"D:\IMG_1.CR2").IsWithin([@"D:\"]));
        Assert.False(Journal(@"E:\IMG_1.CR2").IsWithin([@"D:\"]));
    }
}
