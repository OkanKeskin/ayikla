using Ayikla.Core.Localization;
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

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecoverCommand))]
    private bool _hasRecovery;

    public string RecoveryText => L.T("Önceki oturumda yarım kalan dosya işlemi bulundu.",
        "An interrupted file operation was found from the previous session.");
    public string RecoverText => L.T("Yarım işlemleri geri al", "Undo interrupted operations");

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

    /// <summary>Yıldız / rengi dosyaya yazılan istekler (Aşama 36); <see cref="Applied"/>'dan önce.</summary>
    public event Action<IReadOnlyList<ActionRequest>>? MarksWritten;

    public event Action<ActionMode>? Undone;

    /// <returns>İşlem uygulandıysa true; kullanıcı vazgeçtiyse false.</returns>
    public async Task<bool> ApplyAsync(IReadOnlyList<ActionRequest> requests, ActionMode mode)
    {
        if (HasRecovery)
        {
            Message = L.T("Yeni işlemden önce üstteki Yarım işlemleri geri al düğmesiyle kurtarmayı tamamlayın.",
                "Before a new operation, finish recovery using Undo interrupted operations above.");
            return false;
        }
        if (IsBusy || IsBlocked || IsImportOpen || requests.Count == 0 || Confirm is null)
        {
            return false;
        }

        IsBusy = true;
        ActionResult result;
        try
        {
            if (!await Confirm(ConfirmationText.Format(requests, mode))) return false;
            result = await _actions.ApplyAsync(requests, mode, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Uygulama çökmesin; yapılan adımlar günlükte, geri alınabilir.
            Message = L.T($"İşlem tamamlanamadı: {ex.Message}", $"The operation could not be completed: {ex.Message}");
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
            parts.Add(L.T($"{N(result.Processed)} fotoğraf {Done(mode)}", $"{N(result.Processed)} {(result.Processed == 1 ? "photo" : "photos")} {Done(mode)}"));
        }

        if (result.Marked > 0)
        {
            parts.Add(L.T($"{N(result.Marked)} fotoğrafa yıldız / renk yazıldı", $"Star / color label written to {N(result.Marked)} {(result.Marked == 1 ? "photo" : "photos")}"));
        }

        Message = $"{string.Join(" · ", parts)}{Errors(result.Failures.Count)}";
        _log.Info(Message);
        RefreshUndo();
        var failed = result.Failures.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        MarksWritten?.Invoke(requests.Where(r => r.Kind == ActionKind.Mark && !failed.Contains(r.Item.PrimaryPath)).ToList());
        Applied?.Invoke(mode);
        await ReportFailuresAsync(result.Failures);
        return true;
    }

    /// <summary>Başarısız dosyalar yalnız günlükte kalmasın: kullanıcıya liste olarak gösterilir.</summary>
    private Task ReportFailuresAsync(IReadOnlyList<ActionFailure> failures) =>
        failures.Count == 0 || Report is null
            ? Task.CompletedTask
            : Report(L.T($"{Message}. Aşağıdaki dosyalara dokunulmadı ya da geri alınamadı:", $"{Message}. The following files were not touched or could not be restored:"), failures.Select(f => $"{(f.Path.Length > 0 ? Path.GetFileName(f.Path) : L.T("İşlem", "Operation"))}: {f.Message}").ToList());

    [RelayCommand(CanExecute = nameof(HasRecovery))]
    private async Task RecoverAsync()
    {
        if (IsBusy || IsBlocked || IsImportOpen || Confirm is null) return;
        IsBusy = true;
        try
        {
            var pending = _actions.Interrupted();
            if (!await Confirm(L.T($"{pending.Count} yarım işlem geri alınacak. Devam edilsin mi?",
                $"Undo {pending.Count} interrupted operations?"))) return;
            var failures = new List<ActionFailure>();
            var count = 0;
            foreach (var action in pending)
            {
                var result = await _actions.UndoAsync(action, CancellationToken.None);
                failures.AddRange(result.Failures);
                count += result.Restored;
                Undone?.Invoke(action.Mode);
            }
            Message = L.T($"Kurtarma: {count} dosya geri alındı", $"Recovery: {count} files restored") + Errors(failures.Count);
            await ReportFailuresAsync(failures);
        }
        catch (Exception ex)
        {
            Message = L.T($"Kurtarma tamamlanamadı: {ex.Message}", $"Recovery could not be completed: {ex.Message}");
            _log.Warn(Message, ex);
        }
        finally
        {
            HasRecovery = _actions.Interrupted().Count > 0;
            RefreshUndo();
            IsBusy = false;
        }
    }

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
            Message = L.T($"Geri alma tamamlanamadı: {ex.Message}", $"Undo could not be completed: {ex.Message}");
            _log.Warn(Message, ex);
            RefreshUndo();
            return;
        }
        finally
        {
            IsBusy = false;
        }

        var folder = Path.GetFileName(journal.Folder ?? string.Empty);
        var where = folder.Length > 0 ? L.T($"{folder} klasörü, ", $"folder {folder}, ") : string.Empty;
        Message = L.T($"Son işlem geri alındı ({where}{N(result.Restored)} dosya)", $"Last operation undone ({where}{N(result.Restored)} {(result.Restored == 1 ? "file" : "files")})")
            + Errors(result.Failures.Count);
        _log.Info(Message);
        RefreshUndo();
        Undone?.Invoke(journal.Mode);
        await ReportFailuresAsync(result.Failures);
    }

    private bool CanRunUndo() => CanUndo && !IsBusy && !IsImportOpen && !IsBlocked;

    private void RefreshUndo()
    {
        CanUndo = _actions.LastUndoable(_folders) is not null;
        HasRecovery = _actions.Interrupted().Count > 0;
    }

    private static string Done(ActionMode mode) => mode switch
    {
        ActionMode.MoveToRejectFolder => L.T($"{AppConstants.RejectFolderName} klasörüne taşındı", $"moved to the {AppConstants.RejectFolderName} folder"),
        ActionMode.MoveToTrash => L.T("çöp kutusuna gönderildi", "sent to the Recycle Bin"),
        _ => L.T("XMP ile etiketlendi", "tagged with XMP"),
    };

    private static string Errors(int count) => count > 0 ? L.T($" · {N(count)} hata", $" · {N(count)} {(count == 1 ? "error" : "errors")}") : string.Empty;

    private static string N(int value) => value.ToString("N0", L.Culture);
}
