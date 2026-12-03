using Ayikla.Core.Localization;

namespace Ayikla.App.Localization;

/// <summary>
/// Görünümlerdeki (XAML) metinler, iki dilde (Aşama 34). XAML'de <c>{l:T Anahtar}</c>; C# kodunda satır içi
/// <c>L.T("…", "…")</c>. Anahtar kullanılır çünkü Türkçedeki kesme işareti (<c>Lightroom'da</c>) işaretleme sözdizimini bozar.
/// </summary>
public static class UiText
{
    public static IReadOnlyDictionary<string, (string Tr, string En)> Entries { get; } = new Dictionary<string, (string Tr, string En)>
    {
        ["AppTitle"] = ("Ayıkla", "Ayıkla"),
        ["SettingsLanguage"] = ("Dil / Language", "Language / Dil"),
        ["LanguageTurkish"] = ("Türkçe", "Türkçe"),
        ["LanguageEnglish"] = ("English", "English"),
        ["SettingsLanguageRestart"] = ("Dil, uygulama yeniden açıldığında değişir. / Restart the app to change the language.", "Restart the app to change the language. / Dil, uygulama yeniden açıldığında değişir."),
    };

    /// <exception cref="KeyNotFoundException">Anahtar yok (koruma testi yakalar).</exception>
    public static string Get(string key)
    {
        var (tr, en) = Entries[key];
        return L.T(tr, en);
    }
}
