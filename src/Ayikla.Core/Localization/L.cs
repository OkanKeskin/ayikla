using System.Globalization;

namespace Ayikla.Core.Localization;

public enum UiLanguage
{
    Turkish,
    English,
}

/// <summary>
/// Arayüz dili (Aşama 34). Kullanıcıya görünen metinler satır içinde iki dille yazılır: <c>L.T("Bulanık", "Blurry")</c>.
/// Dil açılışta bir kez <see cref="SetDefault"/> ile seçilir (değişiklik yeniden açılışta geçerli); testler
/// <see cref="Use"/> ile yalnız kendi akışlarında değiştirir. Günlük mesajları Türkçe kalır.
/// </summary>
public static class L
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
    private static readonly AsyncLocal<UiLanguage?> Scoped = new();
    private static UiLanguage _default = UiLanguage.Turkish;

    public static UiLanguage Current => Scoped.Value ?? _default;

    /// <summary>Kullanıcı metinlerindeki sayı / tarih biçimi.</summary>
    public static CultureInfo Culture => Current == UiLanguage.English ? EnglishCulture : TurkishCulture;

    public static bool IsEnglish => Current == UiLanguage.English;

    public static string T(string tr, string en) => Current == UiLanguage.English ? en : tr;

    /// <summary>Uygulama açılışında, pencereler kurulmadan önce.</summary>
    public static void SetDefault(UiLanguage language) => _default = language;

    /// <summary>Yalnız bu async akışta (testler).</summary>
    public static IDisposable Use(UiLanguage language)
    {
        var previous = Scoped.Value;
        Scoped.Value = language;
        return new Restore(previous);
    }

    private sealed class Restore(UiLanguage? previous) : IDisposable
    {
        public void Dispose() => Scoped.Value = previous;
    }
}
