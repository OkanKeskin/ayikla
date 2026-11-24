using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

public class FileActionServiceTests : ActionTestBase
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Move_then_undo_restores_files_byte_for_byte()
    {
        // Bölüm 11: taşı → geri al döngüsü sonrası dosyalar ve içerikleri birebir aynı.
        var raw = Write("IMG_0001.CR2");
        var jpg = Write("IMG_0001.JPG");
        File.WriteAllText(In("IMG_0001.xmp"), XmpSidecar.Create(ActionKind.Recommend));
        var xmp = File.ReadAllBytes(In("IMG_0001.xmp"));
        var keep = Write("IMG_0002.CR2");
        var item = new PhotoItem(In("IMG_0001.CR2"), In("IMG_0001.JPG"));
        var service = Service();

        var result = await service.ApplyAsync([Reject(item, CullReason.Blurry)], ActionMode.MoveToRejectFolder, None);

        Assert.Empty(result.Failures);
        Assert.Equal(1, result.Processed);
        Assert.False(File.Exists(In("IMG_0001.CR2")));
        Assert.Equal(raw, File.ReadAllBytes(In(AppConstants.RejectFolderName, "IMG_0001.CR2")));
        Assert.Equal(jpg, File.ReadAllBytes(In(AppConstants.RejectFolderName, "IMG_0001.JPG")));
        Assert.Equal(xmp, File.ReadAllBytes(In(AppConstants.RejectFolderName, "IMG_0001.xmp")));
        Assert.Equal(3, result.Journal.Steps.Count);

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Empty(undo.Failures);
        Assert.Equal(3, undo.Restored);
        Assert.Equal(raw, File.ReadAllBytes(In("IMG_0001.CR2")));
        Assert.Equal(jpg, File.ReadAllBytes(In("IMG_0001.JPG")));
        Assert.Equal(xmp, File.ReadAllBytes(In("IMG_0001.xmp")));
        Assert.Equal(keep, File.ReadAllBytes(In("IMG_0002.CR2")));
        Assert.Empty(Directory.GetFiles(In(AppConstants.RejectFolderName)));
        Assert.Null(service.LastUndoable([]));
    }

    [Fact]
    public async Task Last_undoable_is_limited_to_the_open_folders()
    {
        // Aşama 18: B klasörü açıkken Ctrl+Z, A klasöründeki daha yeni işlemi geri almamalı.
        Directory.CreateDirectory(In("A"));
        Directory.CreateDirectory(In("B"));
        Write(Path.Combine("B", "IMG_0002.CR2"));
        Write(Path.Combine("A", "IMG_0001.CR2"));
        var service = Service();
        var inB = await service.ApplyAsync([Reject(new PhotoItem(In("B", "IMG_0002.CR2"), null))], ActionMode.MoveToRejectFolder, None);
        await Task.Delay(20);
        var inA = await service.ApplyAsync([Reject(new PhotoItem(In("A", "IMG_0001.CR2"), null))], ActionMode.MoveToRejectFolder, None);

        Assert.Equal(inB.Journal.Id, service.LastUndoable([In("B")])?.Id);
        Assert.Equal(inA.Journal.Id, service.LastUndoable([In("A")])?.Id);
        Assert.Equal(inA.Journal.Id, service.LastUndoable([])?.Id); // klasör açık değil: en son işlem
        Assert.Null(service.LastUndoable([In("C")]));
    }

    [Fact]
    public async Task Name_clash_in_reject_folder_gets_a_shared_suffix()
    {
        Directory.CreateDirectory(In(AppConstants.RejectFolderName));
        File.WriteAllText(In(AppConstants.RejectFolderName, "IMG_0001.CR2"), "eski");
        Write("IMG_0001.CR2");
        Write("IMG_0001.JPG");

        await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), In("IMG_0001.JPG")))], ActionMode.MoveToRejectFolder, None);

        Assert.Equal("eski", File.ReadAllText(In(AppConstants.RejectFolderName, "IMG_0001.CR2")));
        Assert.True(File.Exists(In(AppConstants.RejectFolderName, "IMG_0001_1.CR2")));
        Assert.True(File.Exists(In(AppConstants.RejectFolderName, "IMG_0001_1.JPG")));
    }

    [Fact]
    public async Task Undo_skips_occupied_original_path()
    {
        Write("IMG_0001.CR2");
        var other = Write("IMG_0002.CR2");
        var service = Service();
        var result = await service.ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), null)), Reject(new PhotoItem(In("IMG_0002.CR2"), null))],
            ActionMode.MoveToRejectFolder,
            None);
        File.WriteAllText(In("IMG_0001.CR2"), "yeni dosya"); // kullanıcı aynı adla yeni dosya koydu

        var undo = await service.UndoAsync(result.Journal, None);

        var failure = Assert.Single(undo.Failures);
        Assert.Equal(In("IMG_0001.CR2"), failure.Path);
        Assert.Equal("yeni dosya", File.ReadAllText(In("IMG_0001.CR2")));
        Assert.True(File.Exists(In(AppConstants.RejectFolderName, "IMG_0001.CR2")));
        Assert.Equal(other, File.ReadAllBytes(In("IMG_0002.CR2")));
    }

    [Fact]
    public async Task Partial_failure_journals_only_successes()
    {
        Write("IMG_0001.CR2");
        Write("IMG_0001.JPG");
        Write("IMG_0002.CR2");
        var pair = new PhotoItem(In("IMG_0001.CR2"), In("IMG_0001.JPG"));
        var service = Service();

        ActionResult result;
        using (new FileStream(In("IMG_0001.JPG"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await service.ApplyAsync([Reject(pair), Reject(new PhotoItem(In("IMG_0002.CR2"), null))], ActionMode.MoveToRejectFolder, None);
        }

        // Çiftin JPEG'i kilitli: çift bölünmez, RAW yerinde kalır; diğer kare taşınır.
        Assert.Single(result.Failures);
        Assert.True(File.Exists(In("IMG_0001.CR2")));
        Assert.True(File.Exists(In("IMG_0001.JPG")));
        var step = Assert.Single(result.Journal.Steps);
        Assert.Equal(In("IMG_0002.CR2"), step.Source);

        var undo = await service.UndoAsync(result.Journal, None);
        Assert.Equal(1, undo.Restored);
        Assert.True(File.Exists(In("IMG_0002.CR2")));
    }

    [Fact]
    public async Task Xmp_mode_creates_red_and_green_sidecars_and_undo_trashes_them()
    {
        var raw = Write("IMG_0001.CR2");
        Write("IMG_0002.CR2");
        var service = Service();

        var result = await service.ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), null)), Recommend(new PhotoItem(In("IMG_0002.CR2"), null))],
            ActionMode.TagXmp,
            None);

        Assert.Contains("xmp:Label=\"Red\"", File.ReadAllText(In("IMG_0001.xmp")));
        Assert.Contains("xmp:Label=\"Green\"", File.ReadAllText(In("IMG_0002.xmp")));
        Assert.Equal(raw, File.ReadAllBytes(In("IMG_0001.CR2"))); // dosyaya dokunulmaz
        Assert.All(result.Journal.Steps, s => Assert.Equal(JournalStepKind.XmpCreated, s.Kind));

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Empty(undo.Failures);
        Assert.False(File.Exists(In("IMG_0001.xmp")));
        Assert.Equal([In("IMG_0002.xmp"), In("IMG_0001.xmp")], Trash.Trashed); // silinmez, çöpe; ters sırayla
    }

    [Fact]
    public async Task Xmp_mode_merges_existing_sidecar_and_undo_restores_it()
    {
        Write("IMG_0001.CR2");
        const string original = """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/" xmp:Rating="3" crs:Exposure2012="+0.35"/></rdf:RDF></x:xmpmeta>""";
        File.WriteAllText(In("IMG_0001.xmp"), original);
        var service = Service();

        var result = await service.ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.TagXmp, None);

        var merged = File.ReadAllText(In("IMG_0001.xmp"));
        Assert.Contains("crs:Exposure2012=\"+0.35\"", merged);
        Assert.Contains("xmp:Rating=\"-1\"", merged);
        Assert.Equal(JournalStepKind.XmpUpdated, Assert.Single(result.Journal.Steps).Kind);

        await service.UndoAsync(result.Journal, None);

        Assert.Equal(original, File.ReadAllText(In("IMG_0001.xmp")));
    }

    public static TheoryData<string> SidecarEncodings => ["utf-8-bom", "utf-16le", "utf-16be"];

    private static System.Text.Encoding EncodingFor(string name) => name switch
    {
        "utf-8-bom" => new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
        "utf-16le" => new System.Text.UnicodeEncoding(bigEndian: false, byteOrderMark: true),
        _ => new System.Text.UnicodeEncoding(bigEndian: true, byteOrderMark: true),
    };

    [Theory]
    [MemberData(nameof(SidecarEncodings))]
    public async Task Xmp_merge_and_undo_keep_the_sidecar_encoding(string name)
    {
        // Aşama 18: BOM düşüyor, UTF-16 sidecar UTF-8 bayt olarak yazılıp okunamaz hale geliyordu.
        Write("IMG_0001.CR2");
        var encoding = EncodingFor(name);
        const string original = """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmp:Rating="3"/></rdf:RDF></x:xmpmeta>""";
        File.WriteAllText(In("IMG_0001.xmp"), original, encoding);
        var originalBytes = File.ReadAllBytes(In("IMG_0001.xmp"));
        var service = Service();

        var result = await service.ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.TagXmp, None);

        var written = File.ReadAllBytes(In("IMG_0001.xmp"));
        Assert.Equal(encoding.GetPreamble(), written.Take(encoding.GetPreamble().Length).ToArray());
        Assert.Contains("xmp:Rating=\"-1\"", encoding.GetString(written, encoding.GetPreamble().Length, written.Length - encoding.GetPreamble().Length));

        await service.UndoAsync(result.Journal, None);

        Assert.Equal(originalBytes, File.ReadAllBytes(In("IMG_0001.xmp")));
    }

    [Fact]
    public async Task Sidecar_that_is_not_utf8_is_left_untouched()
    {
        // Son inceleme: BOM'suz Latin-1 sidecar U+FFFD ile yazılıyor, geri alma özgün baytları getiremiyordu.
        Write("IMG_0001.CR2");
        var latin1 = System.Text.Encoding.Latin1.GetBytes(
            """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" dc:title="Düğün"/></rdf:RDF></x:xmpmeta>""");
        File.WriteAllBytes(In("IMG_0001.xmp"), latin1);

        var result = await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.TagXmp, None);

        Assert.Equal(latin1, File.ReadAllBytes(In("IMG_0001.xmp")));
        Assert.Contains("dokunulmadı", Assert.Single(result.Failures).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Xmp_merge_keeps_a_sidecar_without_bom_without_bom()
    {
        Write("IMG_0001.CR2");
        File.WriteAllText(In("IMG_0001.xmp"), XmpSidecar.Create(ActionKind.Recommend), new System.Text.UTF8Encoding(false));

        await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.TagXmp, None);

        Assert.Equal((byte)'<', File.ReadAllBytes(In("IMG_0001.xmp"))[0]);
    }

    [Fact]
    public async Task Undo_does_not_overwrite_xmp_changed_afterwards()
    {
        Write("IMG_0001.CR2");
        File.WriteAllText(In("IMG_0001.xmp"), XmpSidecar.Create(ActionKind.Recommend));
        var service = Service();
        var result = await service.ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.TagXmp, None);
        File.WriteAllText(In("IMG_0001.xmp"), "<lightroom yeniden yazdı/>");

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Single(undo.Failures);
        Assert.Equal("<lightroom yeniden yazdı/>", File.ReadAllText(In("IMG_0001.xmp")));
    }

    [Fact]
    public async Task Corrupt_sidecar_fails_only_that_photo()
    {
        Write("IMG_0001.CR2");
        Write("IMG_0002.CR2");
        File.WriteAllText(In("IMG_0001.xmp"), "<bozuk");

        var result = await Service().ApplyAsync(
            [Reject(new PhotoItem(In("IMG_0001.CR2"), null)), Reject(new PhotoItem(In("IMG_0002.CR2"), null))],
            ActionMode.TagXmp,
            None);

        Assert.Equal(In("IMG_0001.CR2"), Assert.Single(result.Failures).Path);
        Assert.Equal("<bozuk", File.ReadAllText(In("IMG_0001.xmp")));
        Assert.True(File.Exists(In("IMG_0002.xmp")));
    }

    [Theory]
    [InlineData(ActionMode.MoveToRejectFolder)]
    [InlineData(ActionMode.TagXmp)]
    [InlineData(ActionMode.MoveToTrash)]
    public async Task Files_on_removable_drives_are_never_touched(ActionMode mode)
    {
        var raw = Write("IMG_0001.CR2");
        Drives.Removable = _ => true;

        var result = await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], mode, None);

        Assert.Single(result.Failures);
        Assert.Empty(result.Journal.Steps);
        Assert.Equal(raw, File.ReadAllBytes(In("IMG_0001.CR2")));
        Assert.False(File.Exists(In("IMG_0001.xmp")));
        Assert.False(Directory.Exists(In(AppConstants.RejectFolderName)));
    }

    [Fact]
    public async Task Recommend_requests_are_ignored_outside_xmp_mode()
    {
        Write("IMG_0001.CR2");

        var result = await Service().ApplyAsync([Recommend(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.MoveToRejectFolder, None);

        Assert.Empty(result.Journal.Steps);
        Assert.True(File.Exists(In("IMG_0001.CR2")));
    }

    [Fact]
    public async Task Last_operation_can_be_undone_after_restart()
    {
        Write("IMG_0001.CR2");
        var applied = await Service().ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null))], ActionMode.MoveToRejectFolder, None);

        var restarted = Service(); // uygulama yeniden açıldı: günlük diskten okunur
        var last = restarted.LastUndoable([]);

        Assert.NotNull(last);
        Assert.Equal(applied.Journal.Id, last!.Id);
        await restarted.UndoAsync(last, None);
        Assert.True(File.Exists(In("IMG_0001.CR2")));
        Assert.Null(Service().LastUndoable([]));
    }

    [Fact]
    public async Task Operation_without_steps_is_not_journaled()
    {
        var service = Service();

        await service.ApplyAsync([], ActionMode.MoveToRejectFolder, None);

        Assert.Null(service.LastUndoable([]));
        Assert.False(Directory.Exists(JournalDirectory) && Directory.GetFiles(JournalDirectory).Length > 0);
    }
}
