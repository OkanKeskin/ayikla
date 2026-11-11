using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Media;

namespace Ayikla.App.Controls;

/// <summary>
/// Lucide simgesini 24×24 kutuda çizip istenen boyuta ölçekler. Rengi, içinde bulunduğu
/// butonun veya metnin ön plan renginden miras alır.
/// </summary>
public sealed class LucideIcon : Viewbox
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<LucideIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<LucideIcon>();

    private readonly Path _path = new()
    {
        StrokeThickness = 2,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
    };

    public LucideIcon()
    {
        Width = 16;
        Height = 16;
        Child = new Canvas { Width = 24, Height = 24, Children = { _path } };
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DataProperty)
        {
            _path.Data = Data;
        }
        else if (change.Property == ForegroundProperty)
        {
            _path.Stroke = Foreground;
        }
    }
}
