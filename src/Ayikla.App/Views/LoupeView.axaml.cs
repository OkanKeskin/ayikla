using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Ayikla.App.ViewModels;

namespace Ayikla.App.Views;

public partial class LoupeView : UserControl
{
    private LoupeViewModel? _viewModel;

    public LoupeView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as LoupeViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LoupeViewModel.IsZoomed) or nameof(LoupeViewModel.Image) or nameof(LoupeViewModel.FocusX))
        {
            UpdateZoom();
        }
    }

    /// <summary>
    /// %100: bir görüntü pikseli bir ekran pikseli (ölçeklenmiş ekranda DIP değil). Yerleşimden sonra kaydırma odak
    /// noktasını ortalar.
    /// </summary>
    private void UpdateZoom()
    {
        if (_viewModel is not { IsZoomed: true, Image: { } image })
        {
            return;
        }

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        ZoomContent.Width = image.PixelSize.Width / scaling;
        ZoomContent.Height = image.PixelSize.Height / scaling;

        Dispatcher.UIThread.Post(() =>
        {
            if (_viewModel is not { IsZoomed: true } vm)
            {
                return;
            }

            var extent = ZoomView.Extent;
            var viewport = ZoomView.Viewport;
            ZoomView.Offset = new Vector(
                Math.Clamp((vm.FocusX * extent.Width) - (viewport.Width / 2), 0, Math.Max(0, extent.Width - viewport.Width)),
                Math.Clamp((vm.FocusY * extent.Height) - (viewport.Height / 2), 0, Math.Max(0, extent.Height - viewport.Height)));
        }, DispatcherPriority.Loaded);
    }

    private void OnImageTapped(object? sender, TappedEventArgs e) => _viewModel?.ToggleZoom();

    private void OnCloseClick(object? sender, RoutedEventArgs e) => _viewModel?.Close();
}
