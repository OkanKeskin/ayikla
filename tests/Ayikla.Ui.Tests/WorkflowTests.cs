using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ayikla.App.Services;
using Ayikla.App.ViewModels;
using Ayikla.App.Views;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;

namespace Ayikla.Ui.Tests;

public sealed class WorkflowTests
{
    [AvaloniaFact]
    public async Task Keyboard_cancel_confirm_move_and_undo_through_real_windows()
    {
        using var app = new Harness();
        await app.Open();
        Press(app.Window, Key.Right);
        Press(app.Window, Key.X);
        Assert.Equal(ReviewDecision.Reject, app.Main.Review.SelectedTile!.Decision);
        Press(app.Window, Key.Enter, RawInputModifiers.Control);
        var cancel = Assert.Single(app.Window.OwnedWindows.OfType<ConfirmDialog>());
        Assert.True(File.Exists(app.Photo));
        Capture(cancel, "confirmation");
        Click(cancel, cancel.FindControl<Button>("Cancel")!);
        await Until(() => !app.Main.Actions.IsBusy);
        Assert.True(File.Exists(app.Photo));

        Press(app.Window, Key.Enter, RawInputModifiers.Control);
        var confirm = Assert.Single(app.Window.OwnedWindows.OfType<ConfirmDialog>());
        Click(confirm, confirm.FindControl<Button>("Proceed")!);
        await Until(() => !File.Exists(app.Photo) && !app.Main.Actions.IsBusy && app.Main.Review.VisibleTiles.Count == 0);
        Assert.True(File.Exists(Path.Combine(app.Shoot, "_Elenenler", "sample.JPG")));
        Press(app.Window, Key.Z, RawInputModifiers.Control);
        await Until(() => File.Exists(app.Photo) && !app.Main.Actions.IsBusy && app.Main.Review.VisibleTiles.Count == 1);
        Assert.Equal(Harness.PhotoBytes, File.ReadAllBytes(app.Photo));
        Capture(app.Window, "restored");
    }

    [AvaloniaFact]
    public async Task Startup_recovery_banner_restores_interrupted_move()
    {
        using var app = new Harness(interrupted: true);
        await app.Open();
        var button = app.Window.FindControl<Button>("RecoverButton")!;
        Assert.True(button.IsEffectivelyVisible);
        Capture(app.Window, "recovery");
        Click(app.Window, button);
        var confirm = Assert.Single(app.Window.OwnedWindows.OfType<ConfirmDialog>());
        Click(confirm, confirm.FindControl<Button>("Proceed")!);
        await Until(() => !app.Main.Actions.HasRecovery && !app.Main.Actions.IsBusy);
        Assert.Equal(Harness.PhotoBytes, File.ReadAllBytes(app.Photo));
        Assert.False(button.IsEffectivelyVisible);
        await Until(() => app.Main.Review.VisibleTiles.Count == 1);
    }

    [AvaloniaFact]
    public async Task Star_filter_buttons_filter_the_grid()
    {
        using var app = new Harness();
        File.WriteAllBytes(Path.Combine(app.Shoot, "starred.JPG"), Harness.PhotoBytes);
        File.WriteAllText(Path.Combine(app.Shoot, "starred.xmp"), XmpSidecar.Create(ActionKind.Mark, new PhotoMark(4, ColorLabel.Blue)));
        await app.Open();
        var stars = app.Window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("star")).ToList();
        Assert.Equal(5, stars.Count);

        Click(app.Window, stars[2]);

