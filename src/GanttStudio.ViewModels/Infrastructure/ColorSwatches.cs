using GanttStudio.Core.Model;

namespace GanttStudio.ViewModels.Infrastructure;

/// <summary>Curated colours offered by colour pickers.</summary>
public static class ColorSwatches
{
    public static IReadOnlyList<string> All { get; } =
    [
        "#5B8DB8", "#4F9A9F", "#6FA38A", "#8FAF6A", "#C9A646", "#D08A4E", "#C26B4A", "#B56C7E", "#8C7BB8", "#A0765A",
        "#3E6E8E", "#2F7D6D", "#4E7D54", "#6F8F4E", "#B08A2E", "#B8692E", "#A8503A", "#984B63", "#6B5AA0", "#7D5A44",
        "#9DBAD6", "#97C7C4", "#A9CDB8", "#C3D3A2", "#E4CF8E", "#ECBD94", "#E3A891", "#DDA8B6", "#C3B8DD", "#CDB39F",
        "#2B2A28", "#4A4845", "#6E6B66", "#8E8A84", "#A7A29A", "#C9C4BC", "#C2453D", "#D9603B", "#E0A23A", "#FFFFFF",
    ];

    public static RgbColor Parse(string hex) => RgbColor.FromHex(hex);
}
