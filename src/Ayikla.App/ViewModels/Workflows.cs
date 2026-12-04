using Ayikla.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ayikla.App.ViewModels;

/// <summary>Açılış ekranındaki kart: seçenek ve seçili olup olmadığı.</summary>
public sealed partial class WorkflowCard(WorkflowOption option) : ObservableObject
{
    public WorkflowOption Option { get; } = option;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Açılış ekranındaki iş akışı seçeneği (Aşama 15).</summary>
/// <param name="Shortcut">Açılış ekranında klavye kısayolu (1, 2…).</param>
public sealed record WorkflowOption(string Id, string Title, string Description, string Shortcut);

/// <summary>
/// İş akışları (Aşama 15). Genişletilebilir: yeni bir seçenek buraya yeni bir kayıt olarak eklenir; seçilen kimlik ayarlarda
/// saklanır, bilinmeyen kimlik varsayılana (<see cref="Cull"/>) düşer.
/// </summary>
public static class Workflows
{
    /// <summary>Fotoğrafları yükle ve ayıkla (bugünkü akış).</summary>
    public const string Cull = "ayikla";

    /// <summary>Önemli kişileri seç, göz kontrolü yalnız onlara baksın.</summary>
    public const string People = "kisiler";

    public static IReadOnlyList<WorkflowOption> All =>
    [
        new(Cull, L.T("Fotoğrafları yükle ve ayıkla", "Load and cull photos"),
            L.T("Bulanık, karanlık, patlak ve gözü kapalı kareleri bulur; seri çekimlerde en iyi kareyi önerir.",
                "Finds blurry, dark, overexposed and closed-eye photos; recommends the best photo in bursts."), "1"),
        new(People, L.T("Önemli kişilere odaklan", "Focus on key people"),
            L.T("Fotoğraflar yüklenince karelerde görünen kişilerden önemli olanları (ör. gelin, damat) seçersiniz; gözü kapalı " +
                "kontrolü yalnız onlara bakar, diğer kişiler hesaba katılmaz.",
                "Once photos are loaded, you pick the key people (e.g. bride, groom) among those found in the photos; the " +
                "closed-eyes check looks only at them and ignores everyone else."), "2"),
    ];

    /// <summary>Kimliğe göre seçenek; bilinmeyen ya da boş kimlikte varsayılan.</summary>
    public static WorkflowOption Find(string? id) => All.FirstOrDefault(w => w.Id == id) ?? All[0];
}
