using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenUtau.Core;
using OpenUtau.Core.Ustx;
using OpenUtau.Core.Util;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services.Dialogs;
using OpenUtauMobile.Services.SingerPlugins;
using Serilog;

namespace OpenUtauMobile.Services;

/// <summary>
/// 提前渲染歌手试听。渲染结果按歌手缓存，所以每个声库只需渲染一次；
/// 开启后新装的声库会在歌手列表出现之前先渲染好。
/// </summary>
public static class SingerAuditionPrepareService
{
    /// <summary>本次运行中已经尝试过的歌手，渲染失败的声库不会反复弹出进度。</summary>
    private static readonly HashSet<string> Attempted = [];
    private static int _running;
    private static bool _started;

    /// <summary>启动后开始监听歌手变化；在主页出现之后调用一次。</summary>
    public static void Start()
    {
        if (_started) return;
        _started = true;
        // 启动时已有的声库不在这里补渲染，避免拖慢启动；只处理之后新增的。
        foreach (USinger singer in SingerManager.Inst.Singers.Values) Attempted.Add(KeyOf(singer));
        SingerDiscoveryService.Instance.Changed += () => Dispatcher.UIThread.Post(() => _ = PrepareNewAsync());
    }

    /// <summary>为目前还没有试听缓存、且本次运行未尝试过的歌手渲染试听。</summary>
    private static async Task PrepareNewAsync()
    {
        if (!Preferences.Default.AuditionPrepareEnabled) return;
        List<USinger> pending = [.. SingerManager.Inst.Singers.Values
            .Where(singer => singer.Found && !SingerAuditionService.IsPrepared(singer) && !Attempted.Contains(KeyOf(singer)))];
        if (pending.Count == 0) return;
        await PrepareAsync(pending);
    }

    /// <summary>为所有还没有缓存的歌手渲染试听，弹出可取消的进度窗口。</summary>
    public static Task PrepareAllAsync() => PrepareAsync(
        [.. SingerManager.Inst.Singers.Values.Where(singer => singer.Found && !SingerAuditionService.IsPrepared(singer))]);

    private static async Task PrepareAsync(List<USinger> singers)
    {
        if (singers.Count == 0 || Interlocked.Exchange(ref _running, 1) == 1) return;
        int failed = 0;
        try
        {
            await LoadingPopupService.RunAsync(
                LocalizedText.S("Audition.Preparing", "Preparing singer auditions…"), 0,
                async (loading, ct) =>
                {
                    for (int i = 0; i < singers.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        USinger singer = singers[i];
                        loading.UpdateProgress(i, singers.Count,
                            string.Format(LocalizedText.S("Audition.PreparingOne", "Preparing {0} ({1}/{2})"), singer.LocalizedName, i + 1, singers.Count));
                        Attempted.Add(KeyOf(singer));
                        try { await SingerAuditionService.RenderAsync(singer, ct); }
                        catch (OperationCanceledException) { throw; }
                        catch (AuditionLanguageNotSupportedException)
                        {
                            // 非日文声库暂时不支持试听，不算失败。
                        }
                        catch (Exception exception)
                        {
                            failed++;
                            Log.Warning(exception, "提前渲染试听失败：{Singer}", singer.Id);
                        }
                    }
                });
        }
        catch (OperationCanceledException)
        {
            // 用户取消：已渲染好的保留，其余等点击试听时再渲染。
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
        if (failed > 0)
            ToastService.Enqueue(string.Format(LocalizedText.S("Audition.PrepareFailed", "{0} voicebank(s) couldn't be prepared; they will render when you audition them."), failed));
    }

    private static string KeyOf(USinger singer) => singer.Id + "|" + singer.Location;
}
