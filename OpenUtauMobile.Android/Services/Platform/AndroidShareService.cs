using System;
using System.Collections.Generic;
using System.IO;
using Android.Content;
using Android.Graphics;
using Android.Media;
using AndroidX.Core.Content;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services.Platform;
using Serilog;
using Uri = Android.Net.Uri;

namespace OpenUtauMobile.Android.Services.Platform;

/// <summary>
/// Android 分享：通过 ACTION_SEND 与 FileProvider 把导出文件交给其他应用。
/// 已安装的目标应用按包名直接打开，其余走系统分享面板。
/// </summary>
internal sealed class AndroidShareService : IPlatformShareService
{
    /// <summary>各目标应用可能使用的包名，按顺序取第一个已安装的。</summary>
    private static readonly (ShareTarget Target, string[] Packages)[] s_targets =
    [
        (ShareTarget.YouTube, ["com.google.android.youtube"]),
        (ShareTarget.TikTok, ["com.zhiliaoapp.musically", "com.ss.android.ugc.trill"]),
        (ShareTarget.Discord, ["com.discord"]),
    ];

    private const int ThumbnailMaxWidth = 640;

    private readonly Func<MainActivity?> _getActivity;

    public AndroidShareService(Func<MainActivity?> getActivity)
    {
        _getActivity = getActivity;
    }

    public IReadOnlyList<ShareTarget> GetInstalledTargets()
    {
        List<ShareTarget> installed = [];
        foreach ((ShareTarget target, string[] packages) in s_targets)
        {
            if (FindInstalledPackage(packages) != null)
            {
                installed.Add(target);
            }
        }

        return installed;
    }

    public bool Share(string filePath, string mimeType, ShareTarget? target)
    {
        try
        {
            Context context = GetContext();
            Uri uri = CreateShareUri(context, filePath);

            Intent send = new(Intent.ActionSend);
            send.SetType(mimeType);
            send.PutExtra(Intent.ExtraStream, uri);
            // ClipData 让接收方（包括系统分享面板里的应用）获得读取授权。
            send.ClipData = ClipData.NewRawUri(string.Empty, uri);
            send.AddFlags(ActivityFlags.GrantReadUriPermission);

            if (target is { } shareTarget)
            {
                string? package = FindInstalledPackage(GetPackages(shareTarget));
                if (package == null)
                {
                    return false;
                }

                send.SetPackage(package);
                StartActivity(context, send);
                return true;
            }

            Intent chooser = Intent.CreateChooser(send, L.S("ExportShare.Title"))!;
            chooser.AddFlags(ActivityFlags.GrantReadUriPermission);
            StartActivity(context, chooser);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "分享导出文件失败. path={Path}, target={Target}", filePath, target);
            return false;
        }
    }

    public bool OpenInExternalPlayer(string filePath, string mimeType)
    {
        try
        {
            Context context = GetContext();
            Intent view = new(Intent.ActionView);
            view.SetDataAndType(CreateShareUri(context, filePath), mimeType);
            view.AddFlags(ActivityFlags.GrantReadUriPermission);
            StartActivity(context, view);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "用外部播放器打开导出文件失败. path={Path}", filePath);
            return false;
        }
    }

    public byte[]? CreateVideoThumbnail(string filePath)
    {
        MediaMetadataRetriever? retriever = null;
        Bitmap? frame = null;
        Bitmap? scaled = null;
        try
        {
            retriever = new MediaMetadataRetriever();
            retriever.SetDataSource(filePath);
            frame = retriever.GetFrameAtTime(0, Option.ClosestSync);
            if (frame == null)
            {
                return null;
            }

            // 缩小到预览所需尺寸，避免把整帧高清图塞进内存。
            int width = Math.Min(frame.Width, ThumbnailMaxWidth);
            int height = Math.Max(1, (int)((long)frame.Height * width / frame.Width));
            scaled = Bitmap.CreateScaledBitmap(frame, width, height, true);
            using MemoryStream stream = new();
            scaled?.Compress(Bitmap.CompressFormat.Png!, 100, stream);
            return stream.ToArray();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "截取视频预览帧失败. path={Path}", filePath);
            return null;
        }
        finally
        {
            retriever?.Release();
            retriever?.Dispose();
            if (scaled != null && !ReferenceEquals(scaled, frame))
            {
                scaled.Dispose();
            }

            frame?.Dispose();
        }
    }

    /// <summary>优先使用当前 Activity，不在 Activity 中时回退到应用上下文并新开任务栈。</summary>
    private Context GetContext() => (Context?)_getActivity() ?? global::Android.App.Application.Context;

    private static void StartActivity(Context context, Intent intent)
    {
        if (context is not global::Android.App.Activity)
        {
            intent.AddFlags(ActivityFlags.NewTask);
        }

        context.StartActivity(intent);
    }

    private static Uri CreateShareUri(Context context, string filePath)
    {
        string authority = $"{context.PackageName}.fileprovider";
        return FileProvider.GetUriForFile(context, authority, new Java.IO.File(filePath))!;
    }

    private static string[] GetPackages(ShareTarget target)
    {
        foreach ((ShareTarget candidate, string[] packages) in s_targets)
        {
            if (candidate == target)
            {
                return packages;
            }
        }

        return [];
    }

    /// <summary>用启动 Intent 判断应用是否已安装且可打开。</summary>
    private static string? FindInstalledPackage(string[] packages)
    {
        Context context = global::Android.App.Application.Context;
        foreach (string package in packages)
        {
            try
            {
                if (context.PackageManager?.GetLaunchIntentForPackage(package) != null)
                {
                    return package;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "查询应用安装状态失败. package={Package}", package);
            }
        }

        return null;
    }
}
