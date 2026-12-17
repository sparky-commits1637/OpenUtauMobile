using System;
using System.Collections.Generic;
using System.IO;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using OpenUtau.Core;
using OpenUtau.Core.Util;
using OpenUtauMobile.Helpers;
using OpenUtauMobile.Services;
using OpenUtauMobile.Services.Projects;
using OpenUtauMobile.Storage;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Serilog;

namespace OpenUtauMobile.ViewModels;

/// <summary>创建与还原 .oubf 备份，密码、提示和恢复问题均为可选。</summary>
public sealed class BackupViewModel : NavigateViewModelBase
{
    /// <summary>选择此项表示使用自定义恢复问题。</summary>
    public const string CustomQuestionKey = "__custom__";

    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> CreateCommand { get; }
    public ReactiveCommand<Unit, Unit> PickCommand { get; }
    public ReactiveCommand<Unit, Unit> RestoreCommand { get; }

    /// <summary>预设恢复问题，最后一项允许用户自己写。</summary>
    public IReadOnlyList<string> Questions { get; } =
    [
        LocalizedText.S("Backup.Q.Teacher", "Who was your teacher in 6th grade?"),
        LocalizedText.S("Backup.Q.Street", "What street did you grow up on?"),
        LocalizedText.S("Backup.Q.Pet", "What was the name of your first pet?"),
        LocalizedText.S("Backup.Q.Song", "What was the first song you ever made?"),
        LocalizedText.S("Backup.Q.Custom", "Write my own question…"),
    ];

    [Reactive] public string Password { get; set; } = string.Empty;
    [Reactive] public string Hint { get; set; } = string.Empty;
    [Reactive] public bool UseRecovery { get; set; }
    [Reactive] public int QuestionIndex { get; set; }
    [Reactive] public string CustomQuestion { get; set; } = string.Empty;
    [Reactive] public string Answer { get; set; } = string.Empty;

    [Reactive] public bool IsBusy { get; private set; }
    [Reactive] public string Status { get; private set; } = string.Empty;
    [Reactive] public string Progress { get; private set; } = string.Empty;

    [Reactive] public string PickedName { get; private set; } = string.Empty;
    [Reactive] public bool HasPicked { get; private set; }
    [Reactive] public bool PickedEncrypted { get; private set; }
    [Reactive] public bool PickedHasRecovery { get; private set; }
    [Reactive] public string PickedHint { get; private set; } = string.Empty;
    [Reactive] public string PickedQuestion { get; private set; } = string.Empty;
    [Reactive] public string RestoreSecret { get; set; } = string.Empty;
    [Reactive] public bool RestoreWithAnswer { get; set; }
    /// <summary>还原时是否一并还原设置（默认还原）。</summary>
    [Reactive] public bool RestoreSettings { get; set; } = true;

    /// <summary>选了自定义问题时才显示输入框。</summary>
    public bool IsCustomQuestion => QuestionIndex == Questions.Count - 1;

    public string WarningText => LocalizedText.S("Backup.Warning",
        "If you forget the password and the recovery answer, the backup cannot be opened by anyone, including us.");

    private string? _pickedPath;
    private CancellationTokenSource? _cts;

    public BackupViewModel(MainViewModel navigator) : base(navigator)
    {
        BackCommand = ReactiveCommand.Create(() => { _cts?.Cancel(); Navigator.NavigateBack(this); });
        CreateCommand = ReactiveCommand.CreateFromTask(CreateAsync,
            this.WhenAnyValue(model => model.IsBusy, busy => !busy));
        PickCommand = ReactiveCommand.CreateFromTask(PickAsync,
            this.WhenAnyValue(model => model.IsBusy, busy => !busy));
        RestoreCommand = ReactiveCommand.CreateFromTask(RestoreAsync,
            this.WhenAnyValue(model => model.IsBusy, model => model.HasPicked, (busy, picked) => !busy && picked));
        this.WhenAnyValue(model => model.QuestionIndex).Subscribe(_ => this.RaisePropertyChanged(nameof(IsCustomQuestion)));
    }

