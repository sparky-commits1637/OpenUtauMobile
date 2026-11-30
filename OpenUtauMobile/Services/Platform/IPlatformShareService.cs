using System.Collections.Generic;

namespace OpenUtauMobile.Services.Platform;

/// <summary>分享窗口支持直接指定的目标应用。</summary>
public enum ShareTarget
{
    YouTube,
    TikTok,
    Discord,
}

/// <summary>
/// 平台分享能力：把导出的文件交给其他应用，由平台宿主负责实现。
/// 分享只是移交文件，之后上传与否由目标应用决定。
/// </summary>
public interface IPlatformShareService
{
    /// <summary>返回已安装的指定目标应用；未安装的不会出现在结果中。</summary>
    IReadOnlyList<ShareTarget> GetInstalledTargets();

    /// <summary>
    /// 分享文件。<paramref name="target"/> 为 null 时打开系统分享面板。
    /// </summary>
    /// <returns>是否成功交给了系统或目标应用。</returns>
    bool Share(string filePath, string mimeType, ShareTarget? target);

    /// <summary>用外部播放器打开文件。</summary>
    bool OpenInExternalPlayer(string filePath, string mimeType);

    /// <summary>截取视频的预览帧并编码为 PNG；失败返回 null。可能较慢，应在后台线程调用。</summary>
    byte[]? CreateVideoThumbnail(string filePath);
}
