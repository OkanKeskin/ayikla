using Ayikla.Core.Localization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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

        // Tünel: odaktaki düğme / kaydırıcı ok, Enter ve harf tuşlarını yutmadan önce kısayollar işlenir (Bölüm 9.4).
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private MainWindowViewModel? _subscribed;

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        // Metin girilen alanlar (NumericUpDown dahil) harfleri ve okları kendisi kullanır.
        var typing = FocusManager?.GetFocusedElement() is TextBox;

        // Açılır panelin (ayarlar) olayları da buradan geçer; kaynağı başka bir kökteyse tuş panelde kalır.
        var inPopup = TopLevel.GetTopLevel(e.Source as Visual) is { } top && !ReferenceEquals(top, this);
        if (vm.HandleKey(e.Key, e.KeyModifiers, typing, inPopup))
        {
            e.Handled = true;
        }
    }

    private void OnOpenSettingsRequested() => SettingsButton.Flyout?.ShowAt(SettingsButton);

    /// <summary>Ayarlar her açıldığında önbellek boyutu yeniden ölçülür (Aşama 21).</summary>
    private void OnSettingsOpened(object? sender, EventArgs e) => ViewModel?.Cache.RefreshCommand.Execute(null);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_subscribed is not null)
        {
            _subscribed.OpenSettingsRequested -= OnOpenSettingsRequested;
        }

        _subscribed = ViewModel;
        if (ViewModel is { } vm)
        {
            vm.OpenSettingsRequested += OnOpenSettingsRequested;
            vm.PreviewDiagnosticReport = text => new DiagnosticDialog(text).ShowDialog(this);
            vm.PickFolders = PickFoldersAsync;
            vm.Actions.Confirm = async text => await new ConfirmDialog(text).ShowDialog<bool?>(this) == true;
            vm.Cache.Confirm = async text => await new ConfirmDialog(text).ShowDialog<bool?>(this) == true;
            vm.Import.PickTarget = PickTargetAsync;
            vm.Actions.Report = (summary, lines) => new ReportDialog(L.T("İşlem sonucu", "Operation result"), summary, lines).ShowDialog(this);
            vm.Import.Report = (summary, lines) => new ReportDialog(L.T("İçe aktarma sonucu", "Import result"), summary, lines).ShowDialog(this);
        }
    }

    /// <summary>Dosya işlemi ya da içe aktarma sürerken pencere kapanmaz (yarım işlem günlüğü / yarım kopya kalmasın).</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (ViewModel is { IsFileOperationRunning: true } vm)
        {
            e.Cancel = true;
            vm.StatusText = L.T("Dosya işlemi sürüyor; bitince kapatılabilir (içe aktarma Durdur ile kesilebilir).", "A file operation is in progress; you can close the app when it finishes (an import can be interrupted with Stop).");
        }

        base.OnClosing(e);
    }

    private async Task<IReadOnlyList<string>> PickFoldersAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = true,
            Title = L.T("Fotoğraf klasörü seç", "Choose photo folder"),
        });

        return LocalPaths(folders);
    }

    private async Task<string?> PickTargetAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = L.T("İçe aktarma hedef klasörü", "Import destination folder"),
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
