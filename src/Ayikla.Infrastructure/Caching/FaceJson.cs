using System.Text.Json;
using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Infrastructure.Caching;

/// <summary>
/// Yüz, göz ve odak noktası (Aşama 23) sonuçlarının önbellekteki JSON biçimi. OpenCV <see cref="Rect"/> türetilmiş özellikler taşıdığı için
/// doğrudan serileştirilmez; sade aktarım kayıtları kullanılır.
/// </summary>
internal static class FaceJson
{
    public static string? Write(IReadOnlyList<FaceAnalysis> faces) =>
        faces.Count == 0 ? null : JsonSerializer.Serialize(faces.Select(ToDto).ToList());

    /// <summary>Bozuk JSON yüzsüz sayılır (Aşama 27): tek bozuk satır analizin tamamını durdurmasın.</summary>
    public static IReadOnlyList<FaceAnalysis> Read(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<FaceDto>>(json)?.Select(FromDto).ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string? WriteFocus(FocusAnalysis? focus) => focus is null ? null : JsonSerializer.Serialize(focus);

    public static FocusAnalysis? ReadFocus(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<FocusAnalysis>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static FaceDto ToDto(FaceAnalysis face) => new(
        face.Bounds.X,
        face.Bounds.Y,
        face.Bounds.Width,
        face.Bounds.Height,
        face.Eyes?.Openness,
        face.Eyes?.Eyes.Select(e => new EyeDto(e.ScleraRatio, e.BlobAspect, e.IrisCircle, e.DarkBandRatio, e.Openness)).ToList(),
        face.Appearance?.Clothing,
        face.Appearance?.Hair,
        face.Appearance?.Skin,
        face.ByModel ? true : null,
        face.RuleOpenness);

    private static FaceAnalysis FromDto(FaceDto dto) => new(
        new Rect(dto.X, dto.Y, dto.W, dto.H),
        dto.Openness is { } openness
            ? new EyeResult(openness, (dto.Eyes ?? []).Select(e => new EyeMeasure(e.Sclera, e.Aspect, e.Iris, e.Band, e.Openness)).ToList())
            : null,
        dto.Clothing is null && dto.Hair is null && dto.Skin is null ? null : new FaceAppearance(dto.Clothing ?? [], dto.Hair ?? [], dto.Skin ?? []),
        dto.Model == true,
        dto.RuleOpenness);

    private sealed record FaceDto(
        int X, int Y, int W, int H, double? Openness, List<EyeDto>? Eyes, float[]? Clothing = null, float[]? Hair = null, float[]? Skin = null,
        bool? Model = null, double? RuleOpenness = null);

    private sealed record EyeDto(double Sclera, double Aspect, bool Iris, double Band, double Openness);
}
