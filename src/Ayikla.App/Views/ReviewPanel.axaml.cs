using Avalonia.Controls;
using Ayikla.App.ViewModels;

namespace Ayikla.App.Views;

public partial class ReviewPanel : UserControl
{
    /// <summary>Hangi kabın hangi karonun küçük resmini tuttuğu: temizlenirken DataContext'e güvenmeden bırakılır.</summary>
    private readonly Dictionary<Control, PhotoTileViewModel> _realized = [];

    public ReviewPanel()
    {
        InitializeComponent();

        // Satır ekrana gelince karonun küçük resmini iste, çıkınca bırak (ızgarayla paylaşılan sayaç).
        List.ContainerPrepared += (_, e) =>
        {
            if (e.Container.DataContext is ReviewItemRow row)
            {
                Release(e.Container);
                _realized[e.Container] = row.Tile;
                row.Tile.Realize();
            }
        };
        List.ContainerClearing += (_, e) => Release(e.Container);

        // Satır seçilince karo seçilir ve ızgarada gösterilir.
        List.SelectionChanged += (_, _) =>
        {
            if (List.SelectedItem is ReviewItemRow row && DataContext is ReviewViewModel review)
            {
                review.Reveal(row.Tile);
            }
        };
    }

    private void Release(Control container)
    {
        if (_realized.Remove(container, out var tile))
        {
            tile.Release();
        }
    }
}
