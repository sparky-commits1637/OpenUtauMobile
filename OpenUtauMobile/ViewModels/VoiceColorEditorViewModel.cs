using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using OpenUtau.Classic;
using OpenUtau.Core;
using OpenUtau.Core.Ustx;
using OpenUtau.Core.Util;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services.Dialogs;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Serilog;

namespace OpenUtauMobile.ViewModels;

/// <summary>音色编辑中的一行：一个音高对应的前缀与后缀。</summary>
public sealed class VoiceColorRowViewModel : ReactiveObject
{
    /// <summary>音高编号，0 对应 C-1。</summary>
    public int Index { get; }

    /// <summary>音高名称，例如 C4。</summary>
    public string Tone { get; }

    /// <summary>别名前缀。</summary>
    [Reactive] public string Prefix { get; set; }

    /// <summary>别名后缀。</summary>
    [Reactive] public string Suffix { get; set; }

    public VoiceColorRowViewModel(int index, string prefix, string suffix)
    {
        Index = index;
        Tone = MusicMath.GetToneName(index);
        Prefix = prefix;
        Suffix = suffix;
    }
}

/// <summary>一种音色及它在每个音高上使用的前缀、后缀。空名称表示声库的主音色。</summary>
public sealed class VoiceColorViewModel : ReactiveObject
{
    /// <summary>音色名称。</summary>
    [Reactive] public string Name { get; set; }

    /// <summary>从高音到低音排列的行，与桌面端一致。</summary>
    public ObservableCollection<VoiceColorRowViewModel> Rows { get; } = [];

    public VoiceColorViewModel(string name, IEnumerable<Subbank> subbanks)
    {
        Name = name;
        for (int tone = VoiceColorEditorViewModel.ToneCount - 1; tone >= 0; tone--)
        {
            Rows.Add(new VoiceColorRowViewModel(tone, string.Empty, string.Empty));
        }
        foreach (Subbank subbank in subbanks)
        {
            foreach (string range in subbank.ToneRanges ?? [])
            {
                if (!VoiceColorEditorViewModel.TryParseToneRange(range, out int start, out int end)) continue;
                for (int tone = Math.Max(0, start); tone <= Math.Min(end, VoiceColorEditorViewModel.ToneCount - 1); tone++)
                {
                    VoiceColorRowViewModel row = Rows[VoiceColorEditorViewModel.ToneCount - 1 - tone];
                    row.Prefix = subbank.Prefix ?? string.Empty;
                    row.Suffix = subbank.Suffix ?? string.Empty;
                }
            }
        }
    }

    public override string ToString() => string.IsNullOrEmpty(Name)
        ? LocalizedText.S("VoiceColors.Main", "(main)")
        : Name;
}

/// <summary>
/// 音色编辑弹窗：移植桌面端“编辑子音库”窗口。
/// 保存时写入声库的 character.yaml，并通知编辑器按新的音色表重新映射。
/// </summary>
public sealed class VoiceColorEditorViewModel : PopupViewModelBase
{
    /// <summary>可编辑的音高总数（C-1 到 B9），与桌面端一致。</summary>
    public const int ToneCount = 12 * 11;

    private readonly USinger _singer;

    /// <summary>弹窗标题。</summary>
    public string Title => LocalizedText.S("VoiceColors.Title", "Voice colors");

    /// <summary>该声库已有的音色。</summary>
    public ObservableCollection<VoiceColorViewModel> Colors { get; } = [];

    /// <summary>当前正在编辑的音色。</summary>
    [Reactive] public VoiceColorViewModel? SelectedColor { get; set; }

    /// <summary>当前音色是否能改名或删除（主音色不可以）。</summary>
    [Reactive] public bool IsEditableColor { get; private set; }

    /// <summary>要写入所选范围的前缀。</summary>
    [Reactive] public string Prefix { get; set; } = string.Empty;

    /// <summary>要写入所选范围的后缀。</summary>
    [Reactive] public string Suffix { get; set; } = string.Empty;

    /// <summary>范围的起点音高。</summary>
    [Reactive] public string FromTone { get; set; }

    /// <summary>范围的终点音高。</summary>
    [Reactive] public string ToTone { get; set; }

    /// <summary>可选的音高名称，从低到高。</summary>
    public IReadOnlyList<string> ToneNames { get; } =
        [.. Enumerable.Range(0, ToneCount).Select(MusicMath.GetToneName)];

    /// <summary>声库目录里是否有 prefix.map 可以导入。</summary>
    public bool CanImportPrefixMap => File.Exists(Path.Combine(_singer.Location, "prefix.map"));

