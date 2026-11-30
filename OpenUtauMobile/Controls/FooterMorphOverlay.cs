using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace OpenUtauMobile.Controls;

/// <summary>
/// 主页页脚品牌标识的彩蛋动画（连点三次触发）：
/// 字母像黏土一样被卷入一圈旋转，再捏合成启动图标；随后图标的音符被擦除，各部分又散开还原为字母。
/// 字母轮廓取自 logotype.svg，在与页脚品牌标识完全相同的位置与大小上绘制。
/// </summary>
public sealed class FooterMorphOverlay : Control
{
    // ---- 设计稿坐标：单位为设计稿像素（字母宽约 244），原点在 logotype 的 viewBox 中心 ----
    private const double K = 0.24989;                 // logotype 单位 → 设计稿像素
    private const double IconSize = 96, U = IconSize / 240;
    private const double Radius = 33, Duration = 2.6;
    private const double SwapAt = 4.0, OutAt = 7.35, EndAt = 10.5, StartAt = 0.95;
    private const double NoteOffset = SwapAt - 2.95;
    private const int M = 192;
    private static readonly Point IconCenter = new(0.28, -2.24);

    private sealed class Piece
    {
        public required Point[] Outline;
        public required Point[] Target;
        public required Point[][] Holes;
        public required Point TargetCenter;
        public required Point Start;
        public required Color BandColor;
        public double Phase, DelayIn, DelayOut, Angle0, Spin;
    }

    private static List<Piece>? _pieces;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private double _t;
    private bool _active;
    private Point _center;
    private double _factor = 1;
    private Color _textColor = Color.Parse("#E6E1E5");

    /// <summary>动画结束（或被中止）时触发。</summary>
    public event Action? Finished;

    public bool IsPlaying => _active;

