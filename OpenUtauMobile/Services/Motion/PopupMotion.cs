using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenUtauMobile.Services.Editor;

namespace OpenUtauMobile.Services.Motion;

/// <summary>
/// 弹窗入场动效：以点击点为中心，从按钮大小弹簧式展开，只有极轻微的过冲。
/// 用与镜头相同的弹簧积分驱动，不依赖 XAML 缓动类型。
/// </summary>
public static class PopupMotion
{
    /// <summary>弹簧频率（Hz）与阻尼比。0.8 的阻尼只有约 1.5% 过冲，接近 iOS 的 snappy。</summary>
    private const double Frequency = 3.0;
    private const double Damping = 0.8;

    /// <summary>有点击位置时从按钮大小长出来；没有点击位置时只做轻微缩放。</summary>
    private const double StartScaleFromTap = 0.18;
    private const double StartScaleNoTap = 0.9;

    /// <summary>播放入场动效；动效关闭时什么也不做。</summary>
    public static void PlayEntrance(Control popup, TopLevel host)
    {
        if (!MotionService.Enabled) return;

        double startScale = StartScaleNoTap;
        ScaleTransform scale = new(startScale, startScale);
        popup.RenderTransformOrigin = RelativePoint.Center;
        popup.RenderTransform = scale;
        popup.Opacity = 0;

        double position = 0, velocity = 0;
        TimeSpan? last = null;
        host.RequestAnimationFrame(Frame);
        return;

        void Frame(TimeSpan timestamp)
        {
            if (last == null)
            {
                // 第一帧时布局已完成：把缩放中心设在点击点（换算到弹窗自身坐标），弹窗就从按钮处展开。
                if (MotionService.RecentTap(host) is { } tap
                    && host.TranslatePoint(tap, popup) is { } local)
                {
                    popup.RenderTransformOrigin = new RelativePoint(local.X, local.Y, RelativeUnit.Absolute);
                    startScale = StartScaleFromTap;
                    scale.ScaleX = scale.ScaleY = startScale;
                }
                last = timestamp;
            }
            double dt = Math.Min(0.05, (timestamp - last.Value).TotalSeconds);
            last = timestamp;
            SpringSmoother.Step(ref position, ref velocity, 1, dt, Frequency, Damping);

            scale.ScaleX = scale.ScaleY = startScale + (1 - startScale) * position;
            popup.Opacity = Math.Clamp(position * 3, 0, 1);

            if (Math.Abs(1 - position) < 0.002 && Math.Abs(velocity) < 0.01)
            {
                popup.ClearValue(Visual.OpacityProperty);
                popup.ClearValue(Visual.RenderTransformProperty);
                popup.ClearValue(Visual.RenderTransformOriginProperty);
                return;
            }
            host.RequestAnimationFrame(Frame);
        }
    }
}
