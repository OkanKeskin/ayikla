namespace Ayikla.Core.Review;

/// <summary>Sayılardan sonra gelen Türkçe ekler (ünlü uyumu sayının okunuşuna göre).</summary>
public static class TurkishText
{
    // Birler basamağı 1–9: bir, iki, üç, dört, beş, altı, yedi, sekiz, dokuz → iyelik + ayrılma eki.
    private static readonly string[] Ones = ["", "'inden", "'sinden", "'ünden", "'ünden", "'inden", "'sından", "'sinden", "'inden", "'undan"];

    // Birler 0 iken onlar: sıfır, on, yirmi, otuz, kırk, elli, altmış, yetmiş, seksen, doksan.
    private static readonly string[] Tens = ["'ından", "'undan", "'sinden", "'undan", "'ından", "'sinden", "'ından", "'inden", "'inden", "'ından"];

    /// <summary>Yüzde + iyelik + ayrılma eki: 94 → "%94'ünden", 96 → "%96'sından".</summary>
    public static string PercentAblative(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);

        var suffix = percent switch
        {
            100 => "'ünden", // yüz
            _ when percent % 10 != 0 => Ones[percent % 10],
            _ => Tens[percent / 10],
        };

        return $"%{percent}{suffix}";
    }
}
