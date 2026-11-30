using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace OpenUtauMobile.Services;

/// <summary>
/// 在后台线程统计声库占用的磁盘空间，并在本次运行内缓存结果；
/// 手动刷新或卸载后会清除对应缓存。
/// </summary>
public static class VoicebankSizeService
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, long> Cache = new(VoicebankUsageService.KeyComparer);

    /// <summary>读取已缓存的大小；尚未统计时返回 false。</summary>
    public static bool TryGetCached(string location, out long bytes)
    {
        lock (Gate) return Cache.TryGetValue(VoicebankUsageService.Key(location), out bytes);
    }

    /// <summary>清除全部缓存，下一次统计会重新扫描磁盘。</summary>
    public static void Clear()
    {
        lock (Gate) Cache.Clear();
    }

    /// <summary>清除单个声库的缓存。</summary>
    public static void Invalidate(string location)
    {
        lock (Gate) Cache.Remove(VoicebankUsageService.Key(location));
    }

    /// <summary>统计声库大小（文件或文件夹，不跟随符号链接）；命中缓存时直接返回。</summary>
    public static Task<long> MeasureAsync(string location, CancellationToken token) => Task.Run(() =>
    {
        if (TryGetCached(location, out long cached)) return cached;
        long total = 0;
        if (File.Exists(location))
        {
            total = new FileInfo(location).Length;
        }
        else if (Directory.Exists(location))
        {
            EnumerationOptions options = new()
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            foreach (FileInfo file in new DirectoryInfo(location).EnumerateFiles("*", options))
            {
                token.ThrowIfCancellationRequested();
                total += file.Length;
            }
        }
        lock (Gate) Cache[VoicebankUsageService.Key(location)] = total;
        return total;
    }, token);

    /// <summary>把字节数格式化为 B、KB、MB 或 GB。</summary>
    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }
}
