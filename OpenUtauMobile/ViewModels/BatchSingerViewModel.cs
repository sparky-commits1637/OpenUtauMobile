using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using OpenUtau.Core.Ustx;
using OpenUtauMobile.Helpers;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace OpenUtauMobile.ViewModels;

/// <summary>批量设置歌手弹窗中的一条轨道。</summary>
public sealed class BatchSingerTrackItem : ReactiveObject
{
    public required UTrack Track { get; init; }
    public required string Name { get; init; }
    public required string CurrentSinger { get; init; }
    [Reactive] public bool IsSelected { get; set; }
}

/// <summary>选择要统一设置歌手的轨道；确认后返回所选轨道列表，取消返回 null。</summary>
public sealed class BatchSingerViewModel : PopupViewModelBase
{
    public ObservableCollection<BatchSingerTrackItem> Items { get; } = [];

    public string Title => LocalizedText.S("BatchSinger.Title", "Set singer for tracks");
    public string Hint => LocalizedText.S("BatchSinger.Hint", "Tick the tracks that should use the same singer. You pick the singer next.");
    public string SelectAllLabel => LocalizedText.S("ImportTracks.SelectAll", "Select all");
    public string SelectNoneLabel => LocalizedText.S("ImportTracks.SelectNone", "Select none");
    public string CancelLabel => LocalizedText.S("Common.Cancel", "Cancel");
    public string ContinueLabel => LocalizedText.S("BatchSinger.Continue", "Choose singer");

    public ReactiveCommand<Unit, Unit> SelectAllCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectNoneCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> ContinueCommand { get; }

    public BatchSingerViewModel(IEnumerable<UTrack> tracks)
    {
        int index = 1;
        foreach (UTrack track in tracks)
        {
            string name = string.IsNullOrWhiteSpace(track.TrackName) ? $"Track {index}" : track.TrackName;
            Items.Add(new BatchSingerTrackItem
            {
                Track = track,
                Name = name,
                CurrentSinger = track.Singer?.Name ?? "—",
            });
            index++;
        }

        SelectAllCommand = ReactiveCommand.Create(() => { foreach (BatchSingerTrackItem i in Items) i.IsSelected = true; });
        SelectNoneCommand = ReactiveCommand.Create(() => { foreach (BatchSingerTrackItem i in Items) i.IsSelected = false; });
        CancelCommand = ReactiveCommand.Create(() => RaiseClose(null));
        ContinueCommand = ReactiveCommand.Create(() =>
        {
            List<UTrack> chosen = Items.Where(i => i.IsSelected).Select(i => i.Track).ToList();
            RaiseClose(chosen.Count == 0 ? null : chosen);
        });
    }

    public override void RequestBack() => RaiseClose(null);
}