        Assert.Equal("starred", Assert.Single(app.Main.Review.VisibleTiles).Item.BaseName);
        Capture(app.Window, "star-filter");
        Click(app.Window, stars[2]);
        Assert.Equal(2, app.Main.Review.VisibleTiles.Count);
    }

    /// <summary>Aşama 43: ekran okuyucu düğme ve satırlarda sınıf adı ("Avalonia.Controls.StackPanel") okuyordu.</summary>
    [AvaloniaFact]
    public async Task Screen_reader_names_are_never_class_names()
    {
        using var app = new Harness();
        await app.Open();
        Press(app.Window, Key.Right);
        app.Main.Tiles[0].Analysis = new PhotoAnalysis(default, new FrameAnalysis(
            new SharpnessResult(50, new double[36], 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(10, 0, 0.9, 0, 0, 0, new int[256], ExposureFlag.Underexposed), 0, 1024, 683, [])); // "Karanlık" başlığı ve satırı
        app.Main.Review.Evaluate();
        app.Main.Review.Compare.Show([new CompareItem(app.Main.Review, app.Main.Tiles[0], true)]);
        Dispatcher.UIThread.RunJobs();
        app.Window.UpdateLayout();

        var controls = app.Window.GetVisualDescendants().Where(c => c is Button or ListBoxItem).Cast<Control>().ToList();
        var names = controls.Select(c => ControlAutomationPeer.CreatePeerForElement(c).GetName()).ToList();

        Assert.Equal(2, controls.OfType<ListBoxItem>().Count());
        Assert.Contains("Karşılaştırmada tut sample", names);
        Assert.Contains("Karanlık (1): tümünü ele", names);
        Assert.Contains("sample: Karanlık", names);
        Assert.Equal([], names.Where(n => n.Contains("Avalonia.", StringComparison.Ordinal) || n.Contains("Ayikla.App", StringComparison.Ordinal)));
    }

    [AvaloniaFact]
    public async Task Diagnostics_command_opens_readonly_preview()
    {
        using var app = new Harness();
        await app.Open();
        var diagnostics = new SessionDiagnostics(NullAppLog.Instance);
        diagnostics.Warn("private/photo.jpg", new IOException("private customer"));
        app.Main.CreateDiagnosticReport = diagnostics.CreateReport;
        var opening = app.Main.DiagnosticsCommand.ExecuteAsync(null);
        var dialog = Assert.Single(app.Window.OwnedWindows.OfType<DiagnosticDialog>());
        var report = Assert.Single(dialog.GetVisualDescendants().OfType<TextBox>());
        Assert.True(report.IsReadOnly);
        Assert.Contains("IOException", report.Text);
        Assert.DoesNotContain("private", report.Text);
        Capture(dialog, "diagnostics");
        dialog.Close();
        await opening;
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Button button)
    {
        window.UpdateLayout();
        var position = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!predicate())
        {
            await Task.Delay(10, timeout.Token);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Capture(Window window, string name)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Ayikla.sln"))) directory = directory.Parent;
        var output = Path.Combine(directory!.FullName, "artifacts", "ui");
        Directory.CreateDirectory(output);
        bitmap.Save(Path.Combine(output, name + ".png"));
    }

    private sealed class Harness : IDisposable
    {
        public static readonly byte[] PhotoBytes = [1, 2, 3, 4]; // Discovery / actions only; decoding has its own image tests.
        private readonly string _root = Directory.CreateTempSubdirectory("ayikla-ui-").FullName;
        public string Shoot { get; }
        public string Photo => Path.Combine(Shoot, "sample.JPG");
        public MainWindow Window { get; }
        public MainWindowViewModel Main { get; }

        public Harness(bool interrupted = false)
        {
            Shoot = Directory.CreateDirectory(Path.Combine(_root, "shoot")).FullName;
            File.WriteAllBytes(Photo, PhotoBytes);
            var journal = new OperationJournalStore(Path.Combine(_root, "journal"));
            if (interrupted)
            {
                var target = Path.Combine(Directory.CreateDirectory(Path.Combine(Shoot, "_Elenenler")).FullName, "sample.JPG");
                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(PhotoBytes));
                journal.Save(new ActionJournal(Guid.NewGuid(), DateTime.UtcNow, ActionMode.MoveToRejectFolder,
                    [new JournalStep(JournalStepKind.Moved, Photo, target, null, null, DateTime.UtcNow, true, hash)], false, true));
                File.Move(Photo, target);
            }
            var drives = new Drives();
            Main = new MainWindowViewModel(new FileDiscoveryService(), new NoThumbnails(), new NoPipeline(),
                new ThresholdEngine(), new FileActionService(journal, new NoTrash(), drives, NullAppLog.Instance),
                new NoImport(), drives, NullAppLog.Instance, marks: new XmpMarkReader(NullAppLog.Instance));
            Window = new MainWindow { DataContext = Main, Width = 1100, Height = 760 };
        }

        public async Task Open()
        {
            Window.Show();
            await Main.LoadPathsAsync([Shoot]);
            await Until(() => !Main.IsAnalyzing);
            Window.UpdateLayout();
        }

        public void Dispose()
        {
            foreach (var owned in Window.OwnedWindows.ToArray()) owned.Close();
            Window.Close();
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class Drives : IDriveInfoProvider { public bool IsRemovable(string path) => false; }
    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }
    private sealed class NoPipeline : IAnalysisPipeline
    {
        public Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class NoTrash : ITrashService
    {
        public TrashReceipt MoveToTrash(string path) => throw new NotSupportedException();
        public void Restore(TrashReceipt receipt) => throw new NotSupportedException();
    }
    private sealed class NoImport : ICardImportService
    {
        public Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct) => Task.FromResult(new ImportPlan(0, 0, 0));
        public Task<ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<ImportProgress>? progress, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
