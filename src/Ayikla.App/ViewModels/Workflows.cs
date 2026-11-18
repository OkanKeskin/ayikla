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

    public static IReadOnlyList<WorkflowOption> All { get; } =
    [
        new(Cull, "Fotoğrafları yükle ve ayıkla",
            "Bulanık, karanlık, patlak ve gözü kapalı kareleri bulur; seri çekimlerde en iyi kareyi önerir.", "1"),
        new(People, "Önemli kişilere odaklan",
            "Fotoğraflar yüklenince karelerde görünen kişilerden önemli olanları (ör. gelin, damat) seçersiniz; gözü kapalı " +
            "kontrolü yalnız onlara bakar, diğer kişiler hesaba katılmaz.", "2"),
    ];

    /// <summary>Kimliğe göre seçenek; bilinmeyen ya da boş kimlikte varsayılan.</summary>
    public static WorkflowOption Find(string? id) => All.FirstOrDefault(w => w.Id == id) ?? All[0];
}
