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

    /// <param name="summary">Olduğu gibi gösterilir; açıklama cümlesi çağırana aittir (dosya işlemi / içe aktarma).</param>
    public ReportDialog(string title, string summary, IReadOnlyList<string> lines)
        : this()
    {
        Title = title;
        Heading.Text = title;
        Summary.Text = summary;
        Lines.ItemsSource = lines;
    }
}
