using Ayikla.Core.Localization;

namespace Ayikla.Core.Tests.Localization;

/// <summary>Aşama 34: arayüz dili.</summary>
public class LTests
{
    [Fact]
    public void Turkish_is_the_default()
    {
        Assert.Equal("Bulanık", L.T("Bulanık", "Blurry"));
        Assert.Equal("tr-TR", L.Culture.Name);
    }

    [Fact]
    public async Task Scoped_language_applies_only_inside_its_scope_and_flow()
    {
        using (L.Use(UiLanguage.English))
        {
            Assert.Equal("Blurry", L.T("Bulanık", "Blurry"));
            Assert.Equal("en-US", L.Culture.Name);
            Assert.Equal("Blurry", await Task.Run(() => L.T("Bulanık", "Blurry")));
            Assert.Equal("Bulanık", await Task.Run(() => { using (L.Use(UiLanguage.Turkish)) { return L.T("Bulanık", "Blurry"); } }));
            Assert.Equal(UiLanguage.English, L.Current);
        }

        Assert.Equal(UiLanguage.Turkish, L.Current);
    }
}
