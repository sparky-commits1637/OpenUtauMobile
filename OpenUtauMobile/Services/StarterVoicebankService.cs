using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform;
using OpenUtau.Core;
using OpenUtauMobile.Services.SingerPlugins;
using Serilog;

namespace OpenUtauMobile.Services;

/// <summary>
/// 随应用附带的入门歌手（Kirameku Hikaru，作者 sparky_rulezzz）：一键解压到歌手目录，免去自行寻找音源。
/// </summary>
public static class StarterVoicebankService
{
    public const string ActionId = "starter-voicebank";
    public const string DisplayName = "Kirameku Hikaru";
    private const string FolderName = "Kirameku Hikaru";
    private static readonly Uri BundledUri = new("avares://OpenUtauMobile/Assets/Voicebanks/KiramekuHikaru.zip");

    private static string TargetDir => Path.Combine(PathManager.Inst.SingersPath, FolderName);

    /// <summary>歌手目录里已有该音源时返回 true。</summary>
    public static bool IsInstalled() => File.Exists(Path.Combine(TargetDir, "character.txt"));

    /// <summary>解压内置音源并刷新歌手列表；先解压到临时目录，成功后再移入。</summary>
    public static async Task InstallAsync(CancellationToken ct = default)
    {
        string target = TargetDir;
        string staging = target + ".tmp";
        await Task.Run(() =>
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            try
            {
                using Stream stream = AssetLoader.Open(BundledUri);
                using ZipArchive zip = new(stream, ZipArchiveMode.Read);
                string root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string dest = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                    if (!dest.StartsWith(root, StringComparison.Ordinal)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                }
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(staging, target);
            }
            catch
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                throw;
            }
        }, ct);
        Log.Information("已安装入门歌手：{Path}", target);
        await SingerDiscoveryService.Instance.RefreshAsync(ct);
    }
}
