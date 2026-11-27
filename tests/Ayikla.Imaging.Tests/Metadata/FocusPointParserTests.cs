using Ayikla.Imaging.Metadata;
using MetadataExtractor;

namespace Ayikla.Imaging.Tests.Metadata;

/// <summary>
/// Aşama 23: makernote ham dizilerinden odak noktası. Değerler ExifTool'un aynı dosyalar için verdiği değerlerdir
/// (tests/samples ve kullanıcının Sony / Nikon kareleri); yerleşimler ExifTool Sony.pm / Nikon.pm / Canon.pm.
/// </summary>
public sealed class FocusPointParserTests
{
    [Fact]
    public void Sony_focus_location_is_width_height_x_y_in_sensor_pixels()
    {
        // ILCE-7RM4A, ExifTool: FocusLocation 6240 4160 2515 1915
        var focus = FocusPointParser.Sony([6240, 4160, 2515, 1915]);

        Assert.NotNull(focus);
        Assert.Equal(2515 / 6240.0, focus.X, 6);
        Assert.Equal(1915 / 4160.0, focus.Y, 6);
        Assert.False(focus.Approximate);
        Assert.Equal(6240 / 4160.0, focus.Aspect!.Value, 6);
    }

    [Fact]
    public void Sony_manual_focus_location_is_ignored()
    {
        // Son inceleme: elle odakta (manuel / adaptörlü objektif) kamera yine bir konum yazar; o nokta odaklanılan yer değildir.
        Assert.Null(FocusPointParser.Sony([6240, 4160, 2515, 1915], focusMode: 0));
        Assert.NotNull(FocusPointParser.Sony([6240, 4160, 2515, 1915], focusMode: 3)); // AF-C
    }

    [Theory]
    [InlineData(new ushort[] { 0, 0, 0, 0 })]
    [InlineData(new ushort[] { 6240, 4160, 7000, 100 })]
    [InlineData(new ushort[] { 6240, 4160 })]
    public void Sony_empty_or_broken_location_is_ignored(ushort[] raw) => Assert.Null(FocusPointParser.Sony(raw));

    [Fact]
    public void Nikon_mirrorless_af_area_centre_and_size()
    {
        // Z 6 (AFInfo2 0300), ExifTool: AFAreaXPosition 3024, Y 1160, 285×308, AFImage 6048×4024
        var raw = new byte[60];
        "0300"u8.CopyTo(raw);
        raw[4] = 2;
        raw[5] = 193;
        raw[7] = 1; // AFCoordinatesAvailable
        Put(raw, 0x2a, 6048);
        Put(raw, 0x2c, 4024);
        Put(raw, 0x2e, 3024);
        Put(raw, 0x30, 1160);
        Put(raw, 0x32, 285);
        Put(raw, 0x34, 308);

        var focus = FocusPointParser.Nikon(raw);

        Assert.NotNull(focus);
        Assert.Equal(3024 / 6048.0, focus.X, 6);
        Assert.Equal(1160 / 4024.0, focus.Y, 6);
        Assert.Equal(308 / 6048.0, focus.Size!.Value, 6);
        Assert.False(focus.Approximate);
    }

    [Fact]
    public void Nikon_big_endian_record_is_read_in_its_own_byte_order()
    {
        // Aşama 23 incelemesi: DX kırpmalı Z7 (5408×3600, büyük-endian) küçük-endian okununca da aralığa sığıyordu
        // (8213×4110, y = 7): nokta kenara düşerdi. Bayt sırası, AF görüntüsünün bilinen bir sensör oranına uyanı seçilir.
        var raw = new byte[60];
        "0300"u8.CopyTo(raw);
        raw[7] = 1;
        PutBig(raw, 0x2a, 5408);
        PutBig(raw, 0x2c, 3600);
        PutBig(raw, 0x2e, 2832);
        PutBig(raw, 0x30, 1792);

        var focus = FocusPointParser.Nikon(raw);

        Assert.NotNull(focus);
        Assert.Equal(2832 / 5408.0, focus.X, 6);
        Assert.Equal(1792 / 3600.0, focus.Y, 6);
    }

    private static void PutBig(byte[] raw, int offset, int value)
    {
        raw[offset] = (byte)(value >> 8);
        raw[offset + 1] = (byte)value;
    }

    [Fact]
    public void Nikon_mirrorless_without_coordinates_has_no_point()
    {
        var raw = new byte[60];
        "0300"u8.CopyTo(raw);
        Put(raw, 0x2a, 6048);
        Put(raw, 0x2c, 4024);
        Put(raw, 0x2e, 3024);
        Put(raw, 0x30, 1160);

        Assert.Null(FocusPointParser.Nikon(raw)); // bayt 7 = 0: kamera konum yazmadı (otomatik alan, odak yok)
    }

    [Fact]
    public void Nikon_expeed7_layout_uses_its_own_offsets()
    {
        var raw = new byte[90];
        "0400"u8.CopyTo(raw);
        raw[7] = 1;
        Put(raw, 0x3e, 8256);
        Put(raw, 0x40, 5504);
        Put(raw, 0x42, 2000);
        Put(raw, 0x44, 4000);

        var focus = FocusPointParser.Nikon(raw);

        Assert.NotNull(focus);
        Assert.Equal(2000 / 8256.0, focus.X, 6);
        Assert.Equal(4000 / 5504.0, focus.Y, 6);
    }

