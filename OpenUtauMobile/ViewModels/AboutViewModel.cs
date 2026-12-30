using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Reflection;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services.Dialogs;
using OpenUtauMobile.Services.Platform;
using ReactiveUI;

namespace OpenUtauMobile.ViewModels;

public class AboutViewModel : NavigateViewModelBase
{
    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenHomepageCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenLicenseCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenCreditsCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenFeedbackCommand { get; }
    /// <summary>打开功能指南弹窗（应用内列表，不跳转浏览器）。</summary>
    public ReactiveCommand<Unit, Unit> OpenFeatureGuideCommand { get; } =
        ReactiveCommand.CreateFromTask(async () => { await PopupService.Show<object>(new Controls.FeatureGuidePopup(), new FeatureGuideViewModel()); });

    /// <summary>功能指南入口的标题与副标题。</summary>
    public string FeatureGuideEntryTitle => LocalizedText.S("About.Features", "Features in this version");
    public string FeatureGuideEntryDescription => LocalizedText.S("About.Features.Desc", "Where to find what's been added, and what each feature does");

    /// <summary>查看当前版本的更新说明。</summary>
    public ReactiveCommand<Unit, Unit> OpenWhatsNewCommand { get; } =
        ReactiveCommand.CreateFromTask(() => Services.UpdateCheckService.ShowCurrentNotesAsync());

    /// <summary>“更新说明”入口的标题与副标题。</summary>
    public string WhatsNewTitle => LocalizedText.S("About.WhatsNew", "What's new in this version");
    public string WhatsNewDescription => LocalizedText.S("About.WhatsNew.Desc", "Read the patch notes for the version you have installed");

    /// <summary>“功能来源”分组标题。</summary>
    public string FeatureCreditsTitle => LocalizedText.S("About.FeatureCredits", "Where our added features come from");

    /// <summary>本分支新增功能所用的项目、模型与作者。</summary>
    public IReadOnlyList<CreditItem> Credits { get; }

    public string Version { get; }
    public string CoreVersion { get; }
    public string BuildNumber { get; }
    public string BuildTimestamp { get; }
    public string BuildMachine { get; }
    public string SourceCommit { get; }
    public string ActionRunId { get; }

    public AboutViewModel(MainViewModel navigator) : base(navigator)
    {
        BackCommand = ReactiveCommand.Create(OnBack);
        OpenHomepageCommand = ReactiveCommand.CreateFromTask(
            () => OpenUrlAsync("https://github.com/vocoder712/OpenUtauMobile"));
        OpenLicenseCommand = ReactiveCommand.CreateFromTask(
            () => OpenUrlAsync("https://github.com/vocoder712/OpenUtauMobile/blob/dev/LICENSE"));
        OpenCreditsCommand = ReactiveCommand.CreateFromTask(
            () => OpenUrlAsync("https://github.com/vocoder712/OpenUtauMobile/graphs/contributors?all=1"));
        OpenFeedbackCommand = ReactiveCommand.CreateFromTask(
                () => OpenUrlAsync("https://github.com/vocoder712/OpenUtauMobile/blob/dev/CONTRIBUTING.md"));

        Credits =
        [
            Credit("OpenUtau Mobile — vocoder712", "The app this fork is based on",
                "https://github.com/vocoder712/OpenUtauMobile"),
            Credit("UtauV — emeraldsingers", "Auto pitch (PITD generator) and Harmony generator",
                "https://github.com/emeraldsingers/UtauV"),
            Credit("GAME — openvpi", "Generative Adaptive MIDI Extractor, used to extract notes from audio",
                "https://github.com/openvpi/GAME"),
            Credit("Moonshine — Moonshine AI", "Speech recognition that writes lyrics onto extracted notes",
                "https://huggingface.co/moonshine-ai/moonshine"),
            Credit("wav2vec 2.0 — Meta AI", "Aligns lyrics to the moment each syllable is sung",
                "https://huggingface.co/facebook/wav2vec2-base-960h"),
            Credit("TalkLoid and the retrained GAME model — sparky-commits1637", "Speech pitch model and custom note-extraction model",
                "https://github.com/sparky-commits1637"),
            Credit("Kirameku Hikaru voicebank — sparky_rulezzz", "The starter voicebank bundled with the app",
                "https://github.com/sparky-commits1637"),
            Credit("Piano roll video export — community patch", "Contributed patch, adapted for this app",
                "https://github.com/sparky-commits1637/OpenUtauMobile"),
            Credit("Claude — Anthropic", "AI that wrote and integrated these additions, directed by sparky-commits1637",
                "https://claude.com/claude-code"),
        ];

        // 使用 typeof(...).Assembly 替代 GetEntryAssembly()，
        // 因为在 Android 等平台上 GetEntryAssembly() 可能无法正确识别入口程序集
        Assembly assembly = typeof(AboutViewModel).Assembly;

        Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion ?? L.S("Common.Unknown");

        AssemblyMetadataAttribute[] metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();
        CoreVersion = GetMetadata(metadata, "CoreVersion");
        BuildNumber = GetMetadata(metadata, "BuildNumber");
        BuildTimestamp = GetMetadata(metadata, "BuildTimestamp");
        BuildMachine = GetMetadata(metadata, "BuildMachine");
        SourceCommit = GetMetadata(metadata, "SourceCommit");
        ActionRunId = GetMetadata(metadata, "ActionRunId");
    }

    private static CreditItem Credit(string title, string description, string url) => new()
    {
        Title = title,
        Description = description,
        OpenCommand = ReactiveCommand.CreateFromTask(() => OpenUrlAsync(url)),
    };

    private static string GetMetadata(AssemblyMetadataAttribute[] metadata, string key)
    {
        string? value = metadata.FirstOrDefault(attribute => attribute.Key == key)?.Value;
        return string.IsNullOrWhiteSpace(value) || value == "Unknown" ? L.S("Common.Unknown") : value;
    }

    private void OnBack()
    {
        Navigator.NavigateBack(this);
    }

    private static async System.Threading.Tasks.Task OpenUrlAsync(string url)
    {
        ExternalUrlLaunchResult result = await ExternalUrlService.OpenAsync(url);
        if (!result.Succeeded)
        {
            ToastService.Enqueue(L.S("About.Toast.OpenLinkFailed"));
        }
    }
}

/// <summary>关于页“功能来源”中的一项：名称、用途说明，以及点击后打开项目主页的命令。</summary>
public sealed class CreditItem
{
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required ReactiveCommand<Unit, Unit> OpenCommand { get; init; }
}
