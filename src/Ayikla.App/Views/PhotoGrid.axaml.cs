using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Ayikla.App.ViewModels;

namespace Ayikla.App.Views;

public partial class PhotoGrid : UserControl
{
    /// <summary>Hücre altındaki ad ve format satırının yüksekliği.</summary>
    private const double CaptionHeight = 26;

    private MainWindowViewModel? _viewModel;

    public PhotoGrid()
    {
        InitializeComponent();

        // Hücre ekrana gelince küçük resmi iste, ekrandan çıkınca bırak: bellekte yalnızca görünenler kalır.
        Repeater.ElementPrepared += (_, e) => (e.Element.DataContext as PhotoTileViewModel)?.Realize();
        Repeater.ElementClearing += (_, e) => (e.Element.DataContext as PhotoTileViewModel)?.Release();
        Repeater.Tapped += OnTapped;
        Repeater.DoubleTapped += (_, e) =>
        {
            if ((e.Source as StyledElement)?.DataContext is PhotoTileViewModel tile)
            {
                _viewModel?.OpenLoupe(tile);
            }
        };

        // Ok tuşlarıyla dikey gezinme için sütun sayısı (Bölüm 9.4).
        Repeater.SizeChanged += (_, _) => UpdateColumns();
    }

    /// <summary>UniformGridLayout'un yerleştirdiği sütun sayısı: (genişlik + aralık) / (en küçük hücre + aralık).</summary>
    private void UpdateColumns()
    {
        if (_viewModel is null || Repeater.Layout is not UniformGridLayout layout)
        {
            return;
        }

        var width = Repeater.Bounds.Width;
        var cell = layout.MinItemWidth + layout.MinColumnSpacing;
        _viewModel.GridColumns = cell > 0 && width > 0
            ? Math.Max(1, (int)Math.Floor((width + layout.MinColumnSpacing) / cell))
            : 1;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.Review.BringIntoViewRequested -= OnBringIntoViewRequested;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.Review.BringIntoViewRequested += OnBringIntoViewRequested;
            ApplyTileSize(_viewModel.TileSize);
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is PhotoTileViewModel tile)
        {
            _viewModel?.Review.Select(tile);
        }
    }

    private void OnBringIntoViewRequested(PhotoTileViewModel tile)
    {
        // Filtre değiştiyse ızgara yeni listeyi düzene sokana kadar bekle.
        Dispatcher.UIThread.Post(() =>
        {
            var index = _viewModel?.Review.VisibleTiles is { } tiles ? IndexOf(tiles, tile) : -1;
            if (index >= 0)
            {
                Repeater.GetOrCreateElement(index).BringIntoView();
            }
        }, DispatcherPriority.Loaded);
    }

    private static int IndexOf(IReadOnlyList<PhotoTileViewModel> tiles, PhotoTileViewModel tile)
    {
        for (var i = 0; i < tiles.Count; i++)
        {
            if (ReferenceEquals(tiles[i], tile))
            {
                return i;
            }
        }

        return -1;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.TileSize) && _viewModel is not null)
        {
            ApplyTileSize(_viewModel.TileSize);
        }
    }

    // Düzen nesnesi görsel ağaçta olmadığı için bağlama yerine burada ayarlanır.
    private void ApplyTileSize(double size)
    {
        if (Repeater.Layout is not UniformGridLayout layout)
        {
            return;
        }

        layout.MinItemWidth = size;
        layout.MinItemHeight = size + CaptionHeight;
        UpdateColumns();
    }
}
