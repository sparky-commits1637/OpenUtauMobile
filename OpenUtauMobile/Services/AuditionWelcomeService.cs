using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenUtau.Core.Util;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services.Dialogs;
using Serilog;

namespace OpenUtauMobile.Services;

/// <summary>更新后第一次启动时，在更新说明之前询问是否提前为所有声库配置歌手试听。</summary>
public static class AuditionWelcomeService
{
    /// <summary>只展示一次；选择“现在设置”会渲染全部声库并开启之后新声库的自动配置。</summary>
    public static async Task ShowIfNeededAsync()
    {
        try
        {
            if (Preferences.Default.AuditionWelcomeShown) return;

            string setUp = LocalizedText.S("Audition.Welcome.Yes", "Set up now");
            string skip = LocalizedText.S("Audition.Welcome.Skip", "Skip for now");
            string? answer = await Dispatcher.UIThread.InvokeAsync(() => OptionConfirmPopupService.ShowAsync(
                LocalizedText.S("Audition.Welcome.Title", "Welcome to singer audition"),
                LocalizedText.S("Audition.Welcome.Body",
                    "Every voicebank can now sing a short demo song for you. Do you want to pre-configure your voicebanks for it now? "
                    + "Each one is rendered once and saved, so it plays instantly afterwards, and new voicebanks are prepared as they are added. "
                    + "If you skip, a voicebank is rendered the first time you tap Audition and you wait for it to finish. "
                    + "You can change this any time in Options."),
                new List<string> { setUp, skip }));

            // 关掉弹窗（没有选择）时不记录，下次启动再问。
            if (answer == null) return;
            Preferences.Default.AuditionWelcomeShown = true;
            Preferences.Default.AuditionPrepareEnabled = answer == setUp;
            Preferences.Save();
            if (answer == setUp) await Dispatcher.UIThread.InvokeAsync(SingerAuditionPrepareService.PrepareAllAsync);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Showing the audition welcome failed.");
        }
    }
}
