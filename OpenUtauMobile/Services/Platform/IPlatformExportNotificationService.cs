using System;

namespace OpenUtauMobile.Services.Platform;

/// <summary>
/// 平台导出通知：让长时间渲染在应用退到后台或锁屏后继续运行，并显示进度通知。由平台宿主负责实现。
/// </summary>
public interface IPlatformExportNotificationService
{
    /// <summary>
    /// 开始一次后台导出会话并显示进度通知。
    /// </summary>
    /// <param name="title">通知标题。</param>
    /// <param name="text">通知正文，通常是导出文件名。</param>
    /// <param name="onCancel">用户点击通知上的取消按钮时调用；传 null 表示该导出不可取消，不显示取消按钮。</param>
    IExportNotificationSession Begin(string title, string text, Action? onCancel);
}

/// <summary>一次后台导出会话，结束时必须调用 <see cref="Complete"/> 或 <see cref="IDisposable.Dispose"/>。</summary>
public interface IExportNotificationSession : IDisposable
{
    /// <summary>更新进度，取值 0 到 1。未调用时通知显示为不确定进度。</summary>
    void Report(double progress);

    /// <summary>结束会话，移除进度通知并显示结果通知。</summary>
    void Complete(string title, string text);
}
