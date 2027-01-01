using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Gta6SaudiLauncher.Core;
using Gta6SaudiLauncher.Infrastructure;
using Gta6SaudiLauncher.Modules;

namespace Gta6SaudiLauncher.ViewModels;

/// <summary>Shell view model: module registry, selected tab and the update button in the sidebar.</summary>
public sealed class ShellViewModel : ObservableObject
{
    public const string LocalizationModuleId = "localization";

    private ModuleDescriptor _selectedModule;
    private string _updateStatusText = "اضغط «التحقق من التحديث» للتحقق من وجود إصدار أحدث.";
    private bool _isCheckingUpdate;

    public LocalizationViewModel Localization { get; }
    public ObservableCollection<ModuleDescriptor> Modules { get; }
    public AsyncRelayCommand CheckUpdateCommand { get; }

    public string VersionLabel => UpdateService.CurrentVersionLabel;
    public string VersionText => $"الإصدار {UpdateService.CurrentVersionLabel}";

    public event Action<string, ToastKind>? ToastRequested;

    public ShellViewModel()
    {
        Localization = new LocalizationViewModel();
        Localization.ToastRequested += (message, kind) => ToastRequested?.Invoke(message, kind);

        Modules = new ObservableCollection<ModuleDescriptor>(BuildModules(Localization));
        _selectedModule = Modules.First(m => m.Id == LocalizationModuleId);

        CheckUpdateCommand = new AsyncRelayCommand(CheckUpdateAsync, () => !IsCheckingUpdate && !Localization.IsBusy);
        Localization.BusyChanged += _ => CheckUpdateCommand.RaiseCanExecuteChanged();
    }

    private static IEnumerable<ModuleDescriptor> BuildModules(LocalizationViewModel localization)
    {
        yield return new ModuleDescriptor("home", "الرئيسية", "\uE80F", true, new PlaceholderViewModel(
            "الرئيسية", "لوحة البداية ونظرة عامة على اللانشر", "\uE80F", "قسم الرئيسية",
            "لوحة بداية تجمع حالة اللانشر وآخر التحديثات واختصارات سريعة لكل ما تحتاجه — تُضاف هنا لاحقاً."));

        yield return new ModuleDescriptor(LocalizationModuleId, "التعريب", "\uE774", false, localization);

        yield return new ModuleDescriptor("library", "المكتبة", "\uE8F1", true, new PlaceholderViewModel(
            "المكتبة", "إدارة الألعاب والمحتوى والإضافات", "\uE8F1", "قسم المكتبة",
            "مكان مخصص لكل ما تضيفه للانشر لاحقاً: ألعاب، حزم، إضافات، ومحتوى — مع عرض منظم وبحث سريع."));

        yield return new ModuleDescriptor("tools", "الأدوات", "\uE90F", true, new PlaceholderViewModel(
            "الأدوات", "أدوات مساعدة إضافية للعبة والترجمة", "\uE90F", "قسم الأدوات",
            "أدوات إضافية تُبنى هنا: مساعدات للعبة، أدوات ترجمة، وسكربتات سريعة — كل أداة ببطاقتها الخاصة."));

        yield return new ModuleDescriptor("downloads", "التنزيلات", "\uE896", true, new PlaceholderViewModel(
            "التنزيلات", "إدارة التنزيلات والتحديثات", "\uE896", "قسم التنزيلات",
            "متابعة التنزيلات والتحديثات والملفات المحمّلة مع حالة كل عملية وتقدّمها."));

        yield return new ModuleDescriptor("settings", "الإعدادات", "\uE713", true, new PlaceholderViewModel(
            "الإعدادات", "إعدادات اللانشر والمظهر والمزايا", "\uE713", "قسم الإعدادات",
            "إعدادات عامة للانشر: المظهر، اللغة، المزايا المفعّلة، والنسخ الاحتياطي للإعدادات."));
    }

    public ModuleDescriptor SelectedModule
    {
        get => _selectedModule;
        set
        {
            if (value != null) SetProperty(ref _selectedModule, value);
        }
    }

    public void SelectModule(string id)
    {
        var module = Modules.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        if (module != null) SelectedModule = module;
    }

    public string UpdateStatusText
    {
        get => _updateStatusText;
        private set => SetProperty(ref _updateStatusText, value);
    }

    public bool IsCheckingUpdate
    {
        get => _isCheckingUpdate;
        private set
        {
            if (SetProperty(ref _isCheckingUpdate, value)) CheckUpdateCommand.RaiseCanExecuteChanged();
        }
    }

    // ===== Update =====