    [Theory]
    [InlineData(1, 0.5, 0.5)] // C6 (merkez)
    [InlineData(12, 0.5 - FocusPointParser.Nikon51ColumnStep, 0.5 - FocusPointParser.Nikon51RowStep)] // B5
    [InlineData(6, 0.5 + FocusPointParser.Nikon51ColumnStep, 0.5)] // C7
    [InlineData(46, 0.5 - (4 * FocusPointParser.Nikon51ColumnStep), 0.5 - (2 * FocusPointParser.Nikon51RowStep))] // A1: A sırası 2. sütundan başlar
    [InlineData(31, 0.5 + (5 * FocusPointParser.Nikon51ColumnStep), 0.5)] // C11
    public void Nikon_dslr_primary_point_maps_to_the_51_point_grid(byte index, double x, double y)
    {
        // D7500 (AFInfo2 0101): BULANIK1 PrimaryAFPoint B5 (12), NET2 C7 (6)
        var raw = new byte[84];
        "0101"u8.CopyTo(raw);
        raw[5] = 8;
        raw[6] = 1; // 51 nokta
        raw[0x44] = index;

        var focus = FocusPointParser.Nikon(raw);

        Assert.NotNull(focus);
        Assert.Equal(x, focus.X, 6);
        Assert.Equal(y, focus.Y, 6);
        Assert.True(focus.Approximate);
    }

    [Fact]
    public void Nikon_dslr_without_primary_point_or_with_other_schema_has_no_point()
    {
        var raw = new byte[84];
        "0101"u8.CopyTo(raw);
        raw[6] = 1;
        Assert.Null(FocusPointParser.Nikon(raw)); // PrimaryAFPoint 0 = (none)

        raw[0x44] = 5;
        raw[6] = 7; // 153 nokta (D500 / D850): ızgara tablosu yok
        Assert.Null(FocusPointParser.Nikon(raw));
    }

    [Theory]
    [InlineData(new byte[] { 48, 51 })]
    [InlineData(new byte[] { 57, 57, 57, 57, 0, 0, 0, 1 })]
    public void Nikon_short_or_unknown_records_are_ignored(byte[] raw) => Assert.Null(FocusPointParser.Nikon(raw));

    [Fact]
    public void Canon_points_in_focus_are_centre_relative_with_y_up()
    {
        // n = 3; yalnız 2. nokta odakta: x = +1000, y = −500 (EOS: Y yukarı pozitif → görüntüde merkezin altı)
        ushort[] raw =
        [
            0, 2, 3, 3, 6000, 4000, 6000, 4000,
            200, 200, 300,
            200, 200, 300,
            0, unchecked((ushort)-1500), 1000,
            0, 400, unchecked((ushort)-500),
            0b100,
        ];

        var focus = FocusPointParser.Canon(raw);

        Assert.NotNull(focus);
        Assert.Equal((3000 + 1000) / 6000.0, focus.X, 6);
        Assert.Equal((2000 + 500) / 4000.0, focus.Y, 6);
        Assert.Equal(300 / 6000.0, focus.Size!.Value, 6);
    }

    [Fact]
    public void Canon_several_points_in_focus_use_their_centre_and_extent()
    {
        ushort[] raw =
        [
            0, 2, 2, 2, 6000, 4000, 6000, 4000,
            200, 200,
            200, 200,
            unchecked((ushort)-1000), 1000,
            0, 0,
            0b11,
        ];

        var focus = FocusPointParser.Canon(raw);

        Assert.NotNull(focus);
        Assert.Equal(0.5, focus.X, 6);
        Assert.Equal(0.5, focus.Y, 6);
        Assert.Equal(2200 / 6000.0, focus.Size!.Value, 6);
    }

    [Fact]
    public void Canon_manual_focus_or_truncated_record_has_no_point()
    {
        ushort[] none = [0, 0, 2, 0, 6000, 4000, 6000, 4000, 200, 200, 200, 200, 0, 0, 0, 0, 0];
        Assert.Null(FocusPointParser.Canon(none));
        Assert.Null(FocusPointParser.Canon([0, 2, 63, 61, 6720, 4480, 6720, 4480, 218]));
    }

    [Fact]
    public void Panasonic_position_is_already_normalised()
    {
        var focus = FocusPointParser.Panasonic([new Rational(115, 256), new Rational(171, 256)]);

        Assert.NotNull(focus);
        Assert.Equal(115 / 256.0, focus.X, 6);
        Assert.Equal(171 / 256.0, focus.Y, 6);
        Assert.Null(FocusPointParser.Panasonic([new Rational(16777216, 1), new Rational(1, 2)]));
    }

    private static void Put(byte[] raw, int offset, int value)
    {
        raw[offset] = (byte)value;
        raw[offset + 1] = (byte)(value >> 8);
    }
}
