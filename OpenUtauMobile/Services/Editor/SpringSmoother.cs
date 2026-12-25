using System;

namespace OpenUtauMobile.Services.Editor;

/// <summary>
/// 欠阻尼弹簧平滑：位置与速度都是连续的，目标突然改变时速度不会瞬间跳变，
/// 镜头先加速、再减速，到位时有极轻微的回弹，比指数趋近（一换目标速度就突变）更柔和。
/// </summary>
public static class SpringSmoother
{
    /// <summary>阻尼比。0.8 时回弹约 1.5%，肉眼只觉得“稳稳停住”。</summary>
    public const double DefaultDamping = 0.8;

    /// <summary>内部积分步长（秒），保证帧间隔较大时数值仍然稳定。</summary>
    private const double SubStep = 1.0 / 240.0;

    /// <summary>把位置向目标推进一步。</summary>
    /// <param name="position">当前位置，会被更新。</param>
    /// <param name="velocity">当前速度（单位/秒），会被更新。</param>
    /// <param name="target">目标位置。</param>
    /// <param name="dtSeconds">时间步长，负数按零处理。</param>
    /// <param name="frequencyHz">弹簧固有频率，越大越快；约 1.5 Hz 时一次大跨度移动用时半秒左右。</param>
    /// <param name="damping">阻尼比。</param>
    public static void Step(ref double position, ref double velocity, double target, double dtSeconds,
        double frequencyHz, double damping = DefaultDamping)
    {
        double remaining = Math.Max(0, dtSeconds);
        double omega = 2 * Math.PI * Math.Max(0.01, frequencyHz);
        while (remaining > 0)
        {
            double h = Math.Min(SubStep, remaining);
            // 半隐式欧拉：先更新速度再更新位置，弹簧系统下比显式欧拉稳定。
            double acceleration = omega * omega * (target - position) - 2 * damping * omega * velocity;
            velocity += acceleration * h;
            position += velocity * h;
            remaining -= h;
        }
    }
}
