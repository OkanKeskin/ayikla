using Ayikla.Core.Localization;
using Ayikla.Infrastructure.Actions;
using Ayikla.Infrastructure.Caching;

namespace Ayikla.Infrastructure.Tests.Localization;

/// <summary>Aşama 34: altyapı mesajlarının İngilizcesi.</summary>
public class EnglishInfrastructureTextTests
{
    [Fact]
    public void Recycle_bin_room_message_follows_language()
    {
        using (L.Use(UiLanguage.English))
        {
            Assert.StartsWith("Could not read how much space the Recycle Bin has", WindowsRecycleBinPolicy.RoomDecision(0, null, 1));
            Assert.StartsWith("Preview could not be read", ThumbnailService.PreviewFailedMessage);
        }

        Assert.StartsWith("Çöp kutusunda ne kadar yer olduğu okunamadı", WindowsRecycleBinPolicy.RoomDecision(0, null, 1));
        Assert.Equal("Önizleme alınamadı", ThumbnailService.PreviewFailedMessage);
    }
}
