using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using DaleelHub.Core;
using DaleelHub.Infrastructure;
using Microsoft.Win32;

namespace DaleelHub.ViewModels;

/// <summary>
/// Singleton view model for the localization tab. Owns settings, the operation log, busy state and all
/// long-running localization operations so state survives switching tabs.
/// </summary>
public sealed class LocalizationViewModel : ObservableObject
{
    private bool _isBusy;
    private string _busyText = "";
    private int _fontIndex;
    private string _footerText = "";
    private Brush _footerDot = Brushes.Gray;
    private string _footerToolTip = "";

    public Settings Config { get; }
    public ObservableCollection<LogEntry> Log { get; } = new();
    public IReadOnlyList<string> FontLabels { get; }

    public RelayCommand LaunchArabicCommand { get; }
    public RelayCommand LaunchPlainCommand { get; }
    public RelayCommand TranslationFolderCommand { get; }
    public RelayCommand ModsFolderCommand { get; }
    public RelayCommand VodkaLauncherCommand { get; }
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand SelectVodkaCommand { get; }
    public RelayCommand SelectSuspectCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }
    public AsyncRelayCommand RebuildCommand { get; }
    public AsyncRelayCommand ImportCommand { get; }

    public event Action<string, ToastKind>? ToastRequested;
    public event Action<string, string, DialogKind>? DialogRequested;
    public event Action<string>? FontPreviewRequested;
    public event Action<bool>? BusyChanged;
    public event Action? DashboardChanged;

    public LocalizationViewModel()
    {
        Config = SettingsStore.Current;

        LocalizationCore.AutoDetect(Config, out bool gameFound, out bool vodkaFound, out bool suspectFound);

        FontLabels = LocalizationCore.Fonts.Select(f => f.Label).ToList();
        int fontIndex = Array.FindIndex(LocalizationCore.Fonts, f => f.Key == Config.Font);
        _fontIndex = Math.Max(0, fontIndex);

        AddLog(gameFound ? LogKind.Success : LogKind.Warn,
            gameFound ? $"تم العثور على اللعبة: {Config.GameDir}" : "لم يتم العثور على مجلد اللعبة تلقائياً — حدده يدوياً.");
        AddLog(vodkaFound ? LogKind.Success : LogKind.Warn,
            vodkaFound ? $"تم العثور على VODKA: {Config.VodkaDir}" : "لم يتم العثور على VODKA تلقائياً — إن كنت تستخدم Suspect اختره من الإعدادات.");
        if (suspectFound)
            AddLog(LogKind.Success, $"تم العثور على Suspect: {Config.SuspectDir}");
        AddLog(LogKind.Info, "جاهز. هذا الإصدار يثبّت تعريب عربي فصيح كامل (تغطية ~100٪ من نصوص اللعبة).");
        AddLog(LogKind.Info, "يدعم التشغيل عبر VODKA أو Suspect — اختر اللانشر من بطاقة إعدادات التشغيل.");

        InstallCommand = new AsyncRelayCommand(InstallAsync, () => !IsBusy);
        RebuildCommand = new AsyncRelayCommand(RebuildAsync, () => !IsBusy);
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy);
        LaunchArabicCommand = new RelayCommand(() => Launch(true), () => !IsBusy);
        LaunchPlainCommand = new RelayCommand(() => Launch(false), () => !IsBusy);
        TranslationFolderCommand = new RelayCommand(OpenTranslationFolder, () => !IsBusy);
        ModsFolderCommand = new RelayCommand(OpenModsFolder, () => !IsBusy);
        VodkaLauncherCommand = new RelayCommand(OpenVodkaLauncher, () => !IsBusy);
        ClearLogCommand = new RelayCommand(ClearLog);
        SelectVodkaCommand = new RelayCommand(() => SelectLauncher("vodka"));
        SelectSuspectCommand = new RelayCommand(() => SelectLauncher("suspect"));

        RefreshDashboard();
    }

    // ===== Bindable state =====

    public bool IsBusy => _isBusy;
    public bool IsNotBusy => !_isBusy;

    public string BusyText
    {
        get => _busyText;
        set => SetProperty(ref _busyText, value);
    }

    public string FooterText
    {
        get => _footerText;
        private set => SetProperty(ref _footerText, value);
    }

    public Brush FooterDot
    {
        get => _footerDot;
        private set => SetProperty(ref _footerDot, value);
    }

    public string FooterToolTip
    {
        get => _footerToolTip;
        private set => SetProperty(ref _footerToolTip, value);
    }

    public string Launcher => string.Equals(Config.Launcher, "suspect", StringComparison.OrdinalIgnoreCase) ? "suspect" : "vodka";
    public bool IsVodka => Launcher == "vodka";
    public bool IsSuspect => Launcher == "suspect";
    public string ActiveLauncherName => IsSuspect ? "Suspect" : "VODKA";
    public string ActiveLauncherDir => IsSuspect ? Config.SuspectDir : Config.VodkaDir;
    public string ActiveModsDir => Path.Combine(ActiveLauncherDir, "mods");

    public int FontIndex
    {
        get => _fontIndex;
        set
        {
            if (value < 0 || value >= LocalizationCore.Fonts.Length) return;
            if (!SetProperty(ref _fontIndex, value)) return;
            Config.Font = CurrentFontKey;
            SaveSettingsQuiet();
            FontPreviewRequested?.Invoke(CurrentFontKey);
        }
    }

    public string CurrentFontKey =>
        _fontIndex >= 0 && _fontIndex < LocalizationCore.Fonts.Length
            ? LocalizationCore.Fonts[_fontIndex].Key
            : "ibm_plex";

    public bool Enabled
    {
        get => Config.Enabled;
        set
        {
            if (Config.Enabled == value) return;
            Config.Enabled = value;
            OnPropertyChanged();
            SaveSettingsQuiet();
            RefreshDashboard();
        }
    }

    public bool SubtitlesOnly
    {
        get => Config.SubtitlesOnly;
        set
        {
            if (Config.SubtitlesOnly == value) return;
            Config.SubtitlesOnly = value;
            OnPropertyChanged();
            SaveSettingsQuiet();
            RefreshDashboard();
        }
    }

    public string GameDir
    {
        get => Config.GameDir;
        set
        {
            string cleaned = (value ?? "").Trim();
            if (Config.GameDir == cleaned) return;
            Config.GameDir = cleaned;
            OnPropertyChanged();
            SaveSettingsQuiet();
            RefreshDashboard();
        }
    }

    public string VodkaDir
    {
        get => Config.VodkaDir;
        set
        {
            string cleaned = (value ?? "").Trim();
            if (Config.VodkaDir == cleaned) return;
            Config.VodkaDir = cleaned;
            OnPropertyChanged();
            SaveSettingsQuiet();
            RefreshDashboard();
        }
    }

    public string SuspectDir
    {
        get => Config.SuspectDir;
        set
        {
            string cleaned = (value ?? "").Trim();
            if (Config.SuspectDir == cleaned) return;
            Config.SuspectDir = cleaned;
            OnPropertyChanged();
            SaveSettingsQuiet();
            RefreshDashboard();
        }
    }

    // ===== Settings =====

    private void SelectLauncher(string launcher)
    {
        if (IsBusy) return;
        if (Launcher == launcher) return;
        Config.Launcher = launcher;
        SaveSettingsQuiet();
        OnPropertyChanged(nameof(Launcher));
        OnPropertyChanged(nameof(IsVodka));
        OnPropertyChanged(nameof(IsSuspect));
        OnPropertyChanged(nameof(ActiveLauncherName));
        OnPropertyChanged(nameof(ActiveLauncherDir));
        OnPropertyChanged(nameof(ActiveModsDir));
        RefreshDashboard();
        AddLog(LogKind.Info, launcher == "suspect"
            ? "تم اختيار لانشر Suspect — التثبيت والتشغيل سيتم عبره."
            : "تم اختيار لانشر VODKA — التثبيت والتشغيل سيتم عبره.");
    }

    private void SaveSettingsQuiet()
    {
        try
        {
            LocalizationCore.SaveSettings(Config);
        }
        catch (Exception e)
        {
            AddLog(LogKind.Error, $"تعذر حفظ الإعدادات: {e.Message}");
        }
    }

    // ===== Busy state =====

    private void SetBusy(bool busy, string text)
    {
        bool changed = _isBusy != busy;
        _isBusy = busy;
        if (busy) BusyText = string.IsNullOrEmpty(text) ? "جارٍ التنفيذ..." : text;
        if (changed)
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(IsNotBusy));
            BusyChanged?.Invoke(busy);
        }
        RaiseCommands();
    }

    public void BeginExternalBusy(string text) => SetBusy(true, text);

    public void EndExternalBusy() => SetBusy(false, "");

    private void RaiseCommands()
    {
        InstallCommand.RaiseCanExecuteChanged();
        RebuildCommand.RaiseCanExecuteChanged();
        ImportCommand.RaiseCanExecuteChanged();
        LaunchArabicCommand.RaiseCanExecuteChanged();
        LaunchPlainCommand.RaiseCanExecuteChanged();
        TranslationFolderCommand.RaiseCanExecuteChanged();
        ModsFolderCommand.RaiseCanExecuteChanged();
        VodkaLauncherCommand.RaiseCanExecuteChanged();
    }

    // ===== Log + toast + dialog =====

    private static LogKind KindFor(string msg)
    {
        if (msg.StartsWith("خطأ") || msg.StartsWith("فشل")) return LogKind.Error;
        if (msg.StartsWith("لم ") || msg.StartsWith("ما ") || msg.Contains("غير صحيح") || msg.Contains("غير موجودة")) return LogKind.Warn;
        if (msg.StartsWith("تم العثور") || msg.StartsWith("تم تثبيت") || msg.StartsWith("تم بناء") ||
            msg.StartsWith("تم استيراد") || msg.StartsWith("تم فتح") || msg.StartsWith("تم تشغيل")) return LogKind.Success;
        if (msg.StartsWith("مصدر الحزمة")) return LogKind.File;
        if (msg.StartsWith("الخط:")) return LogKind.Install;
        if (msg.StartsWith("تشغيل اللعبة")) return LogKind.Launch;
        return LogKind.Info;
    }

    public void AddLog(LogKind kind, string message)
    {
        Log.Insert(0, new LogEntry(kind, DateTime.Now, message));
        while (Log.Count > 200) Log.RemoveAt(Log.Count - 1);
    }

    private void ClearLog()
    {
        Log.Clear();
        Toast("تم مسح السجل", ToastKind.Info);
    }

    private void Toast(string message, ToastKind kind = ToastKind.Success) =>
        ToastRequested?.Invoke(message, kind);

    private void Dialog(string title, string message, DialogKind kind = DialogKind.Warn) =>
        DialogRequested?.Invoke(title, message, kind);

    // ===== Dashboard / footer =====

    private static Brush Res(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    public void RefreshDashboard()
    {
        var st = LocalizationCore.GetStatus(Config);

        bool suspect = IsSuspect;
        string launcherName = suspect ? "Suspect" : "VODKA";
        bool launcherReady = suspect ? st.SuspectReady : st.VodkaReady;

        string footer;
        Brush dot;
        if (!st.GameReady && !launcherReady)
        {
            footer = "المسارات غير مكتملة — حدد مجلد اللعبة و VODKA أو Suspect";
            dot = Res("Warn");
        }
        else if (!st.GameReady)
        {
            footer = "مجلد اللعبة غير صحيح — لازم يحتوي game_scarlett_master.exe";
            dot = Res("Danger");
        }
        else if (!launcherReady)
        {
            footer = suspect
                ? "مجلد Suspect غير صحيح — لازم يحتوي versions\\v*\\suspect-classic.exe"
                : "مجلد VODKA غير صحيح — لازم يحتوي vodka.exe";
            dot = Res("Danger");
        }
        else if (!st.Installed)
        {
            footer = $"جاهز للتثبيت — لم يُثبَّت التعريب في {launcherName} بعد";
            dot = Res("Gold");
        }
        else if (!Config.Enabled)
        {
            footer = "التعريب مثبّت لكنه متوقف من الإعدادات";
            dot = Res("Warn");
        }
        else
        {
            footer = $"التعريب مثبّت ومفعّل — جاهز للتشغيل عبر {launcherName}";
            dot = Res("Emerald");
        }

        FooterText = footer;
        FooterDot = dot;
        FooterToolTip =
            $"اللعبة: {(Config.GameDir.Length > 0 ? Config.GameDir : "غير محددة")}\n" +
            $"VODKA: {(Config.VodkaDir.Length > 0 ? Config.VodkaDir : "غير محددة")}\n" +
            $"Suspect: {(Config.SuspectDir.Length > 0 ? Config.SuspectDir : "غير محدد")}";
        DashboardChanged?.Invoke();
    }

    // ===== Operations =====

    private bool ValidatePathsOrWarn()
    {
        string err = LocalizationCore.Validate(Config);
        if (err.Length == 0) return true;
        AddLog(LogKind.Warn, err);
        Toast("أكمل المسارات أولاً", ToastKind.Warn);
        Dialog("تنبيه", err, DialogKind.Warn);
        return false;
    }

    private async Task InstallAsync()
    {
        if (IsBusy) return;
        SaveSettingsQuiet();
        if (!ValidatePathsOrWarn()) return;

        string fontKey = CurrentFontKey;
        bool enabled = Config.Enabled;
        bool subs = Config.SubtitlesOnly;
        string modsDir = ActiveModsDir;
        string launcherName = ActiveLauncherName;

        SetBusy(true, "جارٍ التثبيت...");
        try
        {
            var logs = await Task.Run(() =>
            {
                var l = new List<string>();
                var pack = LocalizationCore.TryLoadPackBytes(out string src);
                if (pack == null) throw new Exception("لم أجد حزمة الترجمة ar_strings_packed.bin. ضعها بجانب البرنامج أو داخل مجلد Assets.");
                l.Add($"مصدر الحزمة: {src}");
                LocalizationCore.InstallCore(modsDir, fontKey, enabled, subs, pack, m => l.Add(m), launcherName);
                return l;
            });
            foreach (var line in logs) AddLog(KindFor(line), line);
            RefreshDashboard();
            Toast($"تم تثبيت التعريب في {launcherName} بنجاح");
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"خطأ أثناء التثبيت: {ex.Message}");
            Toast("فشل التثبيت — راجع السجل", ToastKind.Error);
            Dialog("خطأ", ex.Message, DialogKind.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private void Launch(bool withArabic)
    {
        if (IsBusy) return;
        SaveSettingsQuiet();
        if (!ValidatePathsOrWarn()) return;
        string launcherName = ActiveLauncherName;
        LocalizationCore.Launch(Config, CurrentFontKey, withArabic, m => AddLog(KindFor(m), m));
        Toast(withArabic ? $"جارٍ تشغيل اللعبة مع التعريب عبر {launcherName}" : $"جارٍ تشغيل اللعبة بدون تعريب عبر {launcherName}", ToastKind.Info);
    }

    private void OpenTranslationFolder()
    {
        try
        {
            LocalizationCore.OpenTranslationFolder();
            AddLog(LogKind.File, "تم فتح مجلد الترجمة.");
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل فتح مجلد الترجمة: {ex.Message}");
            Toast("تعذر فتح المجلد", ToastKind.Error);
        }
    }

    private void OpenModsFolder()
    {
        if (string.IsNullOrWhiteSpace(ActiveLauncherDir))
        {
            AddLog(LogKind.Warn, $"حدد مجلد {ActiveLauncherName} أولاً لفتح مجلد mods.");
            Toast($"حدد مجلد {ActiveLauncherName} أولاً", ToastKind.Warn);
            return;
        }
        try
        {
            LocalizationCore.OpenModsFolder(ActiveLauncherDir);
            AddLog(LogKind.File, $"تم فتح مجلد mods: {Path.Combine(ActiveLauncherDir, "mods")}");
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل فتح مجلد mods: {ex.Message}");
            Toast("تعذر فتح المجلد", ToastKind.Error);
        }
    }

    private void OpenVodkaLauncher()
    {
        SaveSettingsQuiet();
        string vodka = Config.VodkaDir;
        if (string.IsNullOrWhiteSpace(vodka) || !File.Exists(Path.Combine(vodka, "vodka.exe")))
        {
            const string msg = "مسار VODKA غير صحيح: لازم يكون فيه vodka.exe";
            AddLog(LogKind.Warn, msg);
            Toast("مسار VODKA غير صحيح", ToastKind.Warn);
            Dialog("تنبيه", msg, DialogKind.Warn);
            return;
        }
        string? problem = LocalizationCore.OpenVodkaLauncher(vodka, m => AddLog(KindFor(m), m));
        if (problem != null)
        {
            AddLog(LogKind.Warn, problem);
            Toast("لانشر VODKA غير موجود", ToastKind.Warn);
            Dialog("تنبيه", problem, DialogKind.Warn);
        }
    }

    private async Task RebuildAsync()
    {
        if (IsBusy) return;
        if (!LocalizationCore.TranslationDirExists)
        {
            const string msg = "ما لقيت مجلد Translation بجانب البرنامج.\nحط مجلد Translation (اللي فيه ملفات tsv) جنب exe ثم جرّب مرة ثانية.";
            AddLog(LogKind.Warn, msg.Replace("\n", " "));
            Toast("مجلد Translation غير موجود", ToastKind.Warn);
            Dialog("تنبيه", msg, DialogKind.Warn);
            return;
        }

        SetBusy(true, "جارٍ إعادة بناء الحزمة...");
        try
        {
            var logs = await Task.Run(() =>
            {
                var l = new List<string>();
                LocalizationCore.RebuildPackFromTranslation(m => l.Add(m));
                return l;
            });
            foreach (var line in logs) AddLog(KindFor(line), line);
            RefreshDashboard();
            bool built = logs.Any(x => x.StartsWith("تم بناء"));
            Toast(built ? "تم تحديث الحزمة بنجاح" : "لم يتم تحديث الحزمة", built ? ToastKind.Success : ToastKind.Warn);
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل بناء الحزمة: {ex.Message}");
            Toast("فشل بناء الحزمة — راجع السجل", ToastKind.Error);
            Dialog("خطأ", ex.Message, DialogKind.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private async Task ImportAsync()
    {
        if (IsBusy) return;
        var dlg = new OpenFileDialog
        {
            Filter = "ملفات ترجمة (*.tsv;*.txt)|*.tsv;*.txt|كل الملفات (*.*)|*.*",
            Title = "اختر ملف ترجمة معدل",
            Multiselect = true,
        };
        if (dlg.ShowDialog(Application.Current?.MainWindow) != true) return;

        string[] files = dlg.FileNames;
        SetBusy(true, "جارٍ استيراد التعديلات...");
        try
        {
            var logs = await Task.Run(() =>
            {
                var l = new List<string>();
                LocalizationCore.ImportFiles(files, m => l.Add(m));
                return l;
            });
            foreach (var line in logs) AddLog(KindFor(line), line);
            RefreshDashboard();
            bool imported = logs.Any(x => x.StartsWith("تم استيراد"));
            Toast(imported ? "تم استيراد التعديلات بنجاح" : "لم يتم العثور على تعديلات صالحة", imported ? ToastKind.Success : ToastKind.Warn);
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل الاستيراد: {ex.Message}");
            Toast("فشل الاستيراد — راجع السجل", ToastKind.Error);
            Dialog("خطأ", ex.Message, DialogKind.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }
}
