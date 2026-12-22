using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>Aşama 29: yıldız puanı ve renk etiketi (Lightroom kısayolları; dosyaya yalnız "Uygula" ile yazılır).</summary>
public class PhotoMarkTests
{
    private static ReviewSession Session() => new(new ThresholdEngine());

    [Fact]
    public void Unmarked_photo_has_no_rating_or_label()
    {
        Assert.Equal(PhotoMark.None, Session().GetMark("a.NEF"));
    }

    [Fact]
    public void Rating_and_label_are_kept_independently()
    {
        var session = Session();

        session.SetRating("a.NEF", 4);
        session.ToggleLabel("A.nef", ColorLabel.Blue); // yol büyük / küçük harf duyarsız

        Assert.Equal(new PhotoMark(4, ColorLabel.Blue), session.GetMark("a.NEF"));
        Assert.Equal(1, session.PendingMarkCount);
    }

    [Fact]
    public void Same_label_again_removes_it_and_zero_removes_the_rating()
    {
        var session = Session();
        session.SetRating("a.NEF", 3);
        session.ToggleLabel("a.NEF", ColorLabel.Red);

        session.ToggleLabel("a.NEF", ColorLabel.Red);
        session.SetRating("a.NEF", 0);

        Assert.Equal(PhotoMark.None, session.GetMark("a.NEF"));
        Assert.Equal(0, session.PendingMarkCount);
    }

    [Fact]
    public void Another_label_replaces_the_current_one()
    {
        var session = Session();
        session.ToggleLabel("a.NEF", ColorLabel.Red);

        session.ToggleLabel("a.NEF", ColorLabel.Green);

        Assert.Equal(ColorLabel.Green, session.GetMark("a.NEF").Label);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Rating_outside_zero_to_five_is_refused(int rating)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Session().SetRating("a.NEF", rating));
    }

    private static int _counter;

    private static PhotoItem Item() => new($@"C:\cekim\IMG_{Interlocked.Increment(ref _counter):D5}.CR3", null);

    private static ActionRequest Mark(int rating, ColorLabel label = ColorLabel.None) =>
        new(Item(), ActionKind.Mark, [], new PhotoMark(rating, label));

    [Fact]
    public void Confirmation_mentions_ratings_written_with_xmp_in_move_mode()
    {
        List<ActionRequest> requests = [new(Item(), ActionKind.Reject, [CullReason.Blurry]), Mark(3), Mark(0, ColorLabel.Red)];

        Assert.Equal(
            "1 fotoğraf _Elenenler klasörüne taşınacak (1 bulanık); 2 fotoğrafa yıldız / renk etiketi XMP ile yazılacak. Devam edilsin mi?",
            ConfirmationText.Format(requests, ActionMode.MoveToRejectFolder));
    }

    [Fact]
    public void Confirmation_with_only_ratings_says_files_are_untouched()
    {
        Assert.Equal(
            "2 fotoğrafa yıldız / renk etiketi XMP ile yazılacak. Dosyalara dokunulmaz. Devam edilsin mi?",
            ConfirmationText.Format([Mark(5), Mark(1)], ActionMode.MoveToTrash));
    }

    [Fact]
    public void Confirmation_in_xmp_mode_lists_ratings_with_rejects()
    {
        Assert.Equal(
            "1 fotoğraf XMP ile \"elendi\" olarak etiketlenecek (1 elle); 1 fotoğrafa yıldız / renk etiketi yazılacak. Dosyalara dokunulmaz. Devam edilsin mi?",
            ConfirmationText.Format([new(Item(), ActionKind.Reject, []), Mark(2)], ActionMode.TagXmp));
    }
}
