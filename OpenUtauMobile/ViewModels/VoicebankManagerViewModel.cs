using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using DynamicData.Binding;
using OpenUtau.Core;
using OpenUtau.Core.Ustx;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services;
using OpenUtauMobile.Services.Dialogs;
using OpenUtauMobile.Services.SingerPlugins;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Serilog;

namespace OpenUtauMobile.ViewModels;

/// <summary>声库管理页的一行：声库、磁盘占用、最近使用时间和选择状态。</summary>
public sealed class VoicebankItemViewModel : ViewModelBase
{
    /// <summary>对应的歌手实例；刷新后实例可能被替换，卸载由后端按位置重新匹配。</summary>
    public USinger Singer { get; }

    /// <summary>声库在磁盘上的位置。</summary>
    public string Location { get; }

    /// <summary>显示名称。</summary>
    public string Name => Singer.LocalizedName;

    /// <summary>此声库能否在这里卸载；由插件维护的声库不允许。</summary>
    public bool CanDelete { get; }

    /// <summary>当前打开的工程中是否有轨道在使用它。</summary>
    public bool InOpenProject { get; }

    /// <summary>最近一次使用的本地时间；没有记录时为 null。</summary>
    public DateTime? LastUsed { get; }

    [Reactive] public bool IsSelected { get; set; }

    /// <summary>占用字节数；统计完成前为 null。</summary>
    [Reactive] public long? SizeBytes { get; private set; }

    /// <summary>列表中的第二行文字。</summary>
    [Reactive] public string Details { get; private set; } = string.Empty;

    /// <summary>选择状态变化时触发，用于刷新汇总。</summary>
    public event Action? SelectionChanged;

    public VoicebankItemViewModel(USinger singer, bool canDelete, bool inOpenProject, DateTime? lastUsed, long? size)
    {
        Singer = singer;
        Location = singer.Location;
        CanDelete = canDelete;
        InOpenProject = inOpenProject;
        LastUsed = lastUsed;
        SizeBytes = size;
        RefreshDetails();
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(IsSelected)) SelectionChanged?.Invoke();
        };
    }

    /// <summary>磁盘统计完成后写入大小并刷新文字。</summary>
    public void SetSize(long bytes)
    {
        SizeBytes = bytes;
        RefreshDetails();
    }

    private void RefreshDetails()
    {
        List<string> parts =
        [
            SingerTypePresentation.Name(Singer.SingerType),
            SizeBytes is { } size
                ? VoicebankSizeService.FormatSize(size)
                : LocalizedText.S("VoicebankManager.Calculating", "Calculating…"),
            LastUsed is { } used
                ? string.Format(LocalizedText.S("VoicebankManager.LastUsed", "Last used {0}"),
                    used.ToString("d", CultureInfo.CurrentCulture))
                : LocalizedText.S("VoicebankManager.NoRecord", "No recorded use"),
        ];
        if (InOpenProject) parts.Add(LocalizedText.S("VoicebankManager.InOpenProject", "In open project"));
        if (!CanDelete) parts.Add(LocalizedText.S("VoicebankManager.NotRemovable", "Can't be uninstalled here"));
        Details = string.Join(" · ", parts);
    }
}

