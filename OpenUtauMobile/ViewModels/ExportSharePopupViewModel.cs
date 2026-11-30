using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services.Dialogs;
using OpenUtauMobile.Services.Platform;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace OpenUtauMobile.ViewModels;

/// <summary>
/// 导出完成后的分享窗口：显示预览，并提供 YouTube、TikTok、Discord 与系统分享面板入口。
/// 目标应用图标仅在已安装时显示，未安装时只剩“更多”。
/// </summary>
public class ExportSharePopupViewModel : PopupViewModelBase
{
    private readonly IPlatformShareService _shareService;
    private readonly string _mimeType;

    /// <summary>导出文件的完整路径。</summary>
    public string FilePath { get; }

    /// <summary>用于显示的文件名。</summary>
    public string FileName { get; }

    /// <summary>导出的是视频；为 false 时是音频。</summary>
    public bool IsVideo { get; }

    public bool IsYouTubeAvailable { get; }
    public bool IsTikTokAvailable { get; }
    public bool IsDiscordAvailable { get; }

    /// <summary>视频预览帧；音频或截取失败时为 null，界面改用图标占位。</summary>
    [Reactive] public Bitmap? Thumbnail { get; private set; }

    /// <summary>视频预览帧尚未就绪或截取失败时，显示视频图标占位。</summary>
    [Reactive] public bool ShowVideoPlaceholder { get; private set; }

    public ReactiveCommand<Unit, Unit> ShareYouTubeCommand { get; }
    public ReactiveCommand<Unit, Unit> ShareTikTokCommand { get; }
    public ReactiveCommand<Unit, Unit> ShareDiscordCommand { get; }
    public ReactiveCommand<Unit, Unit> ShareMoreCommand { get; }
    public ReactiveCommand<Unit, Unit> PlayCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    public ExportSharePopupViewModel(string filePath, bool isVideo, IPlatformShareService shareService)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        IsVideo = isVideo;
        _shareService = shareService;
        _mimeType = GetMimeType(filePath, isVideo);

        IReadOnlyList<ShareTarget> installed = shareService.GetInstalledTargets();
        IsYouTubeAvailable = installed.Contains(ShareTarget.YouTube);
        IsTikTokAvailable = installed.Contains(ShareTarget.TikTok);
        IsDiscordAvailable = installed.Contains(ShareTarget.Discord);

        ShareYouTubeCommand = ReactiveCommand.Create(() => ShareTo(ShareTarget.YouTube));
        ShareTikTokCommand = ReactiveCommand.Create(() => ShareTo(ShareTarget.TikTok));
        ShareDiscordCommand = ReactiveCommand.Create(() => ShareTo(ShareTarget.Discord));
        ShareMoreCommand = ReactiveCommand.Create(() => ShareTo(null));
        PlayCommand = ReactiveCommand.Create(Play);
        CloseCommand = ReactiveCommand.Create(() => RaiseClose(null));

        if (isVideo)
        {
            ShowVideoPlaceholder = true;
            _ = LoadThumbnailAsync();
        }
    }

    /// <summary>按扩展名推断 MIME 类型，未知时按音频或视频给出通配类型。</summary>
    private static string GetMimeType(string filePath, bool isVideo)
    {
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".wav" => "audio/wav",
            ".mp4" => "video/mp4",
            _ => isVideo ? "video/*" : "audio/*",
        };
    }

    /// <summary>在后台线程截取预览帧，避免卡住弹窗的出现。</summary>
    private async Task LoadThumbnailAsync()
    {
        try
        {
            byte[]? png = await Task.Run(() => _shareService.CreateVideoThumbnail(FilePath));
            if (png is { Length: > 0 })
            {
                using MemoryStream stream = new(png);
                Thumbnail = new Bitmap(stream);
                ShowVideoPlaceholder = false;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "生成导出预览失败. path={Path}", FilePath);
        }
    }

    /// <summary>分享到指定应用；target 为 null 时打开系统分享面板。</summary>
    private void ShareTo(ShareTarget? target)
    {
        if (!_shareService.Share(FilePath, _mimeType, target))
        {
            ToastService.Enqueue(L.S("ExportShare.Toast.ShareFailed"));
        }
    }

    private void Play()
    {
        if (!_shareService.OpenInExternalPlayer(FilePath, _mimeType))
        {
            ToastService.Enqueue(L.S("ExportShare.Toast.PlayFailed"));
        }
    }

    public override void RequestBack() => RaiseClose(null);
}
