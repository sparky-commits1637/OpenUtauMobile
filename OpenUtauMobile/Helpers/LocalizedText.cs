using System;

namespace OpenUtauMobile.Helpers;

/// <summary>
/// 读取本地化文本；当前语言缺少该键时回退为调用处给出的英文原文，避免界面显示键名或抛出异常。
/// </summary>
public static class LocalizedText
{
    /// <summary>返回本地化文本，缺失时返回 <paramref name="english"/>。</summary>
    public static string S(string key, string english)
    {
        try
        {
            string value = L.S(key);
            return string.IsNullOrEmpty(value) || string.Equals(value, key, StringComparison.Ordinal) ? english : value;
        }
        catch (InvalidOperationException)
        {
            // ThemeResources 在找不到键时会抛出异常，这里按“缺失”处理。
            return english;
        }
    }
}
