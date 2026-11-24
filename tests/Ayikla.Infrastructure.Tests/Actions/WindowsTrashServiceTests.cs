using Ayikla.Core.Actions;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>
/// Aşama 22 son inceleme: toplu geri yükleme kabuğa çakışma penceresi göstermeden gidiyordu; denemede özgün yoldaki yeni
/// dosyanın üzerine yazıldı (kural 3). Dolu yol ve aynı yola ikinci öğe kabuğa hiç gitmez. Bu testler çöpe bir şey göndermez.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WindowsTrashServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ayikla-geri-yukle").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    [Fact]
    public void Occupied_original_path_is_refused_before_the_shell_is_asked()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(_dir, "IMG_0001.CR2");
        File.WriteAllText(path, "yeni");

        var errors = new WindowsTrashService().RestoreAll([new TrashReceipt(path, DateTime.UtcNow, null)]);

        Assert.Equal("Özgün konumda artık başka bir dosya var; geri yüklenmedi.", Assert.Single(errors));
        Assert.Equal("yeni", File.ReadAllText(path));
    }

    [Fact]
    public void Second_item_for_the_same_path_is_not_restored_in_the_same_call()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(_dir, $"ayikla-yok-{Guid.NewGuid():N}.CR2");
        var receipt = new TrashReceipt(path, DateTime.UtcNow, null);

        var errors = new WindowsTrashService().RestoreAll([receipt, receipt]);

        Assert.Equal("Aynı konuma ikinci bir öğe geri yüklenmez; öğe çöpte kaldı.", errors[1]);
    }
}
