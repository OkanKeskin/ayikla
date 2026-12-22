using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>İnceleme bulguları: ağ yolları, ortak sidecar, işlem ortasında günlük.</summary>
public class RobustnessTests : ActionTestBase
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Unexpected_trash_exception_is_reported_not_thrown()
    {
        // Ağ (UNC) yolunda DriveInfo ArgumentException fırlatıyordu: uygulama çöküyordu.
        Write("IMG_0001.CR2");
        Trash.Throws = () => new ArgumentException("UNC kök");

        var result = await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.MoveToTrash, None);

        Assert.Single(result.Failures);
        Assert.True(File.Exists(In("IMG_0001.CR2")));
    }

    [Fact]
    public async Task Xmp_undo_without_a_trash_sets_our_sidecar_aside_and_completes()
    {
        // Ağ sürücüsünde çöp yok: XMP geri alma her Ctrl+Z'de aynı adımda çöküyordu, işlem hiç geri alınamıyordu.
        Write("IMG_0001.CR2");
        var service = Service();
        var applied = await service.ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.TagXmp, None);
        Trash.Throws = () => new InvalidOperationException("Bu sürücüde çöp kutusu yok.");

        var undo = await service.UndoAsync(applied.Journal, None);

        Assert.Empty(undo.Failures);
        Assert.False(File.Exists(In("IMG_0001.xmp")));
        var aside = Assert.Single(Directory.GetFiles(Shoot, "IMG_0001.xmp.*"));
        Assert.Contains("xmp:Label=\"Red\"", File.ReadAllText(aside)); // bizim yazdığımız, silinmedi
        Assert.Null(service.LastUndoable([]));
    }

    [Fact]
    public async Task Rejecting_a_secondary_same_name_photo_leaves_the_raw_sidecar_alone()
    {
        // IMG_2.NEF + IMG_2.JPG çifti ve ayrı öğe IMG_2.HEIC: IMG_2.xmp NEF'in Lightroom düzenlemeleridir.
        Write("IMG_2.NEF");
        Write("IMG_2.JPG");
        Write("IMG_2.HEIC");
        File.WriteAllText(In("IMG_2.xmp"), XmpSidecar.Create(ActionKind.Recommend));
        var sidecar = File.ReadAllText(In("IMG_2.xmp"));
        var heic = new PhotoItem(null, In("IMG_2.HEIC"));

        await Service().ApplyAsync([Reject(heic)], ActionMode.MoveToRejectFolder, None);

        Assert.Equal(sidecar, File.ReadAllText(In("IMG_2.xmp")));
        Assert.True(File.Exists(In(AppConstants.RejectFolderName, "IMG_2.HEIC")));
        Assert.False(File.Exists(In(AppConstants.RejectFolderName, "IMG_2.xmp")));
    }

    [Fact]
    public async Task Tagging_a_secondary_same_name_photo_is_refused()
    {
        Write("IMG_2.NEF");
        Write("IMG_2.HEIC");
        File.WriteAllText(In("IMG_2.xmp"), XmpSidecar.Create(ActionKind.Recommend));
        var sidecar = File.ReadAllText(In("IMG_2.xmp"));

        var result = await Service().ApplyAsync([Reject(new PhotoItem(null, In("IMG_2.HEIC")))], ActionMode.TagXmp, None);

        Assert.Single(result.Failures);
        Assert.Equal(sidecar, File.ReadAllText(In("IMG_2.xmp"))); // RAW'ın sidecar'ı "elendi" olmadı
    }

    [Fact]
    public async Task Raw_owns_the_sidecar_even_with_a_same_name_image_beside_it()
    {
        Write("IMG_2.NEF");
        Write("IMG_2.HEIC");
        File.WriteAllText(In("IMG_2.xmp"), XmpSidecar.Create(ActionKind.Recommend));

        await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_2.NEF"), null))], ActionMode.MoveToRejectFolder, None);

        Assert.True(File.Exists(In(AppConstants.RejectFolderName, "IMG_2.xmp")));
    }

    [Fact]
    public async Task Journal_is_on_disk_while_the_operation_is_still_running()
    {
        // Pencere işlem ortasında kapatılırsa yapılanlar geri alınabilsin.
        Write("IMG_0001.CR2");
        Write("IMG_0002.CR2");
        var journaledSteps = -1;
        Trash.BeforeTrash = path =>
        {
            if (path.EndsWith("IMG_0002.CR2", StringComparison.Ordinal))
            {
                journaledSteps = new OperationJournalStore(JournalDirectory).LoadAll().SingleOrDefault()?.Steps.Count(s => !s.Pending) ?? 0;
            }
        };

        await Service().ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), null)), Reject(new PhotoItem(In("IMG_0002.CR2"), null))],
            ActionMode.MoveToTrash,
            None);

        Assert.Equal(1, journaledSteps);
    }

    [Fact]
    public async Task Locked_sidecar_reports_error_and_leaves_no_temp_file()
    {
        // Lightroom .xmp'yi açık tutarken etiketleme: hata raporlanır, çekim klasöründe artık dosya kalmaz.
        Write("IMG_0001.CR2");
        var original = XmpSidecar.Create(ActionKind.Recommend);
        File.WriteAllText(In("IMG_0001.xmp"), original);

        ActionResult result;
        using (new FileStream(In("IMG_0001.xmp"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.TagXmp, None);
        }

        Assert.Single(result.Failures);
        Assert.Equal(["IMG_0001.CR2", "IMG_0001.xmp"], Directory.GetFiles(Shoot).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(original, File.ReadAllText(In("IMG_0001.xmp")));
    }

    [Theory]
    [InlineData(ActionMode.MoveToRejectFolder)]
    [InlineData(ActionMode.MoveToTrash)]
    public async Task Sidecar_shared_by_two_raws_stays_with_the_kept_photo(ActionMode mode)
    {
        // Aşama 35: iki gövde aynı adı üretmiş (DSC_0001.NEF + DSC_0001.ARW). Elenen ARW, tutulan NEF'in yıldız ve
        // geliştirme ayarlarını yanında götürüyordu.
        Write("DSC_0001.NEF");
        Write("DSC_0001.ARW");
        File.WriteAllText(In("DSC_0001.xmp"), "<x/>");

        var result = await Service().ApplyAsync([Reject(new PhotoItem(In("DSC_0001.ARW"), null))], mode, None);

        Assert.Empty(result.Failures);
        Assert.False(File.Exists(In("DSC_0001.ARW")));
        Assert.True(File.Exists(In("DSC_0001.xmp")));
    }

    [Fact]
    public async Task Sidecar_shared_by_two_raws_follows_the_last_one()
    {
        Write("DSC_0001.NEF");
        Write("DSC_0001.ARW");
        File.WriteAllText(In("DSC_0001.xmp"), "<x/>");

        await Service().ApplyAsync(
            [Reject(new PhotoItem(In("DSC_0001.ARW"), null)), Reject(new PhotoItem(In("DSC_0001.NEF"), null))], ActionMode.MoveToRejectFolder, None);

        Assert.True(File.Exists(In(AppConstants.RejectFolderName, "DSC_0001.xmp")));
        Assert.False(File.Exists(In("DSC_0001.xmp")));
    }

    [Fact]
    public async Task Star_on_one_raw_is_written_when_its_same_name_twin_is_rejected()
    {
        // Aşama 35 incelemesi: yıldız önce işlenince diğer RAW hâlâ klasördeydi ve yıldız hata veriyordu.
        Write("DSC_0001.ARW");
        Write("DSC_0001.NEF");
        var star = new ActionRequest(new PhotoItem(In("DSC_0001.ARW"), null), ActionKind.Mark, [], new PhotoMark(4, ColorLabel.None));

        var result = await Service().ApplyAsync([star, Reject(new PhotoItem(In("DSC_0001.NEF"), null))], ActionMode.MoveToRejectFolder, None);

        Assert.Empty(result.Failures);
        Assert.Contains("Rating=\"4\"", File.ReadAllText(In("DSC_0001.xmp")));
    }

    [Fact]
    public async Task Sidecar_shared_by_two_raws_is_not_tagged()
    {
        Write("DSC_0001.NEF");
        Write("DSC_0001.ARW");

        var result = await Service().ApplyAsync([Reject(new PhotoItem(In("DSC_0001.ARW"), null))], ActionMode.TagXmp, None);

        Assert.Contains("DSC_0001.xmp", Assert.Single(result.Failures).Message);
        Assert.False(File.Exists(In("DSC_0001.xmp")));
    }
}
