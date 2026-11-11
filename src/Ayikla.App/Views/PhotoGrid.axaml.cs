using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Layout;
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
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            ApplyTileSize(_viewModel.TileSize);
        }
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
    }
}