    public async Task AutoCheckUpdateAsync()
    {
        if (Localization.IsBusy || !UpdateService.TryParseRepo(UpdateService.DefaultRepoUrl, out _, out _)) return;
        try
        {
            var info = await UpdateService.CheckForUpdateAsync(
                UpdateService.DefaultRepoUrl, UpdateService.CurrentVersion, UpdateService.EffectiveToken(Localization.Config.GithubToken));
            if (info.Failed || Localization.IsBusy) return;
            if (!info.Available)
            {
                Localization.AddLog(LogKind.Info, $"أنت على أحدث إصدار ({UpdateService.CurrentVersionLabel}).");
                return;
            }
            if (string.IsNullOrEmpty(info.DownloadUrl))
            {
                Localization.AddLog(LogKind.Warn, $"فحص تلقائي: الإصدار {info.Tag} بدون ملف تحديث منشور.");
                return;
            }
            Localization.AddLog(LogKind.Info, $"يوجد إصدار جديد {info.Tag} — جارٍ تنزيل التحديث وتثبيته.");
            Toast($"يوجد تحديث جديد: {info.Tag}", ToastKind.Info);
            await ApplyUpdateAsync(info);
        }
        catch
        {
            // startup check stays silent when offline
        }
    }

    private async Task CheckUpdateAsync()
    {
        if (Localization.IsBusy) return;
        IsCheckingUpdate = true;
        UpdateStatusText = "جارٍ التحقق من التحديث ...";
        Localization.BeginExternalBusy("جارٍ التحقق من التحديث...");
        UpdateInfo info;
        try
        {
            string token = UpdateService.EffectiveToken(Localization.Config.GithubToken);
            info = await Task.Run(() => UpdateService.CheckForUpdateAsync(UpdateService.DefaultRepoUrl, UpdateService.CurrentVersion, token));
        }
        catch (Exception ex)
        {
            Localization.EndExternalBusy();
            IsCheckingUpdate = false;
            UpdateStatusText = "تعذر التحقق من التحديث.";
            Localization.AddLog(LogKind.Error, $"تعذر التحقق من التحديث: {ex.Message}");
            Toast("تعذر التحقق من التحديث", ToastKind.Error);
            return;
        }
        Localization.EndExternalBusy();
        IsCheckingUpdate = false;

        if (info.Failed)
        {
            UpdateStatusText = info.Error ?? "تعذر التحقق من التحديث.";
            Localization.AddLog(LogKind.Error, info.Error ?? "تعذر التحقق من التحديث.");
            Toast("تعذر التحقق من التحديث", ToastKind.Error);
            return;
        }
        if (!info.Available)
        {
            UpdateStatusText = $"أنت على أحدث إصدار ({UpdateService.CurrentVersionLabel}).";
            Localization.AddLog(LogKind.Success, $"التحقق من التحديث: أنت على أحدث إصدار ({UpdateService.CurrentVersionLabel}).");
            Toast("أنت على أحدث إصدار");
            return;
        }
        if (string.IsNullOrEmpty(info.DownloadUrl))
        {
            UpdateStatusText = $"يوجد إصدار أحدث ({info.Tag}) لكن ما فيه ملف تنزيل منشور.";
            Localization.AddLog(LogKind.Warn, $"إصدار أحدث {info.Tag} بدون ملف تحديث منشور.");
            Toast("الإصدار الأحدث بدون ملف تحميل", ToastKind.Warn);
            return;
        }
        UpdateStatusText = $"يوجد إصدار جديد: {info.Tag} — جارٍ تنزيل {info.AssetName} ...";
        Localization.AddLog(LogKind.Info, $"يوجد إصدار جديد {info.Tag} — جارٍ تنزيل {info.AssetName}...");
        Toast($"يوجد تحديث جديد: {info.Tag}", ToastKind.Info);
        await ApplyUpdateAsync(info);
    }

    private async Task ApplyUpdateAsync(UpdateInfo info)
    {
        if (Localization.IsBusy || string.IsNullOrEmpty(info.DownloadUrl)) return;
        IsCheckingUpdate = true;
        Localization.BeginExternalBusy($"جارٍ تنزيل التحديث {info.Tag}...");
        try
        {
            var progress = new Progress<double>(p =>
            {
                string text = $"جارٍ تنزيل التحديث {info.Tag}: {p * 100:F0}٪";
                Localization.BusyText = text;
                UpdateStatusText = text;
            });
            string token = UpdateService.EffectiveToken(Localization.Config.GithubToken);
            string downloaded = await Task.Run(() => UpdateService.DownloadUpdateAsync(info, token, progress));
            string newExe = UpdateService.ResolveExecutable(downloaded);
            UpdateStatusText = $"تم تنزيل {info.Tag} — جارٍ إعادة التشغيل وتثبيت التحديث...";
            Localization.AddLog(LogKind.Success, $"تم تنزيل التحديث {info.Tag}. سيُعاد تشغيل البرنامج بعد الإغلاق.");
            UpdateService.LaunchInstallerAndExit(newExe);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText = "فشل التحديث.";
            Localization.AddLog(LogKind.Error, $"فشل التحديث: {ex.Message}");
            Toast("فشل التحديث — راجع السجل", ToastKind.Error);
            Localization.EndExternalBusy();
            IsCheckingUpdate = false;
        }
    }

    private void Toast(string message, ToastKind kind = ToastKind.Success) =>
        ToastRequested?.Invoke(message, kind);
}
