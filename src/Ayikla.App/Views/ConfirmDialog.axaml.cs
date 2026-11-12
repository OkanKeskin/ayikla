using Avalonia.Controls;

namespace Ayikla.App.Views;

/// <summary>Modal özet onay penceresi; "Devam et" → true, "Vazgeç" / Esc / kapatma → false.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
        Cancel.Click += (_, _) => Close(false);
        Proceed.Click += (_, _) => Close(true);
    }

    public ConfirmDialog(string text)
        : this()
    {
        Body.Text = text;
    }
}
