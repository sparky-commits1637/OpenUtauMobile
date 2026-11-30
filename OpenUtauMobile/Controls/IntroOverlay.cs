using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace OpenUtauMobile.Controls;

/// <summary>
/// 启动动画：Logo 由各图层逐步绘制，并在加载期间停在完整画面；加载完成后继续播放
/// （图层退出 → 粉色条纹铺满图标 → 放大 → 淡出并揭开主界面）。
/// 叠加在导航页之上，由 <see cref="RequestFinish"/> 通知“可以继续”，并在合适时机触发进入主页的导航。
/// </summary>
public sealed class IntroOverlay : Control
{
    // ---- 时间线（秒） ----
    private const double HoldAt = 2.45;      // 完整 Logo 的静止帧
    private const double NavigateAt = 4.7;   // 此时已被不透明遮挡，可以切换到主页
    private const double CoverAt = 4.9;      // 之后开始揭开主界面
    private const double EndAt = 5.9;

    private static IntroOverlay? _current;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private double _t;
    private bool _active;
    private bool _finishRequested;
    private bool _navigated;
    private Action? _navigate;
    private Control? _pageHost;

    public IntroOverlay()
    {
        IsVisible = false;
        _timer.Tick += (_, _) => Tick();
    }

    // ---- 公共入口 ----

    /// <summary>开始播放（仅在应用刚启动、仍处于启动页时调用）。</summary>
    public void Start(Control pageHost, bool shouldPlay)
    {
        _current = this;
        if (!shouldPlay || _active) return;
        _pageHost = pageHost;
        _t = 0;
        _finishRequested = false;
        _navigated = false;
        _active = true;
        IsVisible = true;
        _clock.Restart();
        _timer.Start();
    }

    /// <summary>加载完成：动画继续播放，并在合适时机执行 <paramref name="navigate"/>（进入主页）。</summary>
    public static void RequestFinish(Action navigate)
    {
        if (_current is { _active: true } overlay)
        {
            overlay._navigate = navigate;
            overlay._finishRequested = true;
        }
        else
        {
            navigate();
        }
    }

    /// <summary>初始化失败等情况：立刻移除动画，让错误提示可见。</summary>
    public static void Abort()
    {
        if (_current is { _active: true } overlay) overlay.Finish();
    }

    // ---- 帧推进 ----

    private void Tick()
    {
        double dt = Math.Min(_clock.Elapsed.TotalSeconds, 0.05); // 启动初期界面线程忙，限制步长以免跳帧
        _clock.Restart();

        double next = _t + dt;
        if (!_finishRequested && next > HoldAt) next = HoldAt;   // 等待加载：停在静止帧
        _t = next;

        if (_t >= NavigateAt && !_navigated)
        {
            _navigated = true;
            _navigate?.Invoke();
        }
        ApplyPageReveal();
        if (_t >= EndAt) { Finish(); return; }
        InvalidateVisual();
    }

    private void ApplyPageReveal()
    {
        if (_pageHost is null) return;
        if (_t < CoverAt) return;
        double rev = Seg(_t, 5.0, EndAt);
        double e = 1 - OutCubic(rev);
        _pageHost.Effect = e > 0.01 ? new BlurEffect { Radius = e * 24 } : null;
        double scale = 1.05 - 0.05 * OutCubic(rev);
        _pageHost.RenderTransformOrigin = RelativePoint.Center;
        _pageHost.RenderTransform = new ScaleTransform(scale, scale);
    }

    private void Finish()
    {
        _timer.Stop();
        _active = false;
        if (_pageHost is not null)
        {
            _pageHost.Effect = null;
            _pageHost.RenderTransform = null;
        }
        if (!_navigated) { _navigated = true; _navigate?.Invoke(); }
        IsVisible = false;
    }

    // ---- 缓动 ----

    private static double Seg(double t, double a, double b) => Math.Clamp((t - a) / (b - a), 0, 1);
    private static double OutCubic(double p) => 1 - Math.Pow(1 - p, 3);
    private static double InOutCubic(double p) => p < .5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2;
    private static double InOutSine(double p) => -(Math.Cos(Math.PI * p) - 1) / 2;
    private static double Lerp(double a, double b, double p) => a + (b - a) * p;

    // ---- 图层（来自 logo 的 240×240 矢量；F0 = 奇偶填充） ----