    public ReactiveCommand<Unit, Unit> AddColorCommand { get; }
    public ReactiveCommand<Unit, Unit> RenameColorCommand { get; }
    public ReactiveCommand<Unit, Unit> RemoveColorCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyRangeCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyAllCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearRangeCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportPrefixMapCommand { get; }
    public ReactiveCommand<VoiceColorRowViewModel, Unit> PickRowCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    public VoiceColorEditorViewModel(USinger singer)
    {
        _singer = singer;
        // 默认范围覆盖常用音域 C1 到 C7。
        FromTone = MusicMath.GetToneName(24);
        ToTone = MusicMath.GetToneName(96);
        LoadColors();

        this.WhenAnyValue(model => model.SelectedColor)
            .Subscribe(color => IsEditableColor = color != null && !string.IsNullOrEmpty(color.Name));

        AddColorCommand = ReactiveCommand.CreateFromTask(AddColorAsync);
        RenameColorCommand = ReactiveCommand.CreateFromTask(RenameColorAsync,
            this.WhenAnyValue(model => model.IsEditableColor));
        RemoveColorCommand = ReactiveCommand.Create(RemoveColor,
            this.WhenAnyValue(model => model.IsEditableColor));
        ApplyRangeCommand = ReactiveCommand.Create(() => ApplyToRange(Prefix, Suffix));
        ApplyAllCommand = ReactiveCommand.Create(() => ApplyToRange(Prefix, Suffix, all: true));
        ClearRangeCommand = ReactiveCommand.Create(() => ApplyToRange(string.Empty, string.Empty));
        ImportPrefixMapCommand = ReactiveCommand.Create(ImportPrefixMap);
        PickRowCommand = ReactiveCommand.Create<VoiceColorRowViewModel>(row =>
        {
            Prefix = row.Prefix;
            Suffix = row.Suffix;
            FromTone = ToTone = row.Tone;
        });
        SaveCommand = ReactiveCommand.Create(Save);
        CancelCommand = ReactiveCommand.Create(() => RaiseClose(false));
    }

    private void LoadColors()
    {
        Colors.Clear();
        Dictionary<string, List<Subbank>> byColor = [];
        foreach (USubbank subbank in _singer.Subbanks)
        {
            string color = subbank.Color ?? string.Empty;
            if (!byColor.TryGetValue(color, out List<Subbank>? list))
            {
                byColor[color] = list = [];
            }
            list.Add(subbank.subbank);
        }
        foreach (string key in byColor.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            Colors.Add(new VoiceColorViewModel(key, byColor[key]));
        }
        if (Colors.Count == 0)
        {
            Colors.Add(new VoiceColorViewModel(string.Empty, []));
        }
        SelectedColor = Colors[0];
    }

    private async Task AddColorAsync()
    {
        string? name = await TextInputPopupService.ShowAsync(
            LocalizedText.S("VoiceColors.Add", "Add color"),
            LocalizedText.S("VoiceColors.AddHint", "Give the new voice color a name, for example Sweet or Whisper."),
            LocalizedText.S("VoiceColors.NameWatermark", "Color name"),
            validate: text => string.IsNullOrWhiteSpace(text)
                ? LocalizedText.S("VoiceColors.NameEmpty", "The name can't be empty.")
                : Colors.Any(color => color.Name == text.Trim())
                    ? LocalizedText.S("VoiceColors.NameTaken", "There is already a color with this name.")
                    : null);
        if (string.IsNullOrWhiteSpace(name)) return;
        VoiceColorViewModel color = new(name.Trim(), []);
        Colors.Add(color);
        SelectedColor = color;
    }

    private async Task RenameColorAsync()
    {
        if (SelectedColor is not { Name.Length: > 0 } color) return;
        string? name = await TextInputPopupService.ShowAsync(
            LocalizedText.S("VoiceColors.Rename", "Rename color"), string.Empty,
            LocalizedText.S("VoiceColors.NameWatermark", "Color name"), color.Name,
            validate: text => string.IsNullOrWhiteSpace(text)
                ? LocalizedText.S("VoiceColors.NameEmpty", "The name can't be empty.")
                : text.Trim() != color.Name && Colors.Any(other => other.Name == text.Trim())
                    ? LocalizedText.S("VoiceColors.NameTaken", "There is already a color with this name.")
                    : null);
        if (string.IsNullOrWhiteSpace(name)) return;
        color.Name = name.Trim();
        // 名称改变后让下拉框刷新显示。
        int index = Colors.IndexOf(color);
        Colors[index] = color;
        SelectedColor = color;
    }

    private void RemoveColor()
    {
        if (SelectedColor is not { Name.Length: > 0 } color) return;
        Colors.Remove(color);
        SelectedColor = Colors[0];
    }

    /// <summary>把前缀、后缀写进所选音高范围；起点比终点高时自动对调。</summary>
    private void ApplyToRange(string prefix, string suffix, bool all = false)
    {
        if (SelectedColor == null) return;
        int from = all ? 0 : MusicMath.NameToTone(FromTone);
        int to = all ? ToneCount - 1 : MusicMath.NameToTone(ToTone);
        if (from < 0 || to < 0) return;
        if (from > to) (from, to) = (to, from);
        foreach (VoiceColorRowViewModel row in SelectedColor.Rows.Where(row => row.Index >= from && row.Index <= to))
        {
            row.Prefix = prefix;
            row.Suffix = suffix;
        }
    }

