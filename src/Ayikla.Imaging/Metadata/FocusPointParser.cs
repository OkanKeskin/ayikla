using Ayikla.Core.Imaging;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif.Makernotes;

namespace Ayikla.Imaging.Metadata;

/// <summary>
/// Makernote ham dizilerinden kameranın odak noktası (Aşama 23). Yerleşimler ExifTool'un belgelediği gibidir (Sony.pm
/// FocusLocation, Nikon.pm AFInfo2 0101 / 03xx / 04xx, Canon.pm AFInfo2, Panasonic.pm AFPointPosition). Bozuk, kısa ya da
/// boş kayıt null döner; okuma hiçbir zaman analizi durdurmaz. Fuji FocusPixel'in referans boyutu belgesiz, Olympus ve
/// Pentax örneklerinde konum yok: desteklenmez.
/// </summary>
public static class FocusPointParser
{
    private const int SonyFocusMode = 0x201b;
    private const int SonyFocusLocation = 0x2027;
    private const int SonyFocusLocation2 = 0x204a;
    private const int NikonAfInfo2 = 0x00b7;
    private const int CanonAfInfo2 = 0x0026;
    private const int PanasonicAfPointPosition = 0x004d;

    /// <summary>
    /// Nikon 51 noktalı ızgarada (D7500) bir sütunun kare genişliğine oranı. Kamera nokta koordinatı yazmaz, yalnız nokta adı
    /// ("B5"); ızgaranın vizördeki yayılımından tahmin: 11 sütun karenin ortadaki ~%60'ı. Pencere bu yüzden büyük tutulur.
    /// </summary>
    public const double Nikon51ColumnStep = 0.06;

    /// <summary>Nikon 51 noktalı ızgarada bir sıranın kare yüksekliğine oranı (5 sıra, ortadaki ~%36).</summary>
    public const double Nikon51RowStep = 0.09;

    /// <summary>
    /// Nikon 51 noktalı modellerin PrimaryAFPoint indeksi → nokta adı (ExifTool Nikon.pm %afPoints51). Sıralar A1-9, B1-11,
    /// C1-11, D1-11, E1-9; merkez C6.
    /// </summary>
    private static readonly string[] Nikon51Names =
    [
        string.Empty,
        "C6", "B6", "A5", "D6", "E5", "C7", "B7", "A6", "D7", "E6",
        "C5", "B5", "A4", "D5", "E4", "C8", "B8", "A7", "D8", "E7",
        "C9", "B9", "A8", "D9", "E8", "C10", "B10", "A9", "D10", "E9",
        "C11", "B11", "D11", "C4", "B4", "A3", "D4", "E3", "C3", "B3",
        "A2", "D3", "E2", "C2", "B2", "A1", "D2", "E1", "C1", "B1",
        "D1",
    ];

    /// <summary>Dizinlerdeki makernote'lardan ilk geçerli odak noktası.</summary>
    public static FocusPoint? Read(IEnumerable<MetadataExtractor.Directory> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        foreach (var directory in directories)
        {
            var focus = directory switch
            {
                SonyType1MakernoteDirectory sony => Sony(sony.GetObject(SonyFocusLocation) as ushort[], SonyMode(sony))
                    ?? Sony(sony.GetObject(SonyFocusLocation2) as ushort[], SonyMode(sony)),
                NikonType2MakernoteDirectory nikon => Nikon(nikon.GetObject(NikonAfInfo2) as byte[]),
                CanonMakernoteDirectory canon => Canon(canon.GetObject(CanonAfInfo2) as ushort[]),
                PanasonicMakernoteDirectory panasonic => Panasonic(panasonic.GetObject(PanasonicAfPointPosition) as Rational[]),
                _ => null,
            };
            if (focus is not null)
            {
                return focus;
            }
        }

        return null;
    }

    private static int? SonyMode(SonyType1MakernoteDirectory sony) =>
        sony.TryGetInt32(SonyFocusMode, out var mode) ? mode : null;

    /// <summary>
    /// Sony FocusLocation: genişlik, yükseklik, x, y (sensör pikseli). FocusMode 0 (elle odak; manuel / adaptörlü objektif)
    /// ise kameranın yazdığı konum odaklanılan yer değildir: kullanılmaz.
    /// </summary>
    public static FocusPoint? Sony(ushort[]? raw, int? focusMode = null)
    {
        if (focusMode == 0 || raw is not { Length: >= 4 } || raw[0] == 0 || raw[1] == 0 || (raw[2] == 0 && raw[3] == 0))
        {
            return null;
        }

        return FocusPoint.Create(raw[2] / (double)raw[0], raw[3] / (double)raw[1], aspect: raw[0] / (double)raw[1]);
    }

    /// <summary>Nikon AFInfo2: aynasız (03xx / 04xx) AF alanı merkezi, DSLR (0101) 51 noktalı birincil nokta.</summary>
    public static FocusPoint? Nikon(byte[]? raw)
    {
        if (raw is not { Length: >= 8 })
        {
            return null;
        }

        var version = System.Text.Encoding.ASCII.GetString(raw, 0, 4);
        return version switch
        {
            "0101" => Nikon51(raw),
            _ when version.StartsWith("03", StringComparison.Ordinal) => NikonArea(raw, 0x2a),
            _ when version.StartsWith("04", StringComparison.Ordinal) => NikonArea(raw, 0x3e),
            _ => null,
        };
    }

    private static FocusPoint? Nikon51(byte[] raw)
    {
        const int schema = 6, primary = 0x44;
        if (raw.Length <= primary || raw[schema] != 1 || raw[primary] is 0 || raw[primary] >= Nikon51Names.Length)
        {
            return null;
        }

        var name = Nikon51Names[raw[primary]];
        var row = name[0] - 'A';
        var column = int.Parse(name.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture);
        if (row is 0 or 4)
        {
            column++; // A ve E sıraları 9 noktalı, merkezleri (A5, E5) C6'nın altında / üstünde
        }

        return FocusPoint.Create(0.5 + ((column - 6) * Nikon51ColumnStep), 0.5 + ((row - 2) * Nikon51RowStep), approximate: true);
    }

    /// <summary>Kameraların sensör / kırpma oranları (3:2, 4:3, 16:9, 1:1, 5:4).</summary>
    private static readonly double[] SensorAspects = [1.5, 4 / 3.0, 16 / 9.0, 1.0, 1.25];

    /// <summary>
    /// AF görüntü boyu, alan merkezi x / y, alan boyu (int16u). Makernote bayt sırası dizide yok: iki okumadan aralığa sığanlar
    /// arasında AF görüntüsünün oranı bilinen bir sensör oranına uyan seçilir (Aşama 27: büyük-endian DX kırpma küçük-endian
    /// okununca da aralığa sığıyor, nokta kenara düşüyordu); ikisi de uyarsa küçük-endian (NEF'lerde görülen).
    /// </summary>
    private static FocusPoint? NikonArea(byte[] raw, int offset)
    {
        const int coordinatesAvailable = 7;
        if (raw[coordinatesAvailable] != 1 || raw.Length < offset + 12)
        {
            return null;
        }

        FocusPoint? fallback = null;
        foreach (var littleEndian in new[] { true, false })
        {
            int Value(int index) => littleEndian
                ? raw[offset + index] | (raw[offset + index + 1] << 8)
                : (raw[offset + index] << 8) | raw[offset + index + 1];

            var (width, height, x, y, w, h) = (Value(0), Value(2), Value(4), Value(6), Value(8), Value(10));
            if (width is < 100 or > 20000 || height is < 100 or > 20000 || x > width || y > height || (x == 0 && y == 0))
            {
                continue;
            }

            var point = FocusPoint.Create(
                x / (double)width, y / (double)height, Math.Max(w, h) / (double)Math.Max(width, height), aspect: width / (double)height);
            var aspect = Math.Max(width, height) / (double)Math.Min(width, height);
            if (SensorAspects.Any(a => Math.Abs(aspect - a) < 0.03))
            {
                return point;
            }

            fallback ??= point;
        }

        return fallback;
    }

    /// <summary>
    /// Canon AFInfo2: boy, mod, nokta sayısı n, geçerli nokta, Canon / AF görüntü boyları, sonra genişlik[n], yükseklik[n],
    /// x[n], y[n] (merkeze göre, işaretli; EOS'ta Y yukarı pozitif) ve odakta noktaların bit maskesi.
    /// </summary>
    public static FocusPoint? Canon(ushort[]? raw)
    {
        const int header = 8;
        if (raw is not { Length: > header })
        {
            return null;
        }

        var n = raw[2];
        var (width, height) = (raw[6], raw[7]);
        var maskWords = (n + 15) / 16;
        if (n == 0 || width == 0 || height == 0 || raw.Length < header + (4 * n) + maskWords)
        {
            return null;
        }

        double left = double.MaxValue, right = double.MinValue, top = double.MaxValue, bottom = double.MinValue;
        var found = false;
        for (var i = 0; i < n; i++)
        {
            if ((raw[header + (4 * n) + (i / 16)] & (1 << (i % 16))) == 0)
            {
                continue;
            }

            var (w, h) = (raw[header + i], raw[header + n + i]);
            var x = (width / 2.0) + (short)raw[header + (2 * n) + i];
            var y = (height / 2.0) - (short)raw[header + (3 * n) + i];
            (left, right) = (Math.Min(left, x - (w / 2.0)), Math.Max(right, x + (w / 2.0)));
            (top, bottom) = (Math.Min(top, y - (h / 2.0)), Math.Max(bottom, y + (h / 2.0)));
            found = true;
        }

        return found
            ? FocusPoint.Create(
                (left + right) / 2 / width,
                (top + bottom) / 2 / height,
                Math.Max(right - left, bottom - top) / Math.Max(width, height),
                aspect: width / (double)height)
            : null;
    }

    /// <summary>Panasonic AFPointPosition: 0–1 x, y.</summary>
    public static FocusPoint? Panasonic(Rational[]? raw) =>
        raw is { Length: >= 2 } && raw[0].Denominator != 0 && raw[1].Denominator != 0
            ? FocusPoint.Create(raw[0].ToDouble(), raw[1].ToDouble())
            : null;
}
