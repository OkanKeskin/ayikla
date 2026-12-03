using System.Text.RegularExpressions;
using Ayikla.App.Localization;
using Ayikla.Core.Localization;

namespace Ayikla.App.Tests.Localization;

/// <summary>Aşama 34: görünümlerdeki her metin iki dilde; sabit (çevrilmemiş) metin kalmaz.</summary>
public partial class UiTextTests
{
    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Ayikla.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Ayikla.sln bulunamadı.");
    }

    private static IEnumerable<(string File, string Text)> Views() =>
        Directory.EnumerateFiles(Path.Combine(Root(), "src", "Ayikla.App", "Views"), "*.axaml")
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    [GeneratedRegex(@"\{l:T\s+([A-Za-z0-9_]+)\s*\}")]
    private static partial Regex KeyUse();

    [GeneratedRegex(@"\b(Text|Content|OnContent|OffContent|ToolTip.Tip|Watermark|PlaceholderText|Title|Header|AutomationProperties\.Name|AutomationProperties\.HelpText)=""([^""{][^""]*)""")]
    private static partial Regex LiteralAttribute();

    [GeneratedRegex(@">\s*([^<>{}]*\p{L}[^<>{}]*?)\s*<")]
    private static partial Regex LiteralContent();

    [Fact]
    public void Every_key_used_in_a_view_has_both_languages()
    {
        var keys = Views().SelectMany(v => KeyUse().Matches(v.Text).Select(m => (v.File, Key: m.Groups[1].Value))).ToList();

        Assert.NotEmpty(keys);
        Assert.All(keys, k =>
        {
            Assert.True(UiText.Entries.TryGetValue(k.Key, out var text), $"{k.File}: {k.Key} sözlükte yok");
            Assert.False(string.IsNullOrWhiteSpace(text.Tr), $"{k.Key}: Türkçe boş");
            Assert.False(string.IsNullOrWhiteSpace(text.En), $"{k.Key}: İngilizce boş");
        });
    }

    [Fact]
    public void Views_have_no_untranslated_literal_text()
    {
        var literals = Views()
            .SelectMany(v => LiteralAttribute().Matches(v.Text).Select(m => $"{v.File}: {m.Groups[1].Value}=\"{m.Groups[2].Value}\"")
                .Concat(LiteralContent().Matches(Regex.Replace(v.Text, "<!--.*?-->", string.Empty, RegexOptions.Singleline)).Select(m => $"{v.File}: >{m.Groups[1].Value}<")))
            .Where(s => s.Any(char.IsLetter) && Regex.IsMatch(s[(s.IndexOf(':') + 1)..].Split('=').Last(), @"\p{L}"))
            .ToList();

        Assert.True(literals.Count == 0, string.Join(Environment.NewLine, literals));
    }

    [GeneratedRegex(@"\b(StringFormat|FallbackValue|TargetNullValue)='([^']*\p{L}[^']*)'")]
    private static partial Regex LiteralInBinding();

    [Fact]
    public void Bindings_carry_no_untranslated_text()
    {
        // Aşama 34 incelemesi: StringFormat='Tut {0}' koruma testinden kaçıyordu (değer "{" ile başlıyor).
        var literals = Views()
            .SelectMany(v => LiteralInBinding().Matches(v.Text).Select(m => $"{v.File}: {m.Groups[1].Value}='{m.Groups[2].Value}'"))
            .ToList();

        Assert.True(literals.Count == 0, string.Join(Environment.NewLine, literals));
    }

    [Fact]
    public void Lookup_follows_the_language()
    {
        var key = UiText.Entries.Keys.First();

        Assert.Equal(UiText.Entries[key].Tr, UiText.Get(key));
        using (L.Use(UiLanguage.English))
        {
            Assert.Equal(UiText.Entries[key].En, UiText.Get(key));
        }
    }
}
