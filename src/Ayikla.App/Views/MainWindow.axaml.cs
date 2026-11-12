using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Ayikla.App.ViewModels;

namespace Ayikla.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (ViewModel is { } vm)
        {
            vm.PickFolders = PickFoldersAsync;
            vm.Actions.Confirm = async text => await new ConfirmDialog(text).ShowDialog<bool?>(this) == true;
            vm.Import.PickTarget = PickTargetAsync;
            vm.Actions.Report = (summary, lines) => new ReportDialog(summary, lines).ShowDialog(this);
        }
    }

    /// <summary>Dosya işlemi ya da içe aktarma sürerken pencere kapanmaz (yarım işlem günlüğü / yarım kopya kalmasın).</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (ViewModel is { IsFileOperationRunning: true } vm)
        {
            e.Cancel = true;
            vm.StatusText = "Dosya işlemi sürüyor; bitince kapatılabilir (içe aktarma Durdur ile kesilebilir).";
        }

        base.OnClosing(e);
    }

    private async Task<IReadOnlyList<string>> PickFoldersAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = true,
            Title = "Fotoğraf klasörü seç",
        });

        return LocalPaths(folders);
    }

    private async Task<string?> PickTargetAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = "İçe aktarma hedef klasörü",
        });

        return LocalPaths(folders).FirstOrDefault();
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasFiles = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;

        if (ViewModel is { } vm)
        {
            vm.IsDragOver = hasFiles;
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            vm.IsDragOver = false;
        }
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        vm.IsDragOver = false;

        var items = e.DataTransfer.TryGetFiles();
        if (items is null)
        {
            return;
        }

        // LoadPathsAsync kendi hatalarını durum metnine yazar; async void içinden istisna sızmaz.
        await vm.LoadPathsAsync(LocalPaths(items));
    }

    private static IReadOnlyList<string> LocalPaths(IEnumerable<IStorageItem> items) =>
        items.Select(item => item.TryGetLocalPath())
            .OfType<string>()
            .ToList();
}
