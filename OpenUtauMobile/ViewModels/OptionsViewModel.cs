using System;
using System.Reactive;
using System.Reactive.Linq;
using OpenUtau.Core.Util;
using ReactiveUI.Fody.Helpers;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services;
using OpenUtauMobile.Services.Dialogs;
using ReactiveUI;

namespace OpenUtauMobile.ViewModels;

public class OptionsViewModel : NavigateViewModelBase
{
    /// <summary>是否提前渲染歌手试听。</summary>
    [Reactive] public bool AuditionPrepareEnabled { get; set; }
    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenSettingsCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenDependencyManagerCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenPluginManagerCommand { get; }
    /// <summary>iOS 与浏览器无法启动外部程序，不提供自定义重采样器入口。</summary>
    public bool IsResamplerManagerAvailable => !OperatingSystem.IsIOS() && !OperatingSystem.IsBrowser();
    /// <summary>iOS 的预编译应用无法加载额外 DLL，不提供插件管理入口。</summary>
    public bool IsPluginManagerAvailable => !OperatingSystem.IsIOS();
    public ReactiveCommand<Unit, Unit> OpenResamplerCatalogCommand { get; }
    /// <summary>仅在平台注册了沙箱传输能力时显示文件管理入口。</summary>
    public bool IsSandboxFileManagerAvailable => ServiceHub.SandboxFileTransferService != null;
    public ReactiveCommand<Unit, Unit> OpenSandboxFileManagerCommand { get; }
    /// <summary>打开 .oubf 备份与还原页面。</summary>
    public ReactiveCommand<Unit, Unit> OpenBackupCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenHelpCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenExportLogsCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenAboutCommand { get; }

    public OptionsViewModel(MainViewModel navigator) : base(navigator)
    {
        AuditionPrepareEnabled = Preferences.Default.AuditionPrepareEnabled;
        this.WhenAnyValue(model => model.AuditionPrepareEnabled).Skip(1).Subscribe(enabled =>
        {
            Preferences.Default.AuditionPrepareEnabled = enabled;
            Preferences.Save();
            // 刚开启时顺便把现有还没渲染的声库补上。
            if (enabled) _ = SingerAuditionPrepareService.PrepareAllAsync();
        });
        BackCommand = ReactiveCommand.Create(OnBack);
        OpenSettingsCommand = ReactiveCommand.Create(OnOpenSettings);
        OpenDependencyManagerCommand = ReactiveCommand.Create(OnOpenDependencyManager);
        OpenPluginManagerCommand = ReactiveCommand.Create(() => Navigator.Navigate(new PluginManagerViewModel(Navigator)));
        OpenResamplerCatalogCommand = ReactiveCommand.Create(() => Navigator.Navigate(new ResamplerCatalogViewModel(Navigator)));
        OpenSandboxFileManagerCommand = ReactiveCommand.Create(() => Navigator.Navigate(new SandboxFileManagerViewModel(Navigator)));
        OpenBackupCommand = ReactiveCommand.Create(() => Navigator.Navigate(new BackupViewModel(Navigator)));
        OpenHelpCommand = ReactiveCommand.Create(OnOpenHelp);
        OpenExportLogsCommand = ReactiveCommand.Create(OnOpenExportLogs);
        OpenAboutCommand = ReactiveCommand.Create(OnOpenAbout);
    }

    private void OnBack()
    {
        Navigator.NavigateBack(this);
    }

    private void OnOpenSettings()
    {
        Navigator.Navigate(new SettingsViewModel(Navigator));
    }

    private void OnOpenDependencyManager()
    {
        Navigator.Navigate(new DependencyManagerViewModel(Navigator));
    }

    private void OnOpenHelp()
    {
        // TODO: Navigator.Navigate(new HelpViewModel(Navigator));
        ToastService.Enqueue(L.S("Options.Toast.HelpNotImpl"));
    }

    private void OnOpenExportLogs()
    {
        Navigator.Navigate(new ExportLogsViewModel(Navigator));
    }

    private void OnOpenAbout()
    {
        Navigator.Navigate(new AboutViewModel(Navigator));
    }
}
