using System.Collections.Generic;
using System.Reactive;
using OpenUtauMobile.Helpers;
using ReactiveUI;

namespace OpenUtauMobile.ViewModels;

/// <summary>“本版新增功能指南”弹窗：列出原版没有的功能、它们的位置和作用。</summary>
public sealed class FeatureGuideViewModel : PopupViewModelBase
{
    /// <summary>弹窗标题。</summary>
    public string Title => LocalizedText.S("About.Features.Title", "Features added in this version");

    /// <summary>功能条目。</summary>
    public IReadOnlyList<FeatureGuideItem> Items { get; } =
    [
        Item("Singer audition", "Singers → open a singer → \"Audition this singer\"",
            "Plays a short demo song sung by that voicebank over an instrumental. Notes the voicebank can't sing are skipped."),
        Item("Prepare auditions in advance", "Options → Settings → Editing & Behaviour",
            "Pre-renders every voicebank's audition so it starts instantly. New voicebanks are prepared as you add them."),
        Item("Random singer", "Track singer picker → \"Random singer\"",
            "Picks a singer for the track for you, for when you just want to try something different."),
        Item("Voicebank terms", "Appears when you pick a singer that includes a readme file",
            "Shows the voicebank's terms so you can agree, keep it unused, or delete it. Your answer is remembered until the text changes."),
        Item("Resamplers", "Options → Resamplers",
            "Browse, download, install and test extra resamplers for rendering UTAU voicebanks."),
        Item("Backup and restore (.oubf)", "Options → Backup and restore",
            "Saves your voicebanks, projects and settings into one file, optionally password-protected, and restores them without overwriting existing files."),
        Item("Note extraction from audio", "Editor → select an audio clip → \"Note extraction\" in the floating toolbar",
            "Turns a recording into notes, and can write lyrics onto them and line them up with the singing."),
        Item("Auto pitch and harmony generator", "Editor → Batch edit",
            "Auto pitch draws natural pitch curves for you. The harmony generators add backing voices (pop, choir, cinematic, human)."),
        Item("Piano roll video export", "Editor → More → Export piano roll video",
            "Renders your song as a video of the piano roll, switching to the next singer's cover when the previous singer stops."),
        Item("Rendered waveform", "Piano roll (voice mode) → waveform button in the top-left corner",
            "Shows the rendered sound of the notes behind the piano roll so you can see what it sounds like."),
        Item("Smooth camera", "Automatic: while playing, and in exported videos",
            "The piano roll follows playback with a soft spring instead of jumping."),
        Item("Rounded \"Auto\" quantize box", "Piano roll → quantize selector",
            "The quantize choice is a rounded pill, so you can tell at a glance that this is the modded app."),
    ];

    /// <summary>关闭弹窗。</summary>
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    public FeatureGuideViewModel()
    {
        CloseCommand = ReactiveCommand.Create(RequestBack);
    }

    private static FeatureGuideItem Item(string name, string where, string what) =>
        new() { Name = name, Where = where, What = what };
}

/// <summary>功能指南中的一项：名称、位置、作用。</summary>
public sealed class FeatureGuideItem
{
    public required string Name { get; init; }
    public required string Where { get; init; }
    public required string What { get; init; }
}
