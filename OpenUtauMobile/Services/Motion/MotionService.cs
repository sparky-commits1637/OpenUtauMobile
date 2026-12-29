using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenUtau.Core.Util;

namespace OpenUtauMobile.Services.Motion;

/// <summary>
/// 全局动效开关与“最近一次点击位置”记录。
/// 弹窗等元素据此从用户点击的地方长出来，而不是凭空出现在屏幕中央。
/// </summary>
public static class MotionService
{
    /// <summary>点击位置有效期：超过这个时间才打开的弹窗（例如启动时弹出）不认为是点击触发的。</summary>
    private static readonly TimeSpan TapMaxAge = TimeSpan.FromMilliseconds(800);

    private static Point _lastTap;
    private static long _lastTapTicks = long.MinValue;
    private static TopLevel? _lastTapHost;
    private static TopLevel? _tracked;

    /// <summary>用户没有在设置里关闭动效时为 true。</summary>
    public static bool Enabled => !Preferences.Default.ReduceMotion;

    /// <summary>开始记录某个窗口里的点击位置（隧道阶段，不会影响任何控件的点击处理）。</summary>
    public static void TrackTaps(TopLevel host)
    {
        if (ReferenceEquals(_tracked, host)) return;
        _tracked = host;
        host.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TopLevel host) return;
        _lastTap = e.GetPosition(host);
        _lastTapTicks = Environment.TickCount64;
        _lastTapHost = host;
    }

    /// <summary>读取最近一次点击位置；太久以前的点击返回 null。</summary>
    public static Point? RecentTap(TopLevel host)
    {
        if (!ReferenceEquals(_lastTapHost, host)) return null;
        return Environment.TickCount64 - _lastTapTicks <= TapMaxAge.TotalMilliseconds ? _lastTap : null;
    }
}
