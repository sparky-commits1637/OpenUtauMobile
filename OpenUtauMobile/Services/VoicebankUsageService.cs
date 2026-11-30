using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using OpenUtau.Core;
using OpenUtau.Core.Ustx;
using Serilog;

namespace OpenUtauMobile.Services;

/// <summary>
/// 记录每个声库最近一次被使用的时间：分配给轨道、打开含该声库的工程、或参与渲染时都会更新。
/// 数据以“时间戳 + 声库位置”的文本行保存在数据目录，只在本机使用。
/// 只记录从本功能启用之后的使用，更早的使用无法得知。
/// </summary>
public sealed class VoicebankUsageService : ICmdSubscriber
{
    private const string FileName = "voicebank-usage.txt";
    private static readonly TimeSpan Throttle = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(5);

    /// <summary>声库位置的比较规则：Windows 不区分大小写，其他平台区分。</summary>
    public static StringComparer KeyComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // 比较器必须先于实例初始化，实例的字典在构造时读取它。
    /// <summary>全局唯一实例。</summary>
    public static VoicebankUsageService Instance { get; } = new();

    private readonly object gate = new();
    private readonly Dictionary<string, DateTime> lastUsed = new(KeyComparer);
    private Timer? saveTimer;
    private bool started;

    private VoicebankUsageService() { }

    /// <summary>把声库位置规范成字典键。</summary>
    public static string Key(string location)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(location)); }
        catch (Exception) { return location; }
    }

    /// <summary>读取已保存的记录并开始监听工程命令；重复调用无效。需在 DocManager 初始化之后调用。</summary>
    public void Start()
    {
        lock (gate)
        {
            if (started) return;
            started = true;
            Load();
        }
        DocManager.Inst.AddSubscriber(this);
    }

    /// <summary>返回最近一次使用的本地时间；没有记录时返回 null。</summary>
    public DateTime? GetLastUsed(string location)
    {
        lock (gate)
            return lastUsed.TryGetValue(Key(location), out DateTime utc) ? utc.ToLocalTime() : null;
    }

    /// <summary>声库被卸载后删除它的记录。</summary>
    public void Forget(string location)
    {
        bool removed;
        lock (gate) removed = lastUsed.Remove(Key(location));
        if (removed) ScheduleSave();
    }

    /// <inheritdoc />
    public void OnNext(UCommand cmd, bool isUndo)
    {
        switch (cmd)
        {
            case TrackChangeSingerCommand change:
                Touch(change.track?.Singer);
                break;
            case LoadProjectNotification:
                TouchProject(DocManager.Inst.Project, null);
                break;
            case PreRenderNotification pre:
                TouchProject(DocManager.Inst.Project, pre.part);
                break;
            case PartRenderedNotification rendered:
                TouchProject(DocManager.Inst.Project, rendered.part);
                break;
        }
    }

    /// <summary>更新指定分片所在轨道的声库；分片为空时更新全部轨道。</summary>
    private void TouchProject(UProject? project, UPart? part)
    {
        if (project?.tracks == null) return;
        if (part == null)
        {
            foreach (UTrack track in project.tracks) Touch(track.Singer);
        }
        else if (part.trackNo >= 0 && part.trackNo < project.tracks.Count)
        {
            Touch(project.tracks[part.trackNo].Singer);
        }
    }

    /// <summary>记录一次使用；一分钟内重复使用同一个声库不会再写入。</summary>
    private void Touch(USinger? singer)
    {
        if (singer == null || string.IsNullOrEmpty(singer.Location)) return;
        string key = Key(singer.Location);
        DateTime now = DateTime.UtcNow;
        lock (gate)
        {
            if (lastUsed.TryGetValue(key, out DateTime previous) && now - previous < Throttle) return;
            lastUsed[key] = now;
        }
        ScheduleSave();
    }

    private string FilePath => Path.Combine(PathManager.Inst.DataPath, FileName);

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (string line in File.ReadLines(FilePath))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0 || tab == line.Length - 1) continue;
                if (long.TryParse(line.AsSpan(0, tab), NumberStyles.None, CultureInfo.InvariantCulture, out long seconds))
                    lastUsed[line[(tab + 1)..]] = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            }
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Failed to read voicebank usage records.");
        }
    }

    /// <summary>合并短时间内的多次写入。</summary>
    private void ScheduleSave()
    {
        lock (gate)
        {
            if (saveTimer == null) saveTimer = new Timer(_ => Save(), null, SaveDelay, Timeout.InfiniteTimeSpan);
            else saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void Save()
    {
        try
        {
            string[] lines;
            lock (gate)
                lines = [.. lastUsed.Select(pair =>
                    new DateTimeOffset(pair.Value, TimeSpan.Zero).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
                    + "\t" + pair.Key)];
            File.WriteAllLines(FilePath, lines);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Failed to save voicebank usage records.");
        }
    }
}
