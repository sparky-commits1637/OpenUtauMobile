using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenUtau.Core.Format;
using OpenUtau.Core.Ustx;
using Serilog;

namespace OpenUtauMobile.Services.Tracks;

/// <summary>读取来源工程供导入确认界面展示；导入行为直接复用 Core。</summary>
public static class TrackImportService
{
    public static readonly string[] FilePatterns =
        ["*.ustx", "*.ust", "*.vsqx", "*.mid", "*.midi", "*.ufdata", "*.xml", "*.musicxml", "*.svp"];

    /// <summary>单个来源文件的读取上限；超过后按失败处理，避免确认页永远等不到来源。</summary>
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(45);

    // 逐个读取保留失败文件，避免静默导入批次中的一部分。
    public static async Task<IReadOnlyList<TrackImportSource>> ReadFilesAsync(IEnumerable<string> paths)
    {
        List<TrackImportSource> sources = [];
        StringComparer comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        foreach (string path in paths.Distinct(comparer))
        {
            Log.Information("导入轨道：开始读取 {Path}", path);
            Task<TrackImportSource> read = Task.Run(() => ReadFile(path));
            Task finished = await Task.WhenAny(read, Task.Delay(ReadTimeout));
            if (finished == read)
            {
                sources.Add(await read);
                Log.Information("导入轨道：读取完成 {Path}", path);
            }
            else
            {
                // 解析线程无法强制终止；先让界面继续，让用户看到该文件读取失败，并在日志中留下线索。
                Log.Error("导入轨道：读取超时 {Path}", path);
                sources.Add(new TrackImportSource(path, null, new TimeoutException("Reading the file took too long.")));
                _ = read.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        return sources;
    }

    private static TrackImportSource ReadFile(string path)
    {
        try
        {
            UProject project = Formats.ReadProject([path]) ?? throw new InvalidDataException("Empty project.");
            NotePhonemizerResolver.Normalize(project);
            ExternalSingerPluginService.NormalizeProject(project);
            if (project.parts.Any(part => part.trackNo < 0 || part.trackNo >= project.tracks.Count))
            {
                throw new InvalidDataException("Invalid source track index.");
            }
            // 来源读取在后台执行，等音频加载终止后再展示确认页，避免遗漏晚到的解码失败。
            List<UWavePart> missingAudio = [];
            foreach (UWavePart part in project.parts.OfType<UWavePart>())
            {
                try { part.Peaks?.GetAwaiter().GetResult(); }
                catch (Exception) { /* 片段保留；确认页根据 Peaks 终态显示不可读提示。 */ }
                if (!File.Exists(part.FilePath)) missingAudio.Add(part);
            }
            return new TrackImportSource(path, project, missingAudio: missingAudio);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "导入轨道：读取失败 {Path}", path);
            return new TrackImportSource(path, null, exception);
        }
    }
}