    /// <summary>读取声库自带的 prefix.map，把它的前缀和后缀填进当前音色。</summary>
    private void ImportPrefixMap()
    {
        string file = Path.Combine(_singer.Location, "prefix.map");
        if (SelectedColor == null || !File.Exists(file))
        {
            ToastService.Enqueue(LocalizedText.S("VoiceColors.NoPrefixMap", "This voicebank has no prefix.map."));
            return;
        }
        int imported = 0;
        try
        {
            using StreamReader reader = new(file, _singer.TextFileEncoding);
            while (reader.ReadLine() is { } line)
            {
                string[] parts = line.Trim().Split('\t');
                if (parts.Length != 3) continue;
                VoiceColorRowViewModel? row = SelectedColor.Rows.FirstOrDefault(row => row.Tone == parts[0]);
                if (row == null) continue;
                row.Prefix = parts[1];
                row.Suffix = parts[2];
                imported++;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "读取 prefix.map 失败");
            ToastService.Enqueue(LocalizedText.S("VoiceColors.PrefixMapFailed", "Couldn't read prefix.map."));
            return;
        }
        ToastService.Enqueue(string.Format(
            LocalizedText.S("VoiceColors.PrefixMapDone", "Imported {0} tones from prefix.map."), imported));
    }

    /// <summary>写入 character.yaml，刷新歌手并通知编辑器重新映射音色。</summary>
    private void Save()
    {
        string yamlFile = Path.Combine(_singer.Location, "character.yaml");
        try
        {
            VoicebankConfig? config = null;
            try
            {
                if (File.Exists(yamlFile))
                {
                    using FileStream input = File.OpenRead(yamlFile);
                    config = VoicebankConfig.Load(input);
                }
            }
            catch (Exception ex)
            {
                // 读不出旧配置时按空配置写入，和桌面端一致。
                Log.Warning(ex, "读取 character.yaml 失败，将重新创建");
            }
            config ??= new VoicebankConfig();
            config.Subbanks = ColorsToSubbanks();
            using (FileStream output = File.Open(yamlFile, FileMode.Create))
            {
                config.Save(output);
            }
            _singer.Reload();
            DocManager.Inst.ExecuteCmd(new SingersRefreshedNotification(_singer));
            DocManager.Inst.ExecuteCmd(new OtoChangedNotification());
            DocManager.Inst.ExecuteCmd(new VoiceColorRemappingNotification(-1, true));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "保存音色失败");
            ToastService.Enqueue(LocalizedText.S("VoiceColors.SaveFailed", "Couldn't save the voice colors. Check Options → Export logs."));
            return;
        }
        ToastService.Enqueue(LocalizedText.S("VoiceColors.Saved", "Voice colors saved."));
        RaiseClose(true);
    }

    private Subbank[] ColorsToSubbanks()
    {
        List<Subbank> result = [];
        foreach (VoiceColorViewModel color in Colors)
        {
            Dictionary<(string, string), Subbank> subbanks = [];
            Dictionary<(string, string), SortedSet<int>> toneSets = [];
            foreach (VoiceColorRowViewModel row in color.Rows)
            {
                (string, string) key = (row.Prefix ?? string.Empty, row.Suffix ?? string.Empty);
                if (!subbanks.ContainsKey(key))
                {
                    subbanks[key] = new Subbank { Color = color.Name, Prefix = key.Item1, Suffix = key.Item2 };
                    toneSets[key] = [];
                }
                toneSets[key].Add(row.Index);
            }
            foreach ((string, string) key in subbanks.Keys)
            {
                subbanks[key].ToneRanges = ToneSetToRanges(toneSets[key]);
            }
            result.AddRange(subbanks.Values);
        }
        return [.. result];
    }

    private static string[] ToneSetToRanges(SortedSet<int> toneSet)
    {
        List<string> ranges = [];
        int start = -1;
        for (int tone = 0; tone <= ToneCount; tone++)
        {
            bool inSet = tone < ToneCount && toneSet.Contains(tone);
            if (start < 0)
            {
                if (inSet) start = tone;
                continue;
            }
            if (inSet) continue;
            ranges.Add(start == tone - 1
                ? MusicMath.GetToneName(start)
                : $"{MusicMath.GetToneName(start)}-{MusicMath.GetToneName(tone - 1)}");
            start = -1;
        }
        return [.. ranges];
    }

    /// <summary>解析 "C4" 或 "C1-C4" 形式的音高范围。</summary>
    public static bool TryParseToneRange(string range, out int start, out int end)
    {
        start = MusicMath.NameToTone(range);
        if (start >= 0)
        {
            end = start;
            return true;
        }
        for (int i = 1; i < range.Length - 1; i++)
        {
            if (range[i] != '-') continue;
            start = MusicMath.NameToTone(range[..i]);
            end = MusicMath.NameToTone(range[(i + 1)..]);
            if (start >= 0 && end >= 0) return true;
        }
        start = end = -1;
        return false;
    }
}
