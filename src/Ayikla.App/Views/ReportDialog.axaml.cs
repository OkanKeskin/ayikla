using Avalonia.Controls;

namespace Ayikla.App.Views;

/// <summary>İşlemde başarısız olan dosyaların listesi (dosya: sebep).</summary>
public partial class ReportDialog : Window
{
    public ReportDialog()
    {
        InitializeComponent();
        Ok.Click += (_, _) => Close();
    }

    public ReportDialog(string summary, IReadOnlyList<string> lines)
        : this()
    {
        Summary.Text = $"{summary}. Aşağıdaki dosyalara dokunulmadı ya da geri alınamadı:";
        Lines.ItemsSource = lines;
    }
}
