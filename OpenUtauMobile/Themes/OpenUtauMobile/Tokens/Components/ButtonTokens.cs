using Avalonia;
using OpenUtauMobile.Themes.OpenUtauMobile.Tokens.Foundation;

namespace OpenUtauMobile.Themes.OpenUtauMobile.Tokens.Components;

/// <summary>按钮家族共享的内容留白、圆角和键盘焦点轮廓。</summary>
public static class ButtonTokens
{
    public static Thickness Padding => new(16, 10);
    public static CornerRadius CornerRadius => ShapeTokens.CornerM;
    // 28dp 不小于操作按钮高度的一半，常态仍呈胶囊形；同时它是有限值，按下时才能平滑过渡到方圆形。
    public static CornerRadius ActionCornerRadius => ShapeTokens.CornerExtraLarge;
    /// <summary>按下时按钮变形后的圆角（Material 3 Expressive 的按压形变）。</summary>
    public static CornerRadius PressedCornerRadius => ShapeTokens.CornerL;
    public static Thickness ActionPadding => new(24, 8);
    public static Thickness TextActionPadding => new(12, 8);
    public static double ActionMinHeight => 40d;
    public static Thickness FocusThickness => new(2);
    public static Thickness FocusInset => new(-3);
}
