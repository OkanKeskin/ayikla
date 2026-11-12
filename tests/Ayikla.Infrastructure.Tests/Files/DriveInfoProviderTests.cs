using Ayikla.Infrastructure.Files;

namespace Ayikla.Infrastructure.Tests.Files;

public class DriveInfoProviderTests
{
    [Fact]
    public void Cfexpress_reader_reporting_fixed_is_still_a_card_when_dcim_is_at_the_root()
    {
        // CFexpress / NVMe ve bazı USB kart okuyucular "Fixed" bildirir; kameranın DCIM klasörü kartı ele verir.
        var provider = new DriveInfoProvider(_ => DriveType.Fixed, dir => string.Equals(dir, @"E:\DCIM", StringComparison.OrdinalIgnoreCase));

        Assert.True(provider.IsRemovable(@"E:\DCIM\100NCZ_9\DSC_0001.NEF"));
    }

    [Fact]
    public void Fixed_disk_without_dcim_at_the_root_is_not_a_card()
    {
        var provider = new DriveInfoProvider(_ => DriveType.Fixed, _ => false);

        Assert.False(provider.IsRemovable(@"D:\Fotoğraflar\2026\DSC_0001.NEF"));
    }

    [Fact]
    public void Removable_drive_type_is_a_card()
    {
        var provider = new DriveInfoProvider(_ => DriveType.Removable, _ => false);

        Assert.True(provider.IsRemovable(@"F:\foto.jpg"));
    }

    [Fact]
    public void Network_path_is_not_a_card()
    {
        var provider = new DriveInfoProvider(_ => throw new ArgumentException("UNC"), _ => false);

        Assert.False(provider.IsRemovable(@"\\nas\foto\DSC_0001.NEF"));
    }
}
