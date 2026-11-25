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

    // İyelik + belirtme eki ("dokuzunu", "sekizini"): birler 1–9 ve birler 0 iken onlar.
    private static readonly string[] OnesAccusative = ["", "'ini", "'sini", "'ünü", "'ünü", "'ini", "'sını", "'sini", "'ini", "'unu"];

    private static readonly string[] TensAccusative = ["", "'unu", "'sini", "'unu", "'ını", "'sini", "'ını", "'ini", "'ini", "'ını"];

    /// <summary>Sayı + iyelik + belirtme eki: 9 → "9'unu", 8 → "8'ini", 10 → "10'unu", 100 → "100'ünü".</summary>
    public static string PossessiveAccusative(int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(number);

        var suffix = number switch
        {
            0 => "'ını", // sıfır
            _ when number % 10 != 0 => OnesAccusative[number % 10],
            _ when number % 100 != 0 => TensAccusative[number / 10 % 10],
            _ when number % 1000 != 0 => "'ünü", // yüz
            _ => "'ini", // bin
        };

        return $"{number}{suffix}";
    }
}
