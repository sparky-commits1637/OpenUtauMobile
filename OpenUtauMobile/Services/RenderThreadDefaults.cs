using System;
using OpenUtau.Core.Util;

namespace OpenUtauMobile.Services;

/// <summary>
/// 渲染线程数的一次性默认值：上游默认只用一个线程，手机上经典渲染会逐个音符串行重采样。
/// </summary>
public static class RenderThreadDefaults
{
    /// <summary>只在首次运行时调整一次；之后用户在设置里改成什么都保持不变。</summary>
    public static void ApplyOnce()
    {
        Preferences.SerializablePreferences data = Preferences.Default;
        if (data.RenderThreadsDefaultApplied)
        {
            return;
        }

        data.RenderThreadsDefaultApplied = true;
        // 已经手动调高过的不改动，只提升仍停在上游默认值的设置。
        if (data.NumRenderThreads <= 1)
        {
            data.NumRenderThreads = Recommended(Environment.ProcessorCount);
        }

        Preferences.Save();
    }

    /// <summary>取核心数的一半并限制在 2 到 4 之间，避免手机因发热降频反而变慢。</summary>
    internal static int Recommended(int cores) => Math.Clamp(cores / 2, 2, 4);
}
