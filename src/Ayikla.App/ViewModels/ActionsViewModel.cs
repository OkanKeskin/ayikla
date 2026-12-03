using System.Globalization;
using Ayikla.Core;
using Ayikla.Core.Actions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

/// <summary>
/// Onaylananları uygulama ve son işlemi geri alma (Bölüm 8.2–8.3). Kullanıcı özet onay penceresinde "Devam et"
/// demeden hiçbir dosyaya işlem yapılmaz. Geri alma uygulama yeniden açıldıktan sonra da kullanılabilir.
/// </summary>
public sealed partial class ActionsViewModel : ObservableObject
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private readonly IFileActionService _actions;
    private readonly IAppLog _log;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    private bool _canUndo;

    /// <summary>İçe aktarma ekranı açık: geri alma düğmesi de çalışmaz (kısayollar zaten kapalı).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    private bool _isImportOpen;

    /// <summary>Önbellek temizleniyor (Aşama 21): uygulama ve geri alma bekler (çöpün yer kontrolü boşa çıkmasın).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    private bool _isBlocked;

    private IReadOnlyList<string> _folders = [];

    /// <summary>Son işlemin sonucu ("143 fotoğraf _Elenenler klasörüne taşındı · 2 hata").</summary>
    [ObservableProperty]
    private string? _message;

    public ActionsViewModel(IFileActionService actions, IAppLog log)
    {
        _actions = actions;
        _log = log;
        RefreshUndo();
    }

    /// <summary>
    /// Açık klasörler (Aşama 18): geri alma yalnız bunlardaki son işlemi alır; başka klasördeki işlem sessizce geri
    /// alınmaz. Klasör açık değilse (uygulama yeni açıldı) en son işlem.
    /// </summary>
    public void SetFolders(IReadOnlyList<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        _folders = folders;
        RefreshUndo();
    }

    /// <summary>Özet onay penceresini gösterir (görünüm atar); "Devam et" → true.</summary>
    public Func<string, Task<bool>>? Confirm { get; set; }

    /// <summary>Başarısız dosyaları kullanıcıya listeler (görünüm atar): özet ve "dosya: sebep" satırları.</summary>
    public Func<string, IReadOnlyList<string>, Task>? Report { get; set; }

    /// <summary>İşlem uygulandı (taşıma / çöp modunda klasör yeniden taranır).</summary>
    public event Action<ActionMode>? Applied;

    public event Action<ActionMode>? Undone;

    /// <returns>İşlem uygulandıysa true; kullanıcı vazgeçtiyse false.</returns>
    public async Task<bool> ApplyAsync(IReadOnlyList<ActionRequest> requests, ActionMode mode)
    {
        if (IsBusy || IsBlocked || requests.Count == 0 || Confirm is null)
        {
            return false;
        }

        if (!await Confirm(ConfirmationText.Format(requests, mode)))
        {
            return false;
        }

        IsBusy = true;
        ActionResult result;
        try
        {
            result = await _actions.ApplyAsync(requests, mode, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Uygulama çökmesin; yapılan adımlar günlükte, geri alınabilir.
            Message = $"İşlem tamamlanamadı: {ex.Message}";
            _log.Warn(Message, ex);
            RefreshUndo();
            return false;
        }
        finally
        {
            IsBusy = false;
        }

        // Yıldız / renk yazılan kareler yerinde kalır (Aşama 29): "taşındı" sayısına girmez.
        var parts = new List<string>();
        if (result.Processed > 0 || result.Marked == 0)
        {
            parts.Add($"{N(result.Processed)} fotoğraf {Done(mode)}");
        }

        if (result.Marked > 0)
        {
            parts.Add($"{N(result.Marked)} fotoğrafa yıldız / renk yazıldı");
        }

        Message = $"{string.Join(" · ", parts)}{Errors(result.Failures.Count)}";
        _log.Info(Message);
        RefreshUndo();
        Applied?.Invoke(mode);
        await ReportFailuresAsync(result.Failures);
        return true;
    }

    /// <summary>Başarısız dosyalar yalnız günlükte kalmasın: kullanıcıya liste olarak gösterilir.</summary>
    private Task ReportFailuresAsync(IReadOnlyList<ActionFailure> failures) =>
        failures.Count == 0 || Report is null
            ? Task.CompletedTask
            : Report($"{Message}. Aşağıdaki dosyalara dokunulmadı ya da geri alınamadı:", failures.Select(f => $"{(f.Path.Length > 0 ? Path.GetFileName(f.Path) : "İşlem")}: {f.Message}").ToList());

    [RelayCommand(CanExecute = nameof(CanRunUndo))]
    private async Task UndoAsync()
    {
        if (_actions.LastUndoable(_folders) is not { } journal)
        {
            RefreshUndo();
            return;
        }

        IsBusy = true;
        UndoResult result;
        try
        {
            result = await _actions.UndoAsync(journal, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Message = $"Geri alma tamamlanamadı: {ex.Message}";
            _log.Warn(Message, ex);
            RefreshUndo();
            return;
        }
        finally
        {
            IsBusy = false;
        }

        var folder = Path.GetFileName(journal.Folder ?? string.Empty);
        var where = folder.Length > 0 ? $"{folder} klasörü, " : string.Empty;
        Message = $"Son işlem geri alındı ({where}{N(result.Restored)} dosya){Errors(result.Failures.Count)}";
        _log.Info(Message);
        RefreshUndo();
        Undone?.Invoke(journal.Mode);
        await ReportFailuresAsync(result.Failures);
    }

    private bool CanRunUndo() => CanUndo && !IsBusy && !IsImportOpen && !IsBlocked;

    private void RefreshUndo() => CanUndo = _actions.LastUndoable(_folders) is not null;

    private static string Done(ActionMode mode) => mode switch
    {
        ActionMode.MoveToRejectFolder => $"{AppConstants.RejectFolderName} klasörüne taşındı",
        ActionMode.MoveToTrash => "çöp kutusuna gönderildi",
        _ => "XMP ile etiketlendi",
    };

    private static string Errors(int count) => count > 0 ? $" · {N(count)} hata" : string.Empty;

    private static string N(int value) => value.ToString("N0", Turkish);
}
