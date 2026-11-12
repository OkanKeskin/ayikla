using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Actions;

public class ConfirmationTextTests
{
    private static int _counter;

    private static ActionRequest Reject(params CullReason[] reasons) =>
        new(new PhotoItem($@"C:\cekim\IMG_{Interlocked.Increment(ref _counter):D5}.CR3", null), ActionKind.Reject, reasons);

    private static ActionRequest Recommend() =>
        new(new PhotoItem($@"C:\cekim\IMG_{Interlocked.Increment(ref _counter):D5}.CR3", null), ActionKind.Recommend, []);

    private static List<ActionRequest> Many(int count, params CullReason[] reasons) =>
        Enumerable.Range(0, count).Select(_ => Reject(reasons)).ToList();

    [Fact]
    public void Matches_the_spec_example_for_moving()
    {
        var requests = Many(87, CullReason.Blurry)
            .Concat(Many(31, CullReason.Dark))
            .Concat(Many(25, CullReason.ClosedEyes))
            .ToList();

        Assert.Equal(
            "143 fotoğraf _Elenenler klasörüne taşınacak (87 bulanık, 31 karanlık, 25 göz kapalı). Devam edilsin mi?",
            ConfirmationText.Format(requests, ActionMode.MoveToRejectFolder));
    }

    [Fact]
    public void A_photo_with_several_reasons_is_counted_once_under_its_first_reason()
    {
        // Sebep sırası: bulanık, karanlık, patlak, göz kapalı, benzer — verilen sıradan bağımsız.
        List<ActionRequest> requests = [Reject(CullReason.Dark, CullReason.Blurry), Reject(CullReason.Dark)];

        Assert.Equal(
            "2 fotoğraf _Elenenler klasörüne taşınacak (1 bulanık, 1 karanlık). Devam edilsin mi?",
            ConfirmationText.Format(requests, ActionMode.MoveToRejectFolder));
    }

    [Fact]
    public void Manually_rejected_photos_are_counted_as_manual()
    {
        List<ActionRequest> requests = [Reject(CullReason.Bright), Reject(), Reject()];

        Assert.Equal(
            "3 fotoğraf çöp kutusuna gönderilecek (1 patlak, 2 elle). Devam edilsin mi?",
            ConfirmationText.Format(requests, ActionMode.MoveToTrash));
    }

    [Fact]
    public void Xmp_mentions_green_labels_for_recommended_frames()
    {
        List<ActionRequest> requests = [.. Many(4, CullReason.Similar), Recommend(), Recommend()];

        Assert.Equal(
            "4 fotoğraf XMP ile \"elendi\" olarak etiketlenecek (4 benzer); 2 önerilen kare yeşil etiket alacak. Dosyalara dokunulmaz. Devam edilsin mi?",
            ConfirmationText.Format(requests, ActionMode.TagXmp));
    }

    [Fact]
    public void Xmp_without_recommended_frames_omits_that_part()
    {
        Assert.Equal(
            "1 fotoğraf XMP ile \"elendi\" olarak etiketlenecek (1 bulanık). Dosyalara dokunulmaz. Devam edilsin mi?",
            ConfirmationText.Format([Reject(CullReason.Blurry)], ActionMode.TagXmp));
    }

    [Fact]
    public void Large_counts_use_turkish_thousands_separator()
    {
        Assert.StartsWith("1.204 fotoğraf _Elenenler", ConfirmationText.Format(Many(1204, CullReason.Blurry), ActionMode.MoveToRejectFolder));
    }
}
