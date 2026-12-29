using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenUtauMobile.Services.Editor;

namespace OpenUtauMobile.Services.Motion;

/// <summary>
/// 弹窗入场动效：从用户点击的位置附近弹簧式长出来，只有极轻微的过冲。
/// 用与镜头相同的弹簧积分驱动，不依赖 XAML 缓动类型。
/// </summary>
public static class PopupMotion
{
    /// <summary>弹簧频率（Hz）。越大越快，约 2.6 时整段动画不到 0.4 秒。</summary>
    private const double Frequency = 2.6;

    /// <summary>阻尼比。0.72 时过冲约 3%，有弹性但不会晃。</summary>
    private const double Damping = 0.72;

    /// <summary>起始缩放。</summary>
    private const double StartScale = 0.88;

    /// <summary>起点从弹窗中心向点击位置偏移的比例，以及最大偏移像素。</summary>
    private const double PullToTap = 0.35;
    private const double MaxPull = 160;

    /// <summary>播放入场动效；动效关闭时什么也不做。</summary>
    public static void PlayEntrance(Control popup, TopLevel host)
    {
        if (!MotionService.Enabled) return;

        ScaleTransform scale = new(StartScale, StartScale);
        TranslateTransform move = new();
        popup.RenderTransformOrigin = RelativePoint.Center;
        popup.RenderTransform = new TransformGroup { Children = [scale, move] };
        popup.Opacity = 0;

        double position = 0, velocity = 0, startX = 0, startY = 0;
        TimeSpan? last = null;
        host.RequestAnimationFrame(Frame);
        return;

        void Frame(TimeSpan timestamp)
        {
            if (last == null)
            {
                // 第一帧时布局已完成，此时才能拿到弹窗的真实位置。
                if (MotionService.RecentTap(host) is { } tap
                    && popup.TranslatePoint(new Point(popup.Bounds.Width / 2, popup.Bounds.Height / 2), host) is { } center)
                {
                    double dx = (tap.X - center.X) * PullToTap, dy = (tap.Y - center.Y) * PullToTap;
                    double length = Math.Sqrt(dx * dx + dy * dy);
                    double limit = length > MaxPull ? MaxPull / length : 1;
                    startX = dx * limit;
                    startY = dy * limit;
                }
                last = timestamp;
            }
            double dt = Math.Min(0.05, (timestamp - last.Value).TotalSeconds);
            last = timestamp;
            SpringSmoother.Step(ref position, ref velocity, 1, dt, Frequency, Damping);

            scale.ScaleX = scale.ScaleY = StartScale + (1 - StartScale) * position;
            move.X = startX * (1 - position);
            move.Y = startY * (1 - position);
            popup.Opacity = Math.Clamp(position * 2.5, 0, 1);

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