/// <summary>
/// 声库管理页：列出已安装的声库及其磁盘占用和最近使用时间，支持多选后批量卸载。
/// 卸载沿用单个声库的卸载后端，只在批量确认时统一显示将释放的空间。
/// </summary>
public sealed class VoicebankManagerViewModel : NavigateViewModelBase, IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? measuring;
    private bool updatingSelection;
    private string sortMode = "size";
    private bool disposed;

    public ObservableCollectionExtended<VoicebankItemViewModel> Items { get; } = [];
    [Reactive] public bool IsBusy { get; private set; }
    [Reactive] public bool IsMeasuring { get; private set; }
    [Reactive] public bool HasSelection { get; private set; }
    [Reactive] public bool IsEmpty { get; private set; }
    [Reactive] public string Summary { get; private set; } = string.Empty;

    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectAllCommand { get; }
    public ReactiveCommand<Unit, Unit> InvertSelectionCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearSelectionCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteSelectedCommand { get; }
    public ReactiveCommand<VoicebankItemViewModel, Unit> ToggleCommand { get; }
    public ReactiveCommand<string, Unit> SortCommand { get; }

    public string Title => LocalizedText.S("VoicebankManager.Title", "Voicebank manager");
    public string EmptyText => LocalizedText.S("VoicebankManager.Empty", "No voicebanks are installed.");
    public string HintText => LocalizedText.S("VoicebankManager.Hint",
        "Last-used dates only count from when this manager was added; older use isn't known.");
    public string SortTooltip => LocalizedText.S("VoicebankManager.Sort", "Sort");
    public string SortBySizeText => LocalizedText.S("VoicebankManager.SortSize", "Largest first");
    public string SortByLastUsedText => LocalizedText.S("VoicebankManager.SortLastUsed", "Least recently used first");
    public string SortByNameText => LocalizedText.S("VoicebankManager.SortName", "Name");
    public string SelectionActionsTooltip => LocalizedText.S("VoicebankManager.SelectionActions", "Selection");

    public VoicebankManagerViewModel(MainViewModel navigator) : base(navigator)
    {
        IObservable<bool> idle = this.WhenAnyValue(model => model.IsBusy, busy => !busy);
        BackCommand = ReactiveCommand.Create(OnBackRequested);
        RefreshCommand = ReactiveCommand.CreateFromTask(() => LoadAsync(true), idle);
        SelectAllCommand = ReactiveCommand.Create(() => UpdateSelection(item => item.CanDelete), idle);
        InvertSelectionCommand = ReactiveCommand.Create(() => UpdateSelection(item => item.CanDelete && !item.IsSelected), idle);
        ClearSelectionCommand = ReactiveCommand.Create(() => UpdateSelection(_ => false), idle);
        DeleteSelectedCommand = ReactiveCommand.CreateFromTask(DeleteSelectedAsync,
            this.WhenAnyValue(model => model.IsBusy, model => model.HasSelection, (busy, selected) => !busy && selected));
        ToggleCommand = ReactiveCommand.Create<VoicebankItemViewModel>(item =>
        {
            if (item.CanDelete) item.IsSelected = !item.IsSelected;
        }, idle);
        SortCommand = ReactiveCommand.Create<string>(mode =>
        {
            sortMode = mode;
            ApplySort();
        });
    }

    /// <summary>每次进入页面都重新读取列表；已统计过的大小直接使用缓存。</summary>
    public override void OnNavigatedTo() => _ = LoadAsync(false);

    /// <summary>读取当前歌手列表，随后在后台逐个统计占用空间。</summary>
    private async Task LoadAsync(bool forceMeasure)
    {
        if (disposed) return;
        measuring?.Cancel();
        CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        measuring = source;
        if (forceMeasure) VoicebankSizeService.Clear();

        HashSet<string> selected = [.. Items.Where(item => item.IsSelected).Select(item => VoicebankUsageService.Key(item.Location))];
        HashSet<string> inProject = ProjectSingerKeys();
        List<VoicebankItemViewModel> items = [.. SingerManager.Inst.SingerGroups.Values
            .Where(group => group != null)
            .SelectMany(group => group)
            .Where(singer => singer != null && !string.IsNullOrEmpty(singer.Location))
            .DistinctBy(singer => VoicebankUsageService.Key(singer.Location), VoicebankUsageService.KeyComparer)
            .Select(singer =>
            {
                string key = VoicebankUsageService.Key(singer.Location);
                long? size = VoicebankSizeService.TryGetCached(singer.Location, out long cached) ? cached : null;
                VoicebankItemViewModel item = new(singer, CanDelete(singer), inProject.Contains(key),
                    VoicebankUsageService.Instance.GetLastUsed(singer.Location), size);
                item.IsSelected = item.CanDelete && selected.Contains(key);
                item.SelectionChanged += OnItemSelectionChanged;
                return item;
            })];

        Items.Load(items);
        IsEmpty = items.Count == 0;
        ApplySort();
        RefreshSummary();

        IsMeasuring = true;
        try
        {
            foreach (VoicebankItemViewModel item in items.Where(item => item.SizeBytes == null))
            {
                item.SetSize(await VoicebankSizeService.MeasureAsync(item.Location, source.Token));
                RefreshSummary();
            }
            ApplySort();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            Log.Warning(exception, "Failed to measure voicebank sizes.");
        }
        finally
        {
            if (ReferenceEquals(measuring, source))
            {
                IsMeasuring = false;
                RefreshSummary();
            }
        }
    }

    /// <summary>与歌手详情页相同的可卸载判断：内置类型，或提供方声明允许删除。</summary>
    private static bool CanDelete(USinger singer) => BuiltinSingerMaintenance.CanUninstall(singer)
        || (SingerDeletionService.Find(singer) is { } candidate && SingerDeletionService.CanDelete(candidate));

    /// <summary>当前打开的工程里所有轨道所用声库的位置。</summary>
    private static HashSet<string> ProjectSingerKeys() => new(
        (DocManager.Inst.Project?.tracks ?? [])
            .Where(track => track.Singer != null && !string.IsNullOrEmpty(track.Singer.Location))
            .Select(track => VoicebankUsageService.Key(track.Singer.Location)),
        VoicebankUsageService.KeyComparer);

    private void OnItemSelectionChanged()
    {
        if (!updatingSelection) RefreshSummary();
    }

    private void UpdateSelection(Func<VoicebankItemViewModel, bool> select)
    {
        updatingSelection = true;
        try
        {
            foreach (VoicebankItemViewModel item in Items) item.IsSelected = select(item);
        }
        finally
        {
            updatingSelection = false;
            RefreshSummary();
        }
    }

    /// <summary>按当前排序方式重排列表；选择状态保存在条目上，不受影响。</summary>
    private void ApplySort()
    {
        IEnumerable<VoicebankItemViewModel> sorted = sortMode switch
        {
            "lastUsed" => Items.OrderBy(item => item.LastUsed ?? DateTime.MinValue).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase),
            "name" => Items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => Items.OrderByDescending(item => item.SizeBytes ?? -1).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        Items.Load([.. sorted]);
    }

    private void RefreshSummary()
    {
        List<VoicebankItemViewModel> selected = [.. Items.Where(item => item.IsSelected)];
        HasSelection = selected.Count > 0;
        string measuringMark = IsMeasuring ? "…" : string.Empty;
        Summary = HasSelection
            ? string.Format(LocalizedText.S("VoicebankManager.SelectedSummary", "{0} of {1} selected · frees {2}"),
                selected.Count, Items.Count, VoicebankSizeService.FormatSize(selected.Sum(item => item.SizeBytes ?? 0))) + measuringMark
            : string.Format(LocalizedText.S("VoicebankManager.TotalSummary", "{0} voicebanks · {1} on disk"),
                Items.Count, VoicebankSizeService.FormatSize(Items.Sum(item => item.SizeBytes ?? 0))) + measuringMark;
    }

    /// <summary>确认后逐个卸载所选声库，一个失败不会中断其余的。</summary>
    private async Task DeleteSelectedAsync()
    {
        List<VoicebankItemViewModel> targets = [.. Items.Where(item => item.IsSelected && item.CanDelete)];
        if (targets.Count == 0) return;

        HashSet<string> inProject = ProjectSingerKeys();
        string[] usedNames = [.. targets.Where(item => inProject.Contains(VoicebankUsageService.Key(item.Location)))
            .Select(item => item.Name)];
        long freeing = targets.Sum(item => item.SizeBytes ?? 0);
        string message = string.Format(LocalizedText.S("VoicebankManager.ConfirmMessage",
            "This permanently removes their files and frees about {0}. This cannot be undone."),
            VoicebankSizeService.FormatSize(freeing));
        if (IsMeasuring)
            message += " " + LocalizedText.S("VoicebankManager.SizeStillCounting", "Some sizes are still being calculated, so the real amount may be higher.");
        if (usedNames.Length > 0)
            message += "\n\n" + string.Format(LocalizedText.S("VoicebankManager.ConfirmInUse",
                "The open project uses: {0}. Those tracks will lose their singer."), string.Join(", ", usedNames));

        string? choice = await OptionConfirmPopupService.ShowAsync(
            string.Format(LocalizedText.S("VoicebankManager.ConfirmTitle", "Uninstall {0} voicebank(s)?"), targets.Count),
            message,
            [new OptionConfirmOption(L.S("Common.Cancel"), "cancel", isDefault: true),
             new OptionConfirmOption(L.S("Common.Uninstall"), "uninstall", isDestructive: true)]);
        if (choice != "uninstall") return;

        IsBusy = true;
        List<string> failed = [];
        long freed = 0;
        int removed = 0;
        try
        {
            await LoadingPopupService.RunAsync(L.S("SingerDetail.Uninstalling"), async _ =>
            {
                foreach (VoicebankItemViewModel item in targets)
                {
                    try
                    {
                        await SingerDeletePopupService.UninstallAsync(item.Singer);
                        freed += item.SizeBytes ?? 0;
                        removed++;
                        VoicebankUsageService.Instance.Forget(item.Location);
                        VoicebankSizeService.Invalidate(item.Location);
                    }
                    catch (Exception exception)
                    {
                        Log.Error(exception, "Failed to uninstall voicebank {Singer}", item.Name);
                        failed.Add(item.Name);
                    }
                }
            });
        }
        finally
        {
            IsBusy = false;
        }

        if (removed > 0)
            ToastService.Enqueue(string.Format(LocalizedText.S("VoicebankManager.Done", "Uninstalled {0} voicebank(s), freed {1}"),
                removed, VoicebankSizeService.FormatSize(freed)));
        if (failed.Count > 0)
            ErrorDialogService.Show(new ErrorDialogViewModel(new ErrorMessageNotification(string.Format(
                LocalizedText.S("VoicebankManager.Failed", "Could not uninstall: {0}"), string.Join(", ", failed)))));
        await LoadAsync(false);
    }

    public override void OnBackRequested()
    {
        if (!IsBusy) base.OnBackRequested();
    }

    public void Dispose()
    {
        disposed = true;
        lifetime.Cancel();
        measuring?.Cancel();
        foreach (VoicebankItemViewModel item in Items) item.SelectionChanged -= OnItemSelectionChanged;
        BackCommand.Dispose(); RefreshCommand.Dispose(); SelectAllCommand.Dispose(); InvertSelectionCommand.Dispose();
        ClearSelectionCommand.Dispose(); DeleteSelectedCommand.Dispose(); ToggleCommand.Dispose(); SortCommand.Dispose();
    }
}
