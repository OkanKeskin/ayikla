using Ayikla.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ayikla.App.ViewModels;

/// <summary>Yıldız filtresinin bir düğmesi (Aşama 36): "en az N yıldız".</summary>
public sealed partial class StarFilterViewModel(int rating) : ObservableObject
{
    /// <summary>Etkin eşik bu yıldızı kapsıyor (yıldız dolu görünür).</summary>
    [ObservableProperty]
    private bool _isActive;

    public int Rating { get; } = rating;

    public string Name { get; } = L.T($"En az {rating} yıldız", rating == 1 ? "At least 1 star" : $"At least {rating} stars");

    public string ToolTip => $"{Name} (Shift+{Rating})";
}
