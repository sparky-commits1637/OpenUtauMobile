using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace OpenUtauMobile.Themes.OpenUtauMobile.Runtime.Generation;

/// <summary>
/// 主题风格：在 Material 自动生成的 Sem.Color.* 之上，按亮/暗两套覆盖指定令牌。
/// 配色参考 OpenUtau 桌面版（MIT）的 LightTheme / DarkTheme。
/// </summary>
public static class ThemeStyles
{
    public const string DefaultId = "default";
    public const string OpenUtauPcId = "openutau-pc";

    public static string CurrentId { get; set; } = DefaultId;

    public static IReadOnlyList<(string Id, string Name)> All { get; } =
    [
        (DefaultId, "Material (follows theme color)"),
        (OpenUtauPcId, "OpenUtau PC"),
    ];

    private static readonly Dictionary<string, string> PcLight = new()
    {
        ["Surface"] = "#FFFFFF", ["Background"] = "#FFFFFF", ["OnSurface"] = "#1F1F1F", ["OnBackground"] = "#1F1F1F",
        ["SurfaceDim"] = "#E6E6E6", ["SurfaceBright"] = "#FFFFFF", ["SurfaceVariant"] = "#EDEDED",
        ["SurfaceContainerLowest"] = "#FFFFFF", ["SurfaceContainerLow"] = "#F7F7F7", ["SurfaceContainer"] = "#F0F0F0",
        ["SurfaceContainerHigh"] = "#E8E8E8", ["SurfaceContainerHighest"] = "#DEDEDE",
        ["OnSurfaceVariant"] = "#4F4F4F", ["Outline"] = "#767676", ["OutlineVariant"] = "#C4C4C4",
        ["Primary"] = "#1676CC", ["OnPrimary"] = "#FFFFFF", ["PrimaryContainer"] = "#D4E9FA", ["OnPrimaryContainer"] = "#0B3A63",
        ["PrimaryHover"] = "#D4E9FA", ["PrimaryPressed"] = "#90CAF9", ["InversePrimary"] = "#90CAF9",
        ["Secondary"] = "#C2185B", ["OnSecondary"] = "#FFFFFF", ["SecondaryContainer"] = "#FFD9E6", ["OnSecondaryContainer"] = "#5C0B28",
        ["Tertiary"] = "#6B5F73", ["OnTertiary"] = "#FFFFFF", ["TertiaryContainer"] = "#E9DEF0", ["OnTertiaryContainer"] = "#2A2230",
        ["InverseSurface"] = "#303030", ["InverseOnSurface"] = "#F5F5F5",
        ["WhiteKey"] = "#FFFFFF", ["WhiteKey.Background"] = "#FFFFFF",
        ["GridBar"] = "#AFA3B5",
        ["BlackKey"] = "#FF347C", ["BlackKey.Background"] = "#F0F0F0", ["CenterKey"] = "#FFDDE6",
    };

    private static readonly Dictionary<string, string> PcDark = new()
    {
        ["Surface"] = "#26232C", ["Background"] = "#26232C", ["OnSurface"] = "#CDCAD4", ["OnBackground"] = "#CDCAD4",
        ["SurfaceDim"] = "#1E1C23", ["SurfaceBright"] = "#3A3544", ["SurfaceVariant"] = "#36313F",
        ["SurfaceContainerLowest"] = "#1E1C23", ["SurfaceContainerLow"] = "#2C2933", ["SurfaceContainer"] = "#302C38",
        ["SurfaceContainerHigh"] = "#36313F", ["SurfaceContainerHighest"] = "#423D4E",
        ["OnSurfaceVariant"] = "#B0ABBC", ["Outline"] = "#878096", ["OutlineVariant"] = "#544E60",
        ["Primary"] = "#4EA6EA", ["OnPrimary"] = "#06233E", ["PrimaryContainer"] = "#1E4A73", ["OnPrimaryContainer"] = "#D4E9FA",
        ["PrimaryHover"] = "#245685", ["PrimaryPressed"] = "#90CAF9", ["InversePrimary"] = "#1E88E5",
        ["Secondary"] = "#FF679D", ["OnSecondary"] = "#4A0A24", ["SecondaryContainer"] = "#7A2347", ["OnSecondaryContainer"] = "#FFD9E6",
        ["Tertiary"] = "#B0ABBC", ["OnTertiary"] = "#26232C", ["TertiaryContainer"] = "#484255", ["OnTertiaryContainer"] = "#E9E6F0",
        ["InverseSurface"] = "#E9E6F0", ["InverseOnSurface"] = "#26232C",
        ["WhiteKey"] = "#CC527C", ["WhiteKey.Background"] = "#2C2933",
        ["GridBar"] = "#615B73",
        ["BlackKey"] = "#CDCAD4", ["BlackKey.Background"] = "#302C38", ["CenterKey"] = "#CCA5B0",
    };

    /// <summary>按当前风格覆盖生成结果；默认风格原样返回。</summary>
    public static IReadOnlyDictionary<string, Color> Apply(IReadOnlyDictionary<string, Color> generated, ThemeVariant variant)
    {
        if (CurrentId != OpenUtauPcId) return generated;
        Dictionary<string, string> set = variant == ThemeVariant.Dark ? PcDark : PcLight;
        Dictionary<string, Color> result = new(generated);
        foreach (KeyValuePair<string, string> pair in set)
        {
            if (Color.TryParse(pair.Value, out Color c)) result["Sem.Color." + pair.Key] = c;
        }
        return result;
    }

    private static readonly (string Key, object Value)[] PcShapeResources =
    [
        // 形状：直角、细边，接近桌面版的扁平控件。
        ("ControlCornerRadius", new CornerRadius(2)),
        ("OverlayCornerRadius", new CornerRadius(3)),
        ("TabBarCornerRadius", new CornerRadius(0)),
        // 字号与间距：沿用桌面版的紧凑尺寸（取自 Compact 密度表，触控高度略放宽）。
        ("ControlContentThemeFontSize", 13d),
        ("TextControlThemeMinHeight", 28d),
        ("TextControlThemePadding", new Thickness(6, 3)),
        ("ComboBoxMinHeight", 28d),
        ("ComboBoxPadding", new Thickness(8, 2, 0, 3)),
        ("ButtonPadding", new Thickness(10, 5)),
        ("ListBoxItemPadding", new Thickness(6, 3)),
        ("TabItemMinHeight", 30d),
        ("CheckBoxMinHeight", 28d),
        ("RadioButtonMinHeight", 28d),
    ];

    /// <summary>
    /// 把 PC 风格的形状与间距资源写入应用级资源（优先于主题自带值）；切回默认风格时移除。
    /// </summary>
    public static void ApplyShapeResources()
    {
        if (Application.Current?.Resources is not { } resources) return;
        bool pc = CurrentId == OpenUtauPcId;
        foreach ((string key, object value) in PcShapeResources)
        {
            if (pc) resources[key] = value;
            else resources.Remove(key);
        }
    }

    /// <summary>供对比度检查脚本读取的原始表。</summary>
    internal static IReadOnlyDictionary<string, string> Raw(bool dark) => dark ? PcDark : PcLight;
}
