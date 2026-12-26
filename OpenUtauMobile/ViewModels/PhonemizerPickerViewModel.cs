using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using Avalonia;
using Avalonia.Styling;
using OpenUtau.Api;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services;
using ReactiveUI;

namespace OpenUtauMobile.ViewModels;

/// <summary>语言标签及其可选音素器。</summary>
public sealed record PhonemizerLanguageItem(string Label, IReadOnlyList<PhonemizerPickerItem> Items);

/// <summary>直接从工厂元数据读取列表文案。</summary>
public sealed class PhonemizerPickerItem(PhonemizerFactory factory, bool isCurrent)
{
    public PhonemizerFactory Factory { get; } = factory;
    public bool IsCurrent { get; } = isCurrent;
    public string? Tag => Factory.tag;
    public string? Name => Factory.name;
    public string? Author => Factory.author;
    public bool HasTag => !string.IsNullOrWhiteSpace(Tag);
    public bool HasName => !string.IsNullOrWhiteSpace(Name);
    public bool HasAuthor => !string.IsNullOrWhiteSpace(Author);
    public string? AccessibleName => HasTag ? Tag : HasName ? Name : Author;
}

/// <summary>轨道与音符共享的音素选择弹窗。</summary>
public sealed class PhonemizerPickerViewModel : PopupViewModelBase, IDisposable
{
    private PhonemizerLanguageItem? currentGroup;
    public IReadOnlyList<PhonemizerLanguageItem> Groups { get; }
    public PhonemizerLanguageItem? CurrentGroup
    {
        get => currentGroup;
        set => this.RaiseAndSetIfChanged(ref currentGroup, value);
    }
    public bool AllowTrackDefault { get; }
    public bool HasNoFactories => Groups.Count == 0;
    public string TrackDefaultLabel { get; }
    public ReactiveCommand<PhonemizerFactory, Unit> SelectPhonemizerCommand { get; }
    public ReactiveCommand<Unit, Unit> UseTrackDefaultCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    public PhonemizerPickerViewModel() : this(new()) { }

    public PhonemizerPickerViewModel(PhonemizerPickerRequest request)
    {
        AllowTrackDefault = request.AllowTrackDefault;
        TrackDefaultLabel = request.TrackDefaultLabel ?? L.S("NoteProperties.TrackDefault");
        CancelCommand = ReactiveCommand.Create(RequestBack);
        UseTrackDefaultCommand = ReactiveCommand.Create(() =>
        {
            if (AllowTrackDefault) RaiseClose(new PhonemizerPickerResult(null));
        });
        PhonemizerFactory[] factories = AllowTrackDefault
            ? NotePhonemizerResolver.GetSelectableFactories() : PhonemizerFactory.GetAll();
        foreach (IGrouping<string, PhonemizerFactory> group in factories
            .GroupBy(f => f.language ?? string.Empty).OrderBy(g => g.Key))
        {
            Groups.Add(new(group, string.IsNullOrEmpty(group.Key) ? "General" : group.Key));
        }
        PhonemizerFactory? current = NotePhonemizerResolver.Resolve(request.CurrentName);
        if (Groups.Count > 0)
            CurrentGroup = Groups.FirstOrDefault(g => g.Key.Contains(current!), Groups[0]);
        this.WhenAnyValue(x => x.CurrentGroup).Subscribe(group =>
        {
            SelectedFactoryPair = null;
            PhonemizerFactories.Clear();
            if (group.Key == null) return;
            foreach (PhonemizerFactory factory in group.Key.OrderBy(f => f.name))
                PhonemizerFactories.Add(new(factory, factory.ToString()));
        }).DisposeWith(subscriptions);
        // 列表选中保持为空，避免初始绑定关闭弹窗。
        this.WhenAnyValue(x => x.SelectedFactoryPair).Where(pair => pair.HasValue).Subscribe(pair =>
            RaiseClose(new PhonemizerPickerResult(pair!.Value.Key))).DisposeWith(subscriptions);
    }

    public override void RequestBack() => RaiseClose(null);

    public void Dispose()
    {
        subscriptions.Dispose();
        CancelCommand.Dispose();
        UseTrackDefaultCommand.Dispose();
    }
}
