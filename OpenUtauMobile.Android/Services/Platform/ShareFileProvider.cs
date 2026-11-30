using Android.App;
using Android.Content;
using AndroidX.Core.Content;

namespace OpenUtauMobile.Android.Services.Platform;

/// <summary>
/// 分享导出文件用的 FileProvider：把文件路径转换成其他应用可读取的 content:// 地址，无需任何账号或密钥。
/// </summary>
[ContentProvider(["${applicationId}.fileprovider"], Exported = false, GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/file_paths")]
public class ShareFileProvider : FileProvider
{
}
