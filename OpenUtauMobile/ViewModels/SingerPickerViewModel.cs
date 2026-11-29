using System;
using System.Linq;
using System.Reactive;
using DynamicData.Binding;
using OpenUtau.Core;
using OpenUtau.Core.Ustx;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace OpenUtauMobile.ViewModels;

/// <summary>
/// 歌手选择弹窗 ViewModel。
/// 实现 <see cref="IDialogContext"/>，选中歌手后通过 <see cref="RequestClose"/> 返回选中的 <see cref="USinger"/>；
/// 点取消时返回 <c>null</c>。
/// 可被 <see cref="SingerManagementViewModel"/> 或任意需要选歌手的场景复用。
/// </summary>
public class SingerPickerViewModel : PopupViewModelBase, IDisposable
{
    [Reactive] public ObservableCollectionExtended<USinger> Singers { get; set; } = [];
    [Reactive] public bool IsLoading { get; set; } = true;

    /// <summary>选中歌手命令：触发关闭并返回该歌手。</summary>
    public ReactiveCommand<USinger, Unit> SelectSingerCommand { get; }

    /// <summary>随机命令：从已安装歌手中随机选一个并返回。</summary>
    public ReactiveCommand<Unit, Unit> RandomSingerCommand { get; }

    public bool HasSingers => Singers.Count > 0;
    public string RandomLabel => Helpers.LocalizedText.S("Picker.Singer.Random", "Random singer");

    /// <summary>取消命令：返回 null。</summary>
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    public SingerPickerViewModel()
    {
        SelectSingerCommand = ReactiveCommand.Create<USinger>(singer =>
        {
            if (SingerManager.Inst.Singers.TryGetValue(singer.Id, out USinger? current)) RaiseClose(current);
        });

        CancelCommand = ReactiveCommand.Create(() => { RaiseClose(null); });
        RandomSingerCommand = ReactiveCommand.Create(() =>
        {
            if (Singers.Count == 0) return;
            USinger pick = Singers[Random.Shared.Next(Singers.Count)];
            if (SingerManager.Inst.Singers.TryGetValue(pick.Id, out USinger? current)) RaiseClose(current);
        });

        Services.SingerPlugins.SingerDiscoveryService.Instance.Changed += LoadSingers;
        LoadSingers();
    }

    /// <summary>在 UI 线程读取已完成的目录，避免后台枚举可变字典。</summary>
    private void LoadSingers()
    {
        Singers.Load(SingerManager.Inst.SingerGroups.Values.SelectMany(group => group));
        IsLoading = false;
        this.RaisePropertyChanged(nameof(HasSingers));
    }

    public void Dispose()
    {
        Services.SingerPlugins.SingerDiscoveryService.Instance.Changed -= LoadSingers;
        SelectSingerCommand.Dispose(); CancelCommand.Dispose(); RandomSingerCommand.Dispose();
    }

    public override void RequestBack()
    {
        RaiseClose(null);
    }
}