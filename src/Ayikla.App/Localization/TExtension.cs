using Avalonia.Markup.Xaml;

namespace Ayikla.App.Localization;

/// <summary><c>{l:T Anahtar}</c>: <see cref="UiText"/> metni, açılıştaki arayüz dilinde (Aşama 34).</summary>
public sealed class TExtension(string key) : MarkupExtension
{
    public string Key { get; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) => UiText.Get(Key);
}
