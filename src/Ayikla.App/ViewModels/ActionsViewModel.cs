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

    /// <summary>Son işlemin sonucu ("143 fotoğraf _Elenenler klasörüne taşındı · 2 hata").</summary>
    [ObservableProperty]
    private string? _message;

    public ActionsViewModel(IFileActionService actions, IAppLog log)
    {
        _actions = actions;
        _log = log;
        RefreshUndo();
    }

    /// <summary>Özet onay penceresini gösterir (görünüm atar); "Devam et" → true.</summary>
    public Func<string, Task<bool>>? Confirm { get; set; }

    /// <summary>İşlem uygulandı (taşıma / çöp modunda klasör yeniden taranır).</summary>
    public event Action<ActionMode>? Applied;

    public event Action<ActionMode>? Undone;

    /// <returns>İşlem uygulandıysa true; kullanıcı vazgeçtiyse false.</returns>
    public async Task<bool> ApplyAsync(IReadOnlyList<ActionRequest> requests, ActionMode mode)
    {
        if (IsBusy || requests.Count == 0 || Confirm is null)
        {
            return false;
        }

        if (!await Confirm(ConfirmationText.Format(requests, mode)))
        {
            return false;
        }

        IsBusy = true;
        try
        {
            var result = await _actions.ApplyAsync(requests, mode, CancellationToken.None);
            Message = $"{N(result.Processed)} fotoğraf {Done(mode)}{Errors(result.Failures.Count)}";
            _log.Info(Message);
            RefreshUndo();
            Applied?.Invoke(mode);
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunUndo))]
    private async Task UndoAsync()
    {
        if (_actions.LastUndoable() is not { } journal)
        {
            RefreshUndo();
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _actions.UndoAsync(journal, CancellationToken.None);
            Message = $"Son işlem geri alındı ({N(result.Restored)} dosya){Errors(result.Failures.Count)}";
            _log.Info(Message);
            RefreshUndo();
            Undone?.Invoke(journal.Mode);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanRunUndo() => CanUndo && !IsBusy;

    private void RefreshUndo() => CanUndo = _actions.LastUndoable() is not null;

    private static string Done(ActionMode mode) => mode switch
    {
        ActionMode.MoveToRejectFolder => $"{AppConstants.RejectFolderName} klasörüne taşındı",
        ActionMode.MoveToTrash => "çöp kutusuna gönderildi",
        _ => "XMP ile etiketlendi",
    };

    private static string Errors(int count) => count > 0 ? $" · {N(count)} hata" : string.Empty;

    private static string N(int value) => value.ToString("N0", Turkish);
}