    internal static readonly Geometry DarkBand = Geometry.Parse("F0 M 0 197.37 L 0 95.14 L 240 44.14 L 240 146.36 Z");
    internal static readonly Geometry PinkBase = Geometry.Parse("F0 M 240 145.49 L 240 240 L 0 240 L 0 196.51 Z");
    internal static readonly Geometry BlueTop = Geometry.Parse("F0 M 240 44.73 L 0 95.74 L 0 0 L 240 0 Z");
    internal static readonly Geometry WhiteU = Geometry.Parse("F0 M 177.26 58 L 177.26 60.48 C 177.251 63.459 176.059 66.316 173.949 68.419 C 171.84 70.522 168.979 71.704 166 71.704 C 163.021 71.704 160.16 70.522 158.051 68.419 C 155.941 66.316 154.749 63.459 154.74 60.48 L 154.74 40 L 132 40 L 132 60.85 C 132 79.33 147.05 94 166 94 C 184.72 94 200 79.33 200 60.85 L 200 53.21 Z");
    internal static readonly Geometry WhiteRing = Geometry.Parse("F1 M 40 158.11 C 40.029 169.242 44.483 179.918 52.373 187.77 C 60.264 195.623 70.961 200.025 82.093 200 C 93.225 199.975 103.903 195.526 111.758 187.638 C 119.614 179.751 124.02 169.055 124 157.923 C 123.979 146.791 119.534 136.112 111.65 128.253 C 103.766 120.395 93.072 115.984 81.94 116 C 74.555 115.984 67.295 117.923 60.902 121.62 C 54.508 125.316 49.205 130.641 45.535 137.049 C 41.864 143.457 39.954 150.725 40 158.11 Z M 102 158 C 102 163.299 99.894 168.386 96.149 172.135 C 92.404 175.884 87.319 177.995 82.02 178 C 76.721 178.005 71.632 175.904 67.879 172.163 C 64.127 168.422 62.011 163.339 62 158.04 C 61.989 152.741 64.085 147.649 67.823 143.893 C 71.56 140.137 76.641 138.016 81.94 138 C 87.244 138.013 92.333 140.124 96.089 143.869 C 99.845 147.614 101.971 152.696 102 158 Z");

    internal static readonly IBrush Pink = new SolidColorBrush(Color.Parse("#ff71a3"));
    internal static readonly IBrush Plate = new SolidColorBrush(Color.Parse("#333333"));
    internal static readonly IBrush Blue = new SolidColorBrush(Color.Parse("#4ea6ea"));
    internal static readonly IBrush White = new SolidColorBrush(Color.Parse("#ffffff"));

    /// <summary>“U”的中心线（用于逐段描绘），含向上延伸的两端，保证形状完整露出。</summary>
    private static readonly (Point P, double Len)[] UPath = BuildUPath();

