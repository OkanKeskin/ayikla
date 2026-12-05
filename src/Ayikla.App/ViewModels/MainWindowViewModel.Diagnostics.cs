using Ayikla.Core.Localization;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

public partial class MainWindowViewModel
{
    public Func<string>? CreateDiagnosticReport { get; set; }
    public Func<string, Task>? PreviewDiagnosticReport { get; set; }
    public string DiagnosticsText => L.T("Tanılama raporu", "Diagnostic report");

    [RelayCommand]
    private async Task DiagnosticsAsync()
    {
        if (CreateDiagnosticReport is null || PreviewDiagnosticReport is null) return;
        try { await PreviewDiagnosticReport(CreateDiagnosticReport()); }
        catch (Exception ex) { Notice = L.T($"Rapor açılamadı: {ex.Message}", $"Could not open report: {ex.Message}"); }
    }
}
