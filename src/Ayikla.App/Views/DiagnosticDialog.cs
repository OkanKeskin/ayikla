using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Ayikla.Core.Localization;

namespace Ayikla.App.Views;

public sealed class DiagnosticDialog : Window
{
    public DiagnosticDialog(string report)
    {
        Title = L.T("Tanılama raporu", "Diagnostic report");
        Width = 680; Height = 560;
        var save = new Button { Content = L.T("Dosyaya kaydet", "Save to file"), Name = "SaveReport" };
        var close = new Button { Content = L.T("Kapat", "Close"), IsCancel = true };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var panel = new DockPanel { Margin = new Avalonia.Thickness(20), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        buttons.Children.Add(save); buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
        var note = new TextBlock
        {
            Text = L.T("Fotoğraflar, dosya yolları ve ham günlükler dahil edilmez. Kaydetmeden önce raporu inceleyebilirsiniz.",
                "Photos, file paths and raw logs are excluded. Review the report before saving."),
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(0,0,0,12),
        };
        DockPanel.SetDock(note, Dock.Top); panel.Children.Add(note);
        DockPanel.SetDock(status, Dock.Bottom); panel.Children.Add(status);
        panel.Children.Add(new TextBox { Text = report, IsReadOnly = true, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        Content = panel;
        close.Click += (_, _) => Close();
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Title, SuggestedFileName = "ayikla-diagnostics.json", DefaultExtension = "json",
                    ShowOverwritePrompt = true,
                });
                if (file is null) return;
                using var stream = await file.OpenWriteAsync();
                stream.SetLength(0);
                using var writer = new StreamWriter(stream);
                await writer.WriteAsync(report);
                status.Text = L.T("Rapor kaydedildi.", "Report saved.");
            }
            catch (Exception ex) { status.Text = L.T($"Kaydedilemedi: {ex.Message}", $"Could not save: {ex.Message}"); }
            finally { save.IsEnabled = true; }
        };
    }
}