    private async Task CreateAsync()
    {
        ISandboxFileTransferService? transfer = ServiceHub.SandboxFileTransferService;
        if (transfer == null) return;
        string question = IsCustomQuestion ? CustomQuestion : Questions[Math.Clamp(QuestionIndex, 0, Questions.Count - 2)];
        bool recovery = UseRecovery && !string.IsNullOrEmpty(Password) &&
            !string.IsNullOrWhiteSpace(question) && !string.IsNullOrWhiteSpace(Answer);
        if (UseRecovery && !recovery)
        {
            Status = LocalizedText.S("Backup.NeedRecovery", "Set a password, a question and an answer, or turn recovery off.");
            return;
        }
        BackupOptions options = new(Password, Hint, recovery ? question : null, recovery ? Answer : null);
        string name = "OpenUtauMobile-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".oubf";
        string output = Path.Combine(PathManager.Inst.CachePath, name);
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Status = LocalizedText.S("Backup.Working", "Creating backup…");
        try
        {
            // 设置由后台合并写入磁盘，先等待落盘，确保备份里是最新设置。
            await PreferencesWriter.Inst.SaveAsync();
            IProgress<string> progress = new Progress<string>(text => Progress = text);
            await BackupService.CreateAsync(PathManager.Inst.RootPath, output, options, progress, _cts.Token);
            Progress = string.Empty;
            bool saved = await transfer.SaveAsync(output, name, _cts.Token);
            Status = saved ? LocalizedText.S("Backup.Saved", "Backup saved.") : LocalizedText.S("Backup.Cancelled", "Cancelled.");
        }
        catch (OperationCanceledException) { Status = LocalizedText.S("Backup.Cancelled", "Cancelled."); }
        catch (Exception exception)
        {
            Log.Error(exception, "创建备份失败");
            Status = LocalizedText.S("Backup.Failed", "Backup failed: ") + exception.Message;
        }
        finally
        {
            try { if (File.Exists(output)) File.Delete(output); } catch (IOException) { }
            IsBusy = false;
            Progress = string.Empty;
        }
    }

    private async Task PickAsync()
    {
        ISandboxFileTransferService? transfer = ServiceHub.SandboxFileTransferService;
        if (transfer == null) return;
        IsBusy = true;
        try
        {
            await using SandboxImportBatch? batch = await transfer.PickAsync(false);
            if (batch == null) return;
            await foreach (SandboxImportEntry entry in batch.GetEntriesAsync(CancellationToken.None))
            {
                if (entry.IsDirectory || entry.OpenReadAsync == null) continue;
                if (!entry.RelativePath.EndsWith(".oubf", StringComparison.OrdinalIgnoreCase))
                {
                    Status = LocalizedText.S("Backup.NotBackup", "That is not an .oubf backup file.");
                    return;
                }
                string temp = Path.Combine(PathManager.Inst.CachePath, "picked-" + Guid.NewGuid().ToString("N") + ".oubf");
                await using (Stream source = await entry.OpenReadAsync())
                await using (FileStream target = File.Create(temp)) await source.CopyToAsync(target);
                BackupInfo info;
                try { info = BackupService.ReadInfo(temp); }
                catch (InvalidDataException)
                {
                    File.Delete(temp);
                    Status = LocalizedText.S("Backup.NotBackup", "That is not an .oubf backup file.");
                    return;
                }
                ClearPicked();
                _pickedPath = temp;
                PickedName = Path.GetFileName(entry.RelativePath);
                PickedEncrypted = info.Encrypted;
                PickedHint = info.Hint ?? string.Empty;
                PickedQuestion = info.Question ?? string.Empty;
                PickedHasRecovery = info.Question != null;
                RestoreSecret = string.Empty;
                RestoreWithAnswer = false;
                HasPicked = true;
                Status = string.Empty;
                return;
            }
        }
        catch (Exception exception)
        {
            Log.Error(exception, "选择备份失败");
            Status = LocalizedText.S("Backup.Failed", "Backup failed: ") + exception.Message;
        }
        finally { IsBusy = false; }
    }

    private async Task RestoreAsync()
    {
        if (_pickedPath == null) return;
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Status = LocalizedText.S("Backup.Restoring", "Restoring…");
        try
        {
            IProgress<string> progress = new Progress<string>(text => Progress = text);
            int count = await BackupService.RestoreAsync(_pickedPath, PathManager.Inst.RootPath,
                RestoreSecret, RestoreWithAnswer, RestoreSettings, progress, _cts.Token);
            if (RestoreSettings) Preferences.ReloadFromDisk();
            Status = string.Format(LocalizedText.S("Backup.Restored",
                "Restored {0} files. Existing files were kept; restart the app to load restored voicebanks and settings."), count);
            ClearPicked();
        }
        catch (BackupAuthException)
        {
            Status = LocalizedText.S("Backup.WrongSecret", "Wrong password or damaged file.");
        }
        catch (OperationCanceledException) { Status = LocalizedText.S("Backup.Cancelled", "Cancelled."); }
        catch (Exception exception)
        {
            Log.Error(exception, "还原备份失败");
            Status = LocalizedText.S("Backup.Failed", "Backup failed: ") + exception.Message;
        }
        finally
        {
            IsBusy = false;
            Progress = string.Empty;
        }
    }

    private void ClearPicked()
    {
        if (_pickedPath != null)
        {
            try { File.Delete(_pickedPath); } catch (IOException) { }
            _pickedPath = null;
        }
        HasPicked = false;
        PickedName = string.Empty;
    }
}
