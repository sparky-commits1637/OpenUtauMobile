using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenUtau.Core;
using OpenUtau.Core.Ustx;
using OpenUtauMobile.Controls;
using OpenUtauMobile.Services.Dialogs;
using OpenUtauMobile.ViewModels;
using Serilog;

namespace OpenUtauMobile.Services;

/// <summary>用户在条款弹窗中的选择；Keep 为默认值，弹窗被意外关闭时视为“暂不使用”。</summary>
public enum TermsDecision { Keep, Agreed, Delete }

/// <summary>
/// 歌手首次使用时展示其 readme 文本并要求同意；同意记录保存在数据目录，文本改变后会重新询问。
/// 只读取歌手目录顶层名为 readme 的 .txt 文件（不区分大小写，如 readme / Readme / README / readME）。
/// </summary>
public static partial class VoicebankTermsService
{
    [GeneratedRegex(@"^readme.*\.txt$", RegexOptions.IgnoreCase)]
    private static partial Regex ReadmeName();

    private static readonly object StoreLock = new();
    private static string StorePath => Path.Combine(PathManager.Inst.DataPath, "accepted-terms.json");

    /// <summary>找到歌手目录顶层的 readme 文本文件；没有则返回 null。</summary>
    public static string? FindReadme(string directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;
        string[] files = [.. Directory.EnumerateFiles(directory).Where(f => ReadmeName().IsMatch(Path.GetFileName(f)))];
        return files.OrderBy(f => !string.Equals(Path.GetFileName(f), "readme.txt", StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    /// <summary>UTF-8（含 BOM）优先，否则按歌手声明的编码，再回退到 Shift-JIS。</summary>
    public static string ReadText(string path, Encoding? preferred)
    {
        byte[] data = File.ReadAllBytes(path);
        try { return new UTF8Encoding(false, true).GetString(data).TrimStart('﻿'); }
        catch (DecoderFallbackException) { }
        if (preferred != null && preferred.CodePage != Encoding.UTF8.CodePage)
        {
            try { return preferred.GetString(data); } catch (Exception) { }
        }
        try { return Encoding.GetEncoding("shift_jis").GetString(data); }
        catch (Exception) { return Encoding.UTF8.GetString(data); }
    }

    /// <summary>
    /// 返回 true 表示可以使用该歌手（没有 readme、或已同意）；否则已处理完拒绝/删除的后续并返回 false。
    /// </summary>
    public static async Task<bool> EnsureAcceptedAsync(USinger singer)
    {
        try
        {
            string? file = FindReadme(singer.Location);
            if (file == null) return true;
            string text = ReadText(file, singer.TextFileEncoding);
            if (string.IsNullOrWhiteSpace(text)) return true;
            string key = Path.GetFullPath(singer.Location);
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            if (IsAccepted(key, hash)) return true;

            TermsViewModel vm = new(singer.LocalizedName, Path.GetFileName(file), text);
            TermsDecision decision = await Dispatcher.UIThread.InvokeAsync(() =>
                PopupService.Show<TermsDecision>(new TermsPopup(), vm));
            switch (decision)
            {
                case TermsDecision.Agreed:
                    Save(key, hash);
                    return true;
                case TermsDecision.Delete:
                    await SingerDeletePopupService.ShowAsync(singer);
                    return false;
                default:
                    return false;
            }
        }
        catch (Exception e)
        {
            // 读取条款失败不应阻止使用歌手。
            Log.Warning(e, "读取歌手条款失败: {Singer}", singer.Name);
            return true;
        }
    }

    private static Dictionary<string, string> Load()
    {
        try
        {
            return File.Exists(StorePath)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StorePath)) ?? []
                : [];
        }
        catch (Exception) { return []; }
    }

    private static bool IsAccepted(string key, string hash)
    {
        lock (StoreLock) return Load().TryGetValue(key, out string? saved) && saved == hash;
    }

    private static void Save(string key, string hash)
    {
        lock (StoreLock)
        {
            Dictionary<string, string> store = Load();
            store[key] = hash;
            File.WriteAllText(StorePath, JsonSerializer.Serialize(store));
        }
    }
}