    public FooterMorphOverlay()
    {
        IsHitTestVisible = false;
        IsVisible = false;
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>开始播放。<paramref name="center"/> 为页脚品牌标识 viewBox 中心，<paramref name="scale"/> 为每个 logotype 单位对应的屏幕像素。</summary>
    public void Play(Point center, double scale)
    {
        if (_active || scale <= 0) return;
        _pieces ??= BuildPieces();
        _center = center;
        _factor = scale / K;
        _textColor = ResolveTextColor();
        _t = StartAt;
        _active = true;
        IsVisible = true;
        _clock.Restart();
        _timer.Start();
        InvalidateVisual();
    }

    public void Stop()
    {
        if (!_active) return;
        _timer.Stop();
        _active = false;
        IsVisible = false;
        Finished?.Invoke();
    }

    private void Tick()
    {
        double dt = Math.Min(_clock.Elapsed.TotalSeconds, 0.05);
        _clock.Restart();
        _t += dt;
        if (_t >= EndAt) { Stop(); return; }
        InvalidateVisual();
    }

    private Color ResolveTextColor()
    {
        try
        {
            if (this.TryFindResource("SvgCss", ActualThemeVariant, out object? res) && res is string css)
            {
                var m = System.Text.RegularExpressions.Regex.Match(css, @"fill:\s*(#[0-9A-Fa-f]{6})");
                if (m.Success) return Color.Parse(m.Groups[1].Value);
            }
        }
        catch { /* 使用默认颜色 */ }
        return Color.Parse("#E6E1E5");
    }

    // ---- 缓动 ----
    private static double Clamp(double x) => Math.Min(1, Math.Max(0, x));
    private static double Seg(double t, double a, double b) => Clamp((t - a) / (b - a));
    private static double Lerp(double a, double b, double p) => a + (b - a) * p;
    private static double OutCubic(double p) => 1 - Math.Pow(1 - p, 3);
    private static double InOutCubic(double p) => p < .5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2;
    private static double InOutSine(double p) => -(Math.Cos(Math.PI * p) - 1) / 2;
    private static Color Mix(Color a, Color b, double p) => Color.FromRgb(
        (byte)Math.Round(Lerp(a.R, b.R, p)), (byte)Math.Round(Lerp(a.G, b.G, p)), (byte)Math.Round(Lerp(a.B, b.B, p)));

    // ---- 预处理：每个字母对应图标中的一个切片 ----
    private static readonly char[] Bands = "pbdpbdbpdbpdbp".ToCharArray();

    private static List<Piece> BuildPieces()
    {
        var count = new Dictionary<char, int> { ['p'] = 0, ['b'] = 0, ['d'] = 0 };
        foreach (char b in Bands) count[b]++;
        var index = new Dictionary<char, int> { ['p'] = 0, ['b'] = 0, ['d'] = 0 };
        var color = new Dictionary<char, Color>
        {
            ['b'] = Color.Parse("#4ea6ea"), ['d'] = Color.Parse("#333333"), ['p'] = Color.Parse("#ff71a3"),
        };
        long seed = 5;
        double Rnd() { seed = seed * 16807 % 2147483647; return seed / 2147483647.0; }

        var list = new List<Piece>();
        for (int i = 0; i < 14; i++)
        {
            Point[] outline = ToPoints(LogotypeOutlines.Outer[i]);
            Point[][] holes = Array.ConvertAll(LogotypeOutlines.Holes[i], ToPoints);
            char band = Bands[i];
            int j = index[band]++;
            Point[] target = Resample(Quad(band, j, count[band]), M);
            if (Math.Sign(Area(outline)) != Math.Sign(Area(target))) Array.Reverse(target);
            int best = 0; double bestD = double.MaxValue;
            for (int s = 0; s < M; s++)
            {
                double d = 0;
                for (int q = 0; q < M; q += 2)
                {
                    Point a = outline[q], c = target[(q + s) % M];
                    d += (a.X - c.X) * (a.X - c.X) + (a.Y - c.Y) * (a.Y - c.Y);
                }
                if (d < bestD) { bestD = d; best = s; }
            }
            Point[] shifted = new Point[M];
            for (int q = 0; q < M; q++) shifted[q] = target[(q + best) % M];

            double phase = Rnd() * 6.28;
            double din = Math.Abs(i - 6.5) * 0.02 + Rnd() * 0.1;
            double dout = (6.5 - Math.Abs(i - 6.5)) * 0.02 + Rnd() * 0.1;
            double spin = Rnd() < .5 ? -1 : 1;
            list.Add(new Piece
            {
                Outline = outline, Target = shifted, Holes = holes,
                TargetCenter = Centroid(shifted), Start = Centroid(outline), BandColor = color[band],
                Phase = phase, DelayIn = din, DelayOut = dout, Spin = spin,
                // 左半边字母占据圆环左侧，右半边占据右侧，自上而下，保证两侧同时、对称地卷入
                Angle0 = i < 7 ? 1.5 * Math.PI - (i + 0.5) / 7 * Math.PI : -0.5 * Math.PI + (i - 7 + 0.5) / 7 * Math.PI,
            });
        }
        return list;
    }

    private static Point[] ToPoints(double[] xy)
    {
        var pts = new Point[xy.Length / 2];
        for (int i = 0; i < pts.Length; i++) pts[i] = new Point(xy[2 * i] * K, xy[2 * i + 1] * K);
        return pts;
    }

    private static double Area(Point[] p)
    {
        double a = 0;
        for (int i = 0; i < p.Length; i++) { Point u = p[i], v = p[(i + 1) % p.Length]; a += u.X * v.Y - v.X * u.Y; }
        return a / 2;
    }

    private static Point Centroid(Point[] p)
    {
        double x = 0, y = 0;
        foreach (Point q in p) { x += q.X; y += q.Y; }
        return new Point(x / p.Length, y / p.Length);
    }

    /// <summary>图标中某条色带的第 j/n 个竖向切片（略微重叠，避免接缝）。</summary>
    private static Point[] Quad(char band, int j, int n)
    {
        static double Top(char b, double x) => b switch { 'b' => 0, 'd' => 95.74 - x / 240 * 51.01, _ => 196.51 - x / 240 * 51.02 };
        static double Bottom(char b, double x) => b switch { 'b' => 95.74 - x / 240 * 51.01, 'd' => 196.51 - x / 240 * 51.02, _ => 240 };
        double ex = band == 'p' ? 0 : 1.2;
        double a = 240.0 * j / n - 1.2, c = 240.0 * (j + 1) / n + 1.2;
        double ox = IconCenter.X - IconSize / 2, oy = IconCenter.Y - IconSize / 2;
        Point P(double x, double y) => new(ox + x * U, oy + y * U);
        return [P(a, Top(band, a)), P(c, Top(band, c)), P(c, Bottom(band, c) + ex), P(a, Bottom(band, a) + ex)];
    }

    private static Point[] Resample(Point[] poly, int n)
    {
        var lens = new double[poly.Length];
        double total = 0;
        for (int i = 0; i < poly.Length; i++)
        {
            Point a = poly[i], b = poly[(i + 1) % poly.Length];
            lens[i] = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            total += lens[i];
        }
        var res = new Point[n];
        for (int k = 0; k < n; k++)
        {
            double d = total * k / n;
            for (int i = 0; i < poly.Length; i++)
            {
                if (d <= lens[i])
                {
                    Point a = poly[i], b = poly[(i + 1) % poly.Length];
                    double f = lens[i] > 0 ? d / lens[i] : 0;
                    res[k] = new Point(Lerp(a.X, b.X, f), Lerp(a.Y, b.Y, f));
                    break;
                }
                d -= lens[i];
            }
        }
        return res;
    }

    // ---- 每个字母在某一时刻的位置 / 形变进度 / 自旋 ----
    private readonly record struct Pose(Point Center, double E, double Phi);

    private static Pose PoseAt(Piece l, double tau)
    {
        tau = Math.Clamp(tau, 0, Duration);
        double u = tau / Duration;
        // 圆环作为整体旋转，其角速度始终不为零，字母直线飞向各自的槽位，因此是“边被卷入边旋转”
        double th = l.Angle0 + 2 * Math.PI * 1.25 * InOutSine(Seg(u, 0.06, 1));
        double sx = Radius * Math.Cos(th), sy = Radius * Math.Sin(th);
        double s = InOutCubic(Seg(u, 0, 0.4));
        double x = Lerp(l.Start.X, sx, s), y = Lerp(l.Start.Y, sy, s);
        double g = InOutCubic(Seg(u, 0.62, 1));
        x = Lerp(x, l.TargetCenter.X, g); y = Lerp(y, l.TargetCenter.Y, g);
        double e = u < 0.5 ? 0.5 * InOutSine(u / 0.5)
            : u < 0.62 ? 0.5 + 0.05 * Seg(u, 0.5, 0.62)
            : 0.55 + 0.45 * InOutCubic(Seg(u, 0.62, 1));
        return new Pose(new Point(x, y), e, Math.PI * l.Spin * Math.Sin(Math.PI * u) * (1 - Seg(u, 0.8, 1)));
    }

    private static StreamGeometry BuildShape(Piece l, Pose pc)
    {
        double e = pc.E, w = Math.Sin(Math.PI * e);
        var raw = new Point[M];
        for (int q = 0; q < M; q++)
        {
            double f = 0.5 - 0.5 * Math.Cos(2 * Math.PI * q / M);   // 轮廓各部分此起彼落，像黏土被拖拽
            double ev = InOutSine(Clamp((e - 0.35 * f) / 0.65));
            raw[q] = new Point(Lerp(l.Outline[q].X, l.Target[q].X, ev), Lerp(l.Outline[q].Y, l.Target[q].Y, ev));
        }
        Point ce = Centroid(raw);
        double cs = Math.Cos(pc.Phi), sn = Math.Sin(pc.Phi);
        double sc = 1 - 0.4 * Math.Min(1, e / 0.45) * (1 - Seg(e, 0.55, 1));   // 绕圈时缩小
        Point Place(double dx, double dy) => new(pc.Center.X + dx * cs - dy * sn, pc.Center.Y + dx * sn + dy * cs);

        var geo = new StreamGeometry();
        using (StreamGeometryContext ctx = geo.Open())
        {
            ctx.SetFillRule(FillRule.EvenOdd);
            for (int q = 0; q < M; q++)
            {
                double dx = raw[q].X - ce.X, dy = raw[q].Y - ce.Y;
                double wob = 2.6 * w * Math.Sin(2 * Math.PI * q * 3 / M + l.Phase);
                double dl = Math.Sqrt(dx * dx + dy * dy); if (dl < 1e-9) dl = 1;
                dx += dx / dl * wob; dy += dy / dl * wob;
                Point p = Place(dx * sc, dy * sc);
                if (q == 0) ctx.BeginFigure(p, true); else ctx.LineTo(p);
            }
            ctx.EndFigure(true);

            double he = Math.Min(1, e * 1.6);
            Point oc = l.Start;
            foreach (Point[] h in l.Holes)
            {
                Point hc = Centroid(h);
                double rx = hc.X - oc.X, ry = hc.Y - oc.Y;
                for (int q = 0; q < h.Length; q++)
                {
                    double dx = ((h[q].X - hc.X) * (1 - he) + rx * (1 - e)) * sc;
                    double dy = ((h[q].Y - hc.Y) * (1 - he) + ry * (1 - e)) * sc;
                    Point p = Place(dx, dy);
                    if (q == 0) ctx.BeginFigure(p, true); else ctx.LineTo(p);
                }
                ctx.EndFigure(true);
            }
        }
        return geo;
    }

    // ---- 绘制 ----
    public override void Render(DrawingContext ctx)
    {
        if (!_active) return;
        double t = _t;
        bool letters = t < SwapAt || t >= OutAt;
        bool icon = t >= SwapAt && t < OutAt;

        using (ctx.PushTransform(Matrix.CreateScale(_factor, _factor) * Matrix.CreateTranslation(_center.X, _center.Y)))
        {
            if (letters && _pieces is not null)
            {
                double clip;
                bool outro = t >= OutAt;
                clip = outro ? 1 - InOutCubic(Seg(t, OutAt + 0.1, OutAt + 1.1)) : InOutCubic(Seg(t, 2.9, 3.95));
                double cx = IconCenter.X, cy = IconCenter.Y;
                Rect rect = new(
                    Lerp(cx - 260, cx - IconSize / 2, clip), Lerp(cy - 90, cy - IconSize / 2, clip),
                    Lerp(520, IconSize, clip), Lerp(180, IconSize, clip));
                using (ctx.PushClip(new RoundedRect(rect, Lerp(0, 52 * U, clip))))
                {
                    foreach (Piece l in _pieces)
                    {
                        Pose pc = outro ? PoseAt(l, Duration - (t - (OutAt + 0.1 + l.DelayOut))) : PoseAt(l, t - (1.0 + l.DelayIn));
                        Color col = Mix(_textColor, l.BandColor, Seg(pc.E, 0.1, 0.55));
                        ctx.DrawGeometry(new SolidColorBrush(col), null, BuildShape(l, pc));
                    }
                }
            }
            if (icon) DrawIcon(ctx, t - NoteOffset);
        }
    }

    private static void DrawIcon(DrawingContext ctx, double tt)
    {
        double ring = tt < 5.3 ? InOutSine(Seg(tt, 3.1, 3.85)) : 1 - InOutSine(Seg(tt, 5.5, 6.1));
        double stem = tt < 5.3 ? OutCubic(Seg(tt, 3.75, 4.3)) : 1 - InOutCubic(Seg(tt, 5.4, 5.9));
        double u = tt < 5.3 ? InOutSine(Seg(tt, 4.2, 4.85)) : 1 - InOutSine(Seg(tt, 5.3, 5.9));

        Matrix m = Matrix.CreateTranslation(-120, -120) * Matrix.CreateScale(U, U) * Matrix.CreateTranslation(IconCenter.X, IconCenter.Y);
        using (ctx.PushTransform(m))
        using (ctx.PushClip(new RoundedRect(new Rect(0, 0, 240, 240), 52)))
        {
            ctx.DrawRectangle(IntroOverlay.Plate, null, new Rect(0, 0, 240, 240));
            ctx.DrawGeometry(IntroOverlay.Plate, null, IntroOverlay.DarkBand);
            ctx.DrawGeometry(IntroOverlay.Pink, null, IntroOverlay.PinkBase);
            ctx.DrawGeometry(IntroOverlay.Blue, null, IntroOverlay.BlueTop);

            double hh = 128 * stem;
            if (hh > 0.05)
            {
                Point[] stemPts = [new(100.81, 168), new(122.81, 168), new(154.15, 40), new(132, 40)];
                using (ctx.PushClip(new Rect(90, 168 - hh, 80, hh)))
                    ctx.DrawGeometry(IntroOverlay.Pink, null, IntroOverlay.Polygon(stemPts));
            }
            if (u > 0.03 && IntroOverlay.UStrokeClip(u) is { } uClip)
                using (ctx.PushGeometryClip(uClip))
                    ctx.DrawGeometry(IntroOverlay.White, null, IntroOverlay.WhiteU);
            if (ring > 0.03)
            {
                if (ring >= 0.999) ctx.DrawGeometry(IntroOverlay.White, null, IntroOverlay.WhiteRing);
                else if (IntroOverlay.RingSweepClip(ring) is { } rClip)
                    using (ctx.PushGeometryClip(rClip))
                        ctx.DrawGeometry(IntroOverlay.White, null, IntroOverlay.WhiteRing);
            }
        }
    }
}
