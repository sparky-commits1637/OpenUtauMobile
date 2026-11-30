using System.Reactive;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace OpenUtauMobile.ViewModels;

/// <summary>歌手条款弹窗：显示 readme，同意 / 不同意；不同意后可选择删除歌手或暂不使用。</summary>
public sealed class TermsViewModel : PopupViewModelBase
{
    public string SingerName { get; }
    public string FileName { get; }
    public string Text { get; }

    /// <summary>展开后文本区域更高，便于阅读长文本。</summary>
    [Reactive] public bool IsExpanded { get; set; }
    /// <summary>已点“不同意”，显示后续选项。</summary>
    [Reactive] public bool IsDeclining { get; set; }

    public double TextHeight => IsExpanded ? 620 : 280;
    public bool IsAsking => !IsDeclining;

    public string Title => LocalizedText.S("Terms.Title", "Terms of use");
    public string Intro => string.Format(LocalizedText.S("Terms.Intro", "{0} comes with a readme from its creator. Please read it before using this voicebank."), SingerName);
    public string DeclineIntro => LocalizedText.S("Terms.DeclineIntro", "You didn't agree to the terms, so you can't use this voicebank. What would you like to do?");
    public string AgreeLabel => LocalizedText.S("Terms.Agree", "I agree");
    public string DisagreeLabel => LocalizedText.S("Terms.Disagree", "I don't agree");
    public string DeleteLabel => LocalizedText.S("Terms.Delete", "Delete voicebank");
    public string KeepLabel => LocalizedText.S("Terms.Keep", "Keep it, don't use");
    public string BackLabel => LocalizedText.S("Terms.Back", "Back to terms");

    public ReactiveCommand<Unit, Unit> ToggleExpandCommand { get; }
    public ReactiveCommand<Unit, Unit> AgreeCommand { get; }
    public ReactiveCommand<Unit, Unit> DisagreeCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> KeepCommand { get; }
    public ReactiveCommand<Unit, Unit> BackCommand { get; }

    public TermsViewModel(string singerName, string fileName, string text)
    {
        SingerName = singerName;
        FileName = fileName;
        Text = text;
        ToggleExpandCommand = ReactiveCommand.Create(() =>
        {
            IsExpanded = !IsExpanded;
            this.RaisePropertyChanged(nameof(TextHeight));
        });
        AgreeCommand = ReactiveCommand.Create(() => RaiseClose(TermsDecision.Agreed));
        DisagreeCommand = ReactiveCommand.Create(() =>
        {
            IsDeclining = true;
            this.RaisePropertyChanged(nameof(IsAsking));
        });
        BackCommand = ReactiveCommand.Create(() =>
        {
            IsDeclining = false;
            this.RaisePropertyChanged(nameof(IsAsking));
        });
        DeleteCommand = ReactiveCommand.Create(() => RaiseClose(TermsDecision.Delete));
        KeepCommand = ReactiveCommand.Create(() => RaiseClose(TermsDecision.Keep));
    }

    /// <summary>返回键等同于“暂不使用”。</summary>
    public override void RequestBack() => RaiseClose(TermsDecision.Keep);
}