    private static (Point, double)[] BuildUPath()
    {
        List<Point> pts = [new(143, 36), new(143, 60.8)];
        void Cubic(Point a, Point b, Point c, Point d)
        {
            for (int i = 1; i <= 24; i++)
            {
                double u = i / 24.0, v = 1 - u;
                pts.Add(new Point(
                    v * v * v * a.X + 3 * v * v * u * b.X + 3 * v * u * u * c.X + u * u * u * d.X,
                    v * v * v * a.Y + 3 * v * v * u * b.Y + 3 * v * u * u * c.Y + u * u * u * d.Y));
            }
        }
        Cubic(new(143, 60.8), new(143, 74), new(153, 83), new(166, 83));
        Cubic(new(166, 83), new(180, 83), new(189, 72), new(189, 58));
        pts.Add(new Point(189, 36));
        (Point, double)[] result = new (Point, double)[pts.Count];
        double len = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0) len += Math.Sqrt(Math.Pow(pts[i].X - pts[i - 1].X, 2) + Math.Pow(pts[i].Y - pts[i - 1].Y, 2));
            result[i] = (pts[i], len);
        }
        return result;
    }

    /// <summary>沿“U”中心线前进 <paramref name="p"/>（0–1）的粗线条（平头），用作遮罩以实现“描绘进度”。</summary>
    internal static Geometry? UStrokeClip(double p)
    {
        if (p <= 0.004) return null;
        double target = UPath[^1].Len * Math.Min(p, 1);
        List<Point> line = [UPath[0].P];
        for (int i = 1; i < UPath.Length; i++)
        {
            if (UPath[i].Len <= target) { line.Add(UPath[i].P); continue; }
            double f = (target - UPath[i - 1].Len) / (UPath[i].Len - UPath[i - 1].Len);
            line.Add(new Point(Lerp(UPath[i - 1].P.X, UPath[i].P.X, f), Lerp(UPath[i - 1].P.Y, UPath[i].P.Y, f)));
            break;
        }
        if (line.Count < 2) return null;
        const double half = 15;
        List<Point> left = [], right = [];
        for (int i = 0; i < line.Count; i++)
        {
            Point a = line[Math.Max(0, i - 1)], b = line[Math.Min(line.Count - 1, i + 1)];
            double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-9) continue;
            double nx = -dy / l * half, ny = dx / l * half;
            left.Add(new Point(line[i].X + nx, line[i].Y + ny));
            right.Add(new Point(line[i].X - nx, line[i].Y - ny));
        }
        if (left.Count < 2) return null;
        right.Reverse();
        return Polygon([.. left, .. right]);
    }

    /// <summary>从正上方起顺时针扫过 <paramref name="p"/> 圈的扇形，用作圆环的“描绘进度”遮罩。</summary>
    internal static Geometry? RingSweepClip(double p)
    {
        if (p <= 0.004) return null;
        const double cx = 82, cy = 158, radius = 80;
        int steps = Math.Max(2, (int)(p * 96));
        List<Point> pts = [new(cx, cy)];
        for (int i = 0; i <= steps; i++)
        {
            double a = -Math.PI / 2 + 2 * Math.PI * Math.Min(p, 1) * i / steps;
            pts.Add(new Point(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a)));
        }
        return Polygon(pts);
    }

    internal static StreamGeometry Polygon(IReadOnlyList<Point> pts)
    {
        StreamGeometry g = new();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(pts[0], true);
            for (int i = 1; i < pts.Count; i++) c.LineTo(pts[i]);
            c.EndFigure(true);
        }
        return g;
    }

    // ---- 绘制 ----

    public override void Render(DrawingContext ctx)
    {
        if (!_active) return;
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        double t = _t;

        // 遮住启动页文字并保持同一底色；最后一帧由粉色接管
        Color bg = Color.Parse("#212121");
        if (this.TryFindResource("Sem.Color.SurfaceContainer", ActualThemeVariant, out object? res))
        {
            if (res is ISolidColorBrush sb) bg = sb.Color;
            else if (res is Color c) bg = c;
        }
        double bgOpacity = t >= CoverAt ? 0 : Seg(t, HoldAt, 2.9);
        if (bgOpacity > 0) ctx.DrawRectangle(new SolidColorBrush(bg, bgOpacity), null, new Rect(0, 0, w, h));

        // 相机：Logo 起初停在上方，退出时移向屏幕中心并放大到铺满
        double size = Math.Min(w * 0.36, h * 0.2);
        double baseScale = size / 240;
        double cy = Lerp(h * 0.30, h * 0.5, InOutCubic(Seg(t, 3.2, 4.2)));
        double endScale = Math.Sqrt(w * w + h * h) * 1.6 / size;
        double zoom = Math.Exp(Math.Log(endScale) * InOutCubic(Seg(t, 3.55, 4.95)));
        double intro = 1.18 - 0.18 * OutCubic(Seg(t, 0, 1.1));
        double s = baseScale * zoom * intro;
        Matrix cam = Matrix.CreateTranslation(-120, -120) * Matrix.CreateScale(s, s) * Matrix.CreateTranslation(w / 2, cy);

        if (t < 4.95) DrawLogo(ctx, cam, t);

        double wash = t < 4.6 ? 0 : t < 5.0 ? Seg(t, 4.6, 4.9) : 1 - OutCubic(Seg(t, 5.0, EndAt));
        if (wash > 0.001) ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#ff71a3"), wash), null, new Rect(0, 0, w, h));
    }

    private static void DrawLogo(DrawingContext ctx, Matrix cam, double t)
    {
        double bands = t < 2.9 ? OutCubic(Seg(t, 0, 1.0)) : 1 - InOutCubic(Seg(t, 2.9, 3.65));
        double ring = t < 2.7 ? InOutSine(Seg(t, 0.6, 1.35)) : 1 - InOutSine(Seg(t, 2.7, 3.35));
        double stemWipe = OutCubic(Seg(t, 1.25, 1.8));
        double u = t < 2.5 ? InOutSine(Seg(t, 1.7, 2.35)) : 1 - InOutSine(Seg(t, 2.5, 3.1));
        double fill = InOutCubic(Seg(t, 3.2, 3.95));

        using (ctx.PushTransform(cam))
        using (ctx.PushClip(new RoundedRect(new Rect(0, 0, 240, 240), 52)))
        {
            ctx.DrawRectangle(Plate, null, new Rect(0, 0, 240, 240));
            ctx.DrawGeometry(Plate, null, DarkBand);
            using (ctx.PushTransform(Matrix.CreateTranslation(0, (1 - bands) * 150)))
                ctx.DrawGeometry(Pink, null, PinkBase);
            using (ctx.PushTransform(Matrix.CreateTranslation(0, -(1 - bands) * 150)))
                ctx.DrawGeometry(Blue, null, BlueTop);

            // 粉色条纹：自下而上长出，最后四角外扩铺满整个图标
            Point[] a = [new(100.81, 168), new(122.81, 168), new(154.15, 40), new(132, 40)];
            Point[] b = [new(-30, 270), new(270, 270), new(270, -30), new(-30, -30)];
            Point[] pts = new Point[4];
            for (int i = 0; i < 4; i++) pts[i] = new Point(Lerp(a[i].X, b[i].X, fill), Lerp(a[i].Y, b[i].Y, fill));
            if (t < 2.5)
            {
                double hh = 128 * stemWipe;
                if (hh > 0.05)
                    using (ctx.PushClip(new Rect(90, 168 - hh, 80, hh)))
                        ctx.DrawGeometry(Pink, null, Polygon(pts));
            }
            else
            {
                ctx.DrawGeometry(Pink, null, Polygon(pts));
            }

            if (u > 0.03 && UStrokeClip(u) is { } uClip)
                using (ctx.PushGeometryClip(uClip))
                    ctx.DrawGeometry(White, null, WhiteU);

            if (ring > 0.03)
            {
                if (ring >= 0.999) ctx.DrawGeometry(White, null, WhiteRing);
                else if (RingSweepClip(ring) is { } rClip)
                    using (ctx.PushGeometryClip(rClip))
                        ctx.DrawGeometry(White, null, WhiteRing);
            }
        }
    }
}
