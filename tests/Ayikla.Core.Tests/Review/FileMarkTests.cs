using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>Aşama 36: dosyadaki yıldız / renk taban, kullanıcının değişikliği onun üstünde.</summary>
public class FileMarkTests
{
    private static readonly PhotoMark Four = new(4, ColorLabel.Blue);

    private static ReviewSession Session()
    {
        var session = new ReviewSession(new ThresholdEngine());
        session.SetFileMarks(new Dictionary<string, PhotoMark> { ["a"] = Four });
        return session;
    }

    [Fact]
    public void File_marks_are_shown_but_not_pending()
    {
        var session = Session();

        Assert.Equal(Four, session.GetMark("A"));
        Assert.Equal(0, session.PendingMarkCount);
        Assert.False(session.HasPendingMark("a"));
    }

    [Fact]
    public void Changing_and_restoring_a_file_mark()
    {
        var session = Session();

        session.SetRating("a", 0);
        session.ToggleLabel("a", ColorLabel.Blue);
        Assert.Equal(PhotoMark.None, session.GetMark("a"));
        Assert.True(session.HasPendingMark("a"));

        session.SetRating("a", 4);
        session.ToggleLabel("a", ColorLabel.Blue);
        Assert.Equal(0, session.PendingMarkCount); // dosyadakiyle aynı: yazılacak bir şey yok
    }

    [Fact]
    public void Rereading_the_files_keeps_unwritten_changes_and_drops_written_ones()
    {
        var session = Session();
        session.SetRating("a", 5);
        session.SetRating("b", 2);

        session.SetFileMarks(new Dictionary<string, PhotoMark> { ["a"] = Four with { Rating = 5 } });

        Assert.False(session.HasPendingMark("a"));
        Assert.True(session.HasPendingMark("b"));
        Assert.Equal(2, session.GetMark("b").Rating);
    }

    [Fact]
    public void Confirmation_names_removed_marks_separately()
    {
        ActionRequest Mark(PhotoMark mark) => new(new PhotoItem(null, @"C:\c\a.jpg"), ActionKind.Mark, [], mark, OnFile: Four);

        var text = ConfirmationText.Format([Mark(new PhotoMark(5, ColorLabel.Blue)), Mark(PhotoMark.None)], ActionMode.TagXmp);

        Assert.Equal("1 fotoğrafa yıldız / renk etiketi yazılacak; 1 fotoğrafın yıldız / renk etiketi kaldırılacak. Dosyalara dokunulmaz. Devam edilsin mi?", text);
    }

    [Fact]
    public void Late_file_marks_do_not_turn_untouched_fields_into_removals()
    {
        // Aşama 37 incelemesi: JPEG'in içi arka planda okunur; o bitmeden verilen yıldız rengi, renk de yıldızı silmemeli.
        var session = new ReviewSession(new ThresholdEngine());
        session.SetRating("a", 3);
        session.ToggleLabel("b", ColorLabel.Red);

        session.SetFileMarks(new Dictionary<string, PhotoMark> { ["a"] = Four, ["b"] = Four });

        Assert.Equal(new PhotoMark(3, ColorLabel.Blue), session.GetMark("a"));
        Assert.Equal(new PhotoMark(4, ColorLabel.Red), session.GetMark("b"));
    }
}
