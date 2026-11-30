using System;
using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services.Platform;
using Serilog;

namespace OpenUtauMobile.Android.Services.Platform;

/// <summary>
/// Android 导出通知：用前台服务和 WakeLock 保持后台渲染，并显示进度与结果通知。
/// </summary>
internal sealed class AndroidExportNotificationService : IPlatformExportNotificationService
{
    internal const int ProgressNotificationId = 4101;
    private const int ResultNotificationId = 4102;
    private const string ProgressChannelId = "export_progress";
    private const string ResultChannelId = "export_result";
    private const string NotificationPermission = "android.permission.POST_NOTIFICATIONS";
    /// <summary>WakeLock 的兜底超时，防止异常路径下一直持有。</summary>
    private const long WakeLockTimeoutMs = 6L * 60 * 60 * 1000;

    private static Session? s_active;

    private readonly Func<MainActivity?> _getActivity;

    public AndroidExportNotificationService(Func<MainActivity?> getActivity)
    {
        _getActivity = getActivity;
    }

    /// <summary>当前是否有进行中的导出会话。</summary>
    internal static bool HasActiveSession => s_active != null;

    /// <summary>响应通知上的取消按钮。</summary>
    internal static void RequestCancelActive() => s_active?.RaiseCancel();

    /// <summary>按当前会话状态构建进度通知；没有会话时返回占位通知。</summary>
    internal static Notification BuildActiveProgressNotification(Context context)
    {
        Session? session = s_active;
        return BuildProgressNotification(
            context,
            session?.Title ?? string.Empty,
            session?.Text ?? string.Empty,
            session?.Percent ?? -1,
            session?.CanCancel ?? false);
    }

    public IExportNotificationSession Begin(string title, string text, Action? onCancel)
    {
        Context context = global::Android.App.Application.Context;
        // 同一时间只允许一次导出；残留会话直接收尾。
        s_active?.Dispose();

        EnsureChannels(context);
        RequestNotificationPermission();

        Session session = new(context, title, text, onCancel);
        s_active = session;
        try
        {
            Intent intent = new(context, typeof(ExportForegroundService));
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }
        }
        catch (Exception ex)
        {
            // 服务启动失败时导出仍在前台正常进行，只是失去后台保活。
            Log.Error(ex, "无法启动导出前台服务");
        }

        return session;
    }

    /// <summary>Android 13 及以上需要运行时通知权限；被拒绝时导出仍会继续，只是看不到通知。</summary>
    private void RequestNotificationPermission()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return;
        }

        MainActivity? activity = _getActivity();
        if (activity == null)
        {
            return;
        }

        try
        {
            if (activity.CheckSelfPermission(NotificationPermission) != global::Android.Content.PM.Permission.Granted)
            {
                activity.RequestPermissions([NotificationPermission], 4101);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "请求通知权限失败");
        }
    }

    private static void EnsureChannels(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager)
        {
            return;
        }

        // 进度通知使用低重要度，避免持续发声或弹出。
        NotificationChannel progress = new(ProgressChannelId, L.S("ExportNotification.ChannelName"),
            NotificationImportance.Low);
        NotificationChannel result = new(ResultChannelId, L.S("ExportNotification.ResultChannelName"),
            NotificationImportance.Default);
        manager.CreateNotificationChannel(progress);
        manager.CreateNotificationChannel(result);
    }

    /// <summary>点击通知时回到应用。</summary>
    private static PendingIntent CreateOpenAppIntent(Context context)
    {
        Intent open = new(context, typeof(MainActivity));
        open.SetFlags(ActivityFlags.NewTask);
        return PendingIntent.GetActivity(context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    /// <param name="percent">0 到 100；负数表示不确定进度。</param>
    private static Notification BuildProgressNotification(
        Context context, string title, string text, int percent, bool canCancel)
    {
        NotificationCompat.Builder builder = new NotificationCompat.Builder(context, ProgressChannelId)
            .SetSmallIcon(context.ApplicationInfo!.Icon)
            .SetContentTitle(title)
            .SetContentText(percent >= 0 ? $"{text} · {percent}%" : text)
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .SetContentIntent(CreateOpenAppIntent(context))
            .SetProgress(100, Math.Max(percent, 0), percent < 0);

        if (canCancel)
        {
            Intent cancel = new(context, typeof(ExportForegroundService));
            cancel.SetAction(ExportForegroundService.ActionCancel);
            PendingIntent cancelIntent = PendingIntent.GetService(
                context, 1, cancel, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
            builder.AddAction(0, L.S("Common.Cancel"), cancelIntent);
        }

        return builder.Build()!;
    }

    private static void Notify(Context context, int id, Notification notification)
    {
        try
        {
            NotificationManagerCompat.From(context).Notify(id, notification);
        }
        catch (Exception ex)
        {
            // 没有通知权限时系统会拒绝发送，不影响导出。
            Log.Warning(ex, "发送导出通知失败");
        }
    }

    private sealed class Session : IExportNotificationSession
    {
        private readonly Context _context;
        private readonly Action? _onCancel;
        private PowerManager.WakeLock? _wakeLock;
        private int _percent = -1;
        private bool _finished;

        public Session(Context context, string title, string text, Action? onCancel)
        {
            _context = context;
            Title = title;
            Text = text;
            _onCancel = onCancel;
            AcquireWakeLock();
        }

        public string Title { get; }
        public string Text { get; }
        public int Percent => _percent;
        public bool CanCancel => _onCancel != null;

        public void RaiseCancel()
        {
            try
            {
                _onCancel?.Invoke();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "取消导出失败");
            }
        }

        public void Report(double progress)
        {
            if (_finished)
            {
                return;
            }

            int percent = (int)Math.Clamp(progress * 100, 0, 100);
            // 百分比未变化时不重复刷新通知。
            if (percent == _percent)
            {
                return;
            }

            _percent = percent;
            Notify(_context, ProgressNotificationId,
                BuildProgressNotification(_context, Title, Text, percent, CanCancel));
        }

        public void Complete(string title, string text)
        {
            if (!Finish())
            {
                return;
            }

            Notification result = new NotificationCompat.Builder(_context, ResultChannelId)
                .SetSmallIcon(_context.ApplicationInfo!.Icon)
                .SetContentTitle(title)
                .SetContentText(text)
                .SetAutoCancel(true)
                .SetContentIntent(CreateOpenAppIntent(_context))
                .Build()!;
            Notify(_context, ResultNotificationId, result);
        }

        public void Dispose() => Finish();

        /// <summary>释放资源并移除进度通知；重复调用返回 false。</summary>
        private bool Finish()
        {
            if (_finished)
            {
                return false;
            }

            _finished = true;
            if (ReferenceEquals(s_active, this))
            {
                s_active = null;
            }

            try
            {
                if (_wakeLock?.IsHeld == true)
                {
                    _wakeLock.Release();
                }

                _context.StopService(new Intent(_context, typeof(ExportForegroundService)));
                NotificationManagerCompat.From(_context).Cancel(ProgressNotificationId);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "结束导出会话时清理失败");
            }

            return true;
        }

        /// <summary>锁屏后保持 CPU 运行，否则渲染会被系统暂停。</summary>
        private void AcquireWakeLock()
        {
            try
            {
                if (_context.GetSystemService(Context.PowerService) is PowerManager power)
                {
                    _wakeLock = power.NewWakeLock(WakeLockFlags.Partial, "OpenUtauMobile:Export");
                    _wakeLock?.Acquire(WakeLockTimeoutMs);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "获取导出 WakeLock 失败");
            }
        }
    }
}
