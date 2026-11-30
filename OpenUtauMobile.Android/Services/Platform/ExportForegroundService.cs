using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Serilog;

namespace OpenUtauMobile.Android.Services.Platform;

/// <summary>
/// 导出前台服务。渲染本身仍在应用进程内运行，服务只负责提升进程优先级并承载进度通知，
/// 使应用退到后台或锁屏后系统不会轻易回收进程。
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class ExportForegroundService : Service
{
    /// <summary>通知上的取消按钮触发的动作。</summary>
    internal const string ActionCancel = "OpenUtauMobile.Android.EXPORT_CANCEL";

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == ActionCancel)
        {
            AndroidExportNotificationService.RequestCancelActive();
            return StartCommandResult.NotSticky;
        }

        // 通过 StartForegroundService 启动后必须尽快调用 StartForeground，即使导出已经结束。
        Notification notification = AndroidExportNotificationService.BuildActiveProgressNotification(this);
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                StartForeground(AndroidExportNotificationService.ProgressNotificationId, notification,
                    ForegroundService.TypeDataSync);
            }
            else
            {
                StartForeground(AndroidExportNotificationService.ProgressNotificationId, notification);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "启动导出前台服务失败");
        }

        if (!AndroidExportNotificationService.HasActiveSession)
        {
            StopSelf();
        }

        return StartCommandResult.NotSticky;
    }
}
