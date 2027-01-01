using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Gta6SaudiLauncher.Core;
using Microsoft.Win32;

namespace Gta6SaudiLauncher;

public partial class MainWindow : Window
{
    private readonly Settings _cfg = new();
    private readonly ObservableCollection<LogEntry> _log = new();
    private readonly DispatcherTimer _toastTimer = new();
    private bool _initializing = true;
    private bool _busy;
    private bool _pathsExpanded;
    private bool _pendingExpandPaths;
    private double _progressRatio;
    private int _toastVersion;

    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    private static readonly CubicEase EaseIn = new() { EasingMode = EasingMode.EaseIn };

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;
        _toastTimer.Tick += ToastTimer_Tick;

        // Fit the fixed-size window to smaller displays / DPI scaling.
        var work = SystemParameters.WorkArea;
        Width = Math.Min(580, Math.Max(480, work.Width));
        Height = Math.Min(1020, Math.Max(640, work.Height));
        // Dev screenshot hook: force a shorter window to verify scroll/clipping behaviour.
        if (int.TryParse(Environment.GetEnvironmentVariable("GTA6_HEIGHT"), out int forcedHeight))
            Height = Math.Min(Height, Math.Max(420, forcedHeight));

        var loaded = LocalizationCore.LoadSettings();
        _cfg.GameDir = loaded.GameDir;
        _cfg.VodkaDir = loaded.VodkaDir;
        _cfg.Font = loaded.Font;
        _cfg.Enabled = loaded.Enabled;
        _cfg.SubtitlesOnly = loaded.SubtitlesOnly;
        _cfg.GithubRepoUrl = loaded.GithubRepoUrl;
        _cfg.GithubToken = loaded.GithubToken;

        LocalizationCore.AutoDetect(_cfg, out bool gameFound, out bool vodkaFound);

        FontCombo.ItemsSource = LocalizationCore.Fonts.Select(f => f.Label).ToList();
        int fontIndex = Array.FindIndex(LocalizationCore.Fonts, f => f.Key == _cfg.Font);
        FontCombo.SelectedIndex = Math.Max(0, fontIndex);
        ApplyFontPreview();
        EnabledToggle.IsChecked = _cfg.Enabled;
        SubsToggle.IsChecked = _cfg.SubtitlesOnly;
        GameBox.Text = _cfg.GameDir;
        VodkaBox.Text = _cfg.VodkaDir;
        GithubUrlBox.Text = _cfg.GithubRepoUrl;
        GithubTokenBox.Password = _cfg.GithubToken;
        UpdateVersionText.Text = $"الإصدار الحالي: {UpdateService.CurrentVersionLabel}";

        _pendingExpandPaths = !gameFound || !vodkaFound ||
                             string.IsNullOrEmpty(_cfg.GameDir) || string.IsNullOrEmpty(_cfg.VodkaDir);

        AddLog(gameFound ? LogKind.Success : LogKind.Warn,
            gameFound ? $"تم العثور على اللعبة: {_cfg.GameDir}" : "لم يتم العثور على مجلد اللعبة تلقائياً — حدده يدوياً.");
        AddLog(vodkaFound ? LogKind.Success : LogKind.Warn,
            vodkaFound ? $"تم العثور على VODKA: {_cfg.VodkaDir}" : "لم يتم العثور على VODKA تلقائياً — حدده يدوياً.");
        AddLog(LogKind.Info, "جاهز. هذا الإصدار يثبّت تعريب عربي فصيح كامل (تغطية ~100٪ من نصوص اللعبة).");
        AddLog(LogKind.Info, "ملفات الترجمة الواضحة موجودة في مجلد Translation بجانب البرنامج — عدّل اللي تبيه ثم اضغط «إعادة بناء الحزمة» أو «استيراد تعديل».");

        RefreshDashboard(animate: false);
        _initializing = false;
    }

    // ===== Window chrome =====

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PlayEntrance();
        if (_pendingExpandPaths)
        {
            _pendingExpandPaths = false;
            SetPathsExpanded(true, animate: true);
        }
        _ = AutoCheckUpdateAsync();
    }

    private async Task AutoCheckUpdateAsync()
    {
        string url = _cfg.GithubRepoUrl;
        if (_busy || !UpdateService.TryParseRepo(url, out string owner, out string repo)) return;
        try
        {
            var info = await UpdateService.CheckForUpdateAsync(url, UpdateService.CurrentVersion, _cfg.GithubToken);
            if (info.Failed || _busy) return;
            if (!info.Available)
            {
                UpdateStatusText.Foreground = Res("Emerald");
                UpdateStatusText.Text = $"أنت على أحدث إصدار ({UpdateService.CurrentVersionLabel}). آخر إصدار على GitHub: {info.Tag}.";
                return;
            }
            if (string.IsNullOrEmpty(info.DownloadUrl))
            {
                UpdateStatusText.Foreground = Res("Warn");
                UpdateStatusText.Text = $"يوجد إصدار أحدث ({info.Tag}) لكن ما فيه ملف تنزيل (.exe أو .zip) في الإصدار.";
                AddLog(LogKind.Warn, $"فحص تلقائي: الإصدار {info.Tag} بدون ملف تحديث منشور.");
                return;
            }
            UpdateStatusText.Foreground = Res("GoldBright");
            UpdateStatusText.Text = $"يوجد إصدار جديد: {info.Tag} — اضغط «التحقق من التحديث» للتنزيل والتثبيت.";
            AddLog(LogKind.Info, $"فحص تلقائي من {owner}/{repo}: يوجد إصدار جديد {info.Tag}.");
            ShowToast($"يوجد تحديث جديد: {info.Tag}", ToastKind.Info);
        }
        catch
        {
            // startup check stays silent when offline
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void PlayEntrance()
    {
        FrameworkElement[] targets = { CardDashboard, CardSettings, ActionsPanel, CardLog };
        for (int i = 0; i < targets.Length; i++)
        {
            var el = targets[i];
            var delay = TimeSpan.FromMilliseconds(55 * i);
            var shift = new TranslateTransform(0, 14);
            el.RenderTransform = shift;
            el.Opacity = 0;

            el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380))
            {
                BeginTime = delay,
                EasingFunction = EaseOut,
            });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(440))
            {
                BeginTime = delay,
                EasingFunction = EaseOut,
            });
        }
    }

    // ===== Settings =====

    private string SelectedFontKey()
    {
        int i = FontCombo.SelectedIndex;
        if (i < 0 || i >= LocalizationCore.Fonts.Length) return "ibm_plex";
        return LocalizationCore.Fonts[i].Key;
    }

    private void SaveSettings()
    {
        try
        {
            _cfg.GameDir = GameBox.Text.Trim();
            _cfg.VodkaDir = VodkaBox.Text.Trim();
            _cfg.Font = SelectedFontKey();
            _cfg.Enabled = EnabledToggle.IsChecked == true;
            _cfg.SubtitlesOnly = SubsToggle.IsChecked == true;
            _cfg.GithubRepoUrl = GithubUrlBox.Text.Trim();
            _cfg.GithubToken = GithubTokenBox.Password.Trim();
            LocalizationCore.SaveSettings(_cfg);
        }
        catch (Exception e)
        {
            AddLog(LogKind.Error, $"تعذر حفظ الإعدادات: {e.Message}");
        }
    }

    private void FontCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyFontPreview();
        if (_initializing) return;
        SaveSettings();
    }

    private void ApplyFontPreview()
    {
        string key = SelectedFontKey();
        string? family = key switch
        {
            "ibm_plex" => "pack://application:,,,/GTA6-Saudi-Arabic-Launcher;component/Assets/Fonts/#IBM Plex Sans Arabic",
            "tajawal_comfort" => "pack://application:,,,/GTA6-Saudi-Arabic-Launcher;component/Assets/Fonts/#Tajawal",
            "cairo_comfort" => "pack://application:,,,/GTA6-Saudi-Arabic-Launcher;component/Assets/Fonts/#Cairo",
            _ => null,
        };
        try
        {
            var ff = family != null ? new FontFamily(family) : (FontFamily)FindResource("AppFont");
            FontPreviewText.FontFamily = ff;
            FontPreviewSub.FontFamily = ff;
        }
        catch
        {
            // preview falls back to the app font if a family is missing
        }
        FontPreviewText.FontWeight = key is "tajawal_comfort" or "cairo_comfort" ? FontWeights.Bold : FontWeights.SemiBold;
    }

    private void GithubUrlBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        SaveSettings();
    }

    private void GithubUrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        SaveSettings();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void GithubTokenBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        SaveSettings();
    }

    private void GithubTokenBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        SaveSettings();
    }

    private void GithubTokenBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        SaveSettings();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SaveSettings();
        string url = _cfg.GithubRepoUrl;
        if (!UpdateService.TryParseRepo(url, out string owner, out string repo))
        {
            UpdateStatusText.Foreground = Res("Danger");
            UpdateStatusText.Text = "رابط GitHub غير صالح — استخدم شكل https://github.com/owner/repo";
            ShowToast("رابط GitHub غير صالح", ToastKind.Warn);
            return;
        }

        UpdateStatusText.Foreground = Res("Text2");
        UpdateStatusText.Text = $"جارٍ التحقق من {owner}/{repo} ...";
        SetBusy(true, "جارٍ التحقق من التحديث...");
        try
        {
            var info = await Task.Run(() => UpdateService.CheckForUpdateAsync(url, UpdateService.CurrentVersion, _cfg.GithubToken));
            if (info.Failed)
            {
                UpdateStatusText.Foreground = Res("Danger");
                UpdateStatusText.Text = info.Error ?? "تعذر التحقق من التحديث.";
                AddLog(LogKind.Error, info.Error ?? "تعذر التحقق من التحديث.");
                ShowToast("تعذر التحقق من التحديث", ToastKind.Error);
                return;
            }
            if (!info.Available)
            {
                UpdateStatusText.Foreground = Res("Emerald");
                UpdateStatusText.Text = $"أنت على أحدث إصدار ({UpdateService.CurrentVersionLabel}). آخر إصدار على GitHub: {info.Tag}.";
                AddLog(LogKind.Success, $"التحقق من التحديث: أنت على أحدث إصدار ({UpdateService.CurrentVersionLabel}).");
                ShowToast("أنت على أحدث إصدار");
                return;
            }
            if (string.IsNullOrEmpty(info.DownloadUrl))
            {
                UpdateStatusText.Foreground = Res("Warn");
                UpdateStatusText.Text = $"يوجد إصدار أحدث ({info.Tag}) لكن ما فيه ملف تنزيل (.exe أو .zip) في الإصدار.";
                AddLog(LogKind.Warn, $"إصدار أحدث {info.Tag} بدون ملف تحديث منشور.");
                ShowToast("الإصدار الأحدث بدون ملف تحميل", ToastKind.Warn);
                return;
            }

            UpdateStatusText.Foreground = Res("GoldBright");
            UpdateStatusText.Text = $"يوجد إصدار جديد: {info.Tag} — جارٍ تنزيل {info.AssetName} ...";
            AddLog(LogKind.Info, $"يوجد إصدار جديد {info.Tag}. جارٍ تنزيل {info.AssetName}...");
            InstallBusyText.Text = "جارٍ تنزيل التحديث...";
            var progress = new Progress<double>(p =>
            {
                UpdateStatusText.Text = $"جارٍ تنزيل التحديث {info.Tag}: {p * 100:F0}٪";
            });
            string downloaded = await Task.Run(() => UpdateService.DownloadUpdateAsync(info, _cfg.GithubToken, progress));
            string newExe = UpdateService.ResolveExecutable(downloaded);
            UpdateStatusText.Text = $"تم تنزيل {info.Tag} — جارٍ إعادة التشغيل وتثبيت التحديث...";
            AddLog(LogKind.Success, $"تم تنزيل التحديث {info.Tag}. سيُعاد تشغيل البرنامج بعد الإغلاق.");
            UpdateService.LaunchInstallerAndExit(newExe);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Foreground = Res("Danger");
            UpdateStatusText.Text = $"فشل التحديث: {ex.Message}";
            AddLog(LogKind.Error, $"فشل التحديث: {ex.Message}");
            ShowToast("فشل التحديث — راجع السجل", ToastKind.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private void Toggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        SaveSettings();
        RefreshDashboard();
    }

    private void PathBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        OnPathsChanged();
    }

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnPathsChanged();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void OnPathsChanged()
    {
        _cfg.GameDir = GameBox.Text.Trim();
        _cfg.VodkaDir = VodkaBox.Text.Trim();
        SaveSettings();
        RefreshDashboard();
    }

    private void BrowseGame_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "المجلد اللي فيه game_scarlett_master.exe", Multiselect = false };
        if (!string.IsNullOrWhiteSpace(GameBox.Text) && Directory.Exists(GameBox.Text)) dlg.InitialDirectory = GameBox.Text;
        if (dlg.ShowDialog(this) != true) return;
        GameBox.Text = dlg.FolderName;
        OnPathsChanged();
    }

    private void BrowseVodka_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "المجلد اللي فيه vodka.exe", Multiselect = false };
        if (!string.IsNullOrWhiteSpace(VodkaBox.Text) && Directory.Exists(VodkaBox.Text)) dlg.InitialDirectory = VodkaBox.Text;
        if (dlg.ShowDialog(this) != true) return;
        VodkaBox.Text = dlg.FolderName;
        OnPathsChanged();
    }

    // ===== Paths panel =====

    private void PathsBtn_Click(object sender, RoutedEventArgs e) => SetPathsExpanded(!_pathsExpanded, animate: true);

    private void SetPathsExpanded(bool expanded, bool animate)
    {
        _pathsExpanded = expanded;
        PathsBtnLabel.Text = expanded ? "إخفاء المسارات" : "إظهار المسارات";

        var chevronFrom = PathsChevron.Angle;
        var chevronTo = expanded ? 180 : 0;
        if (animate)
        {
            PathsChevron.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(chevronFrom, chevronTo, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = EaseOut,
            });
        }
        else
        {
            PathsChevron.BeginAnimation(RotateTransform.AngleProperty, null);
            PathsChevron.Angle = chevronTo;
        }

        PathsClip.BeginAnimation(HeightProperty, null);

        if (expanded)
        {
            PathsCard.Visibility = Visibility.Visible;
            double width = PathsClip.ActualWidth > 0 ? PathsClip.ActualWidth : 480;
            PathsCard.Measure(new Size(width, double.PositiveInfinity));
            double target = PathsCard.DesiredSize.Height;
            if (target <= 0) target = 132;
            if (!animate || !IsLoaded || PathsClip.ActualHeight >= target - 0.5)
            {
                PathsClip.Height = double.NaN;
                return;
            }
            PathsClip.Height = double.NaN;
            PathsCard.Measure(new Size(width, double.PositiveInfinity));
            target = PathsCard.DesiredSize.Height;
            var grow = new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut };
            grow.Completed += (_, _) =>
            {
                if (_pathsExpanded)
                {
                    PathsClip.BeginAnimation(HeightProperty, null);
                    PathsClip.Height = double.NaN;
                }
            };
            PathsClip.Height = 0;
            PathsClip.BeginAnimation(HeightProperty, grow);
            PathsClip.Opacity = 0;
            PathsClip.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = EaseOut });
        }
        else
        {
            double current = PathsClip.ActualHeight;
            if (!animate || current <= 0.5)
            {
                PathsClip.Height = 0;
                PathsClip.Opacity = 1;
                PathsCard.Visibility = Visibility.Collapsed;
                return;
            }
            var shrink = new DoubleAnimation(current, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseIn };
            shrink.Completed += (_, _) =>
            {
                if (_pathsExpanded) return;
                PathsClip.BeginAnimation(HeightProperty, null);
                PathsClip.Height = 0;
                PathsCard.Visibility = Visibility.Collapsed;
                PathsClip.Opacity = 1;
            };
            PathsClip.BeginAnimation(HeightProperty, shrink);
        }
    }

    // ===== Dashboard =====

    private Brush Res(string key) => (Brush)FindResource(key);

    private void RefreshDashboard(bool animate = true)
    {
        var st = LocalizationCore.GetStatus(_cfg);

        // installed chip
        if (st.Installed)
        {
            InstalledChip.Background = Res("EmeraldSoft");
            InstalledDot.Fill = Res("Emerald");
            InstalledText.Foreground = Res("Emerald");
            InstalledText.Text = "مثبّت";
        }
        else
        {
            InstalledChip.Background = Res("WarnSoft");
            InstalledDot.Fill = Res("Warn");
            InstalledText.Foreground = Res("Warn");
            InstalledText.Text = "غير مثبّت";
        }

        // enabled chip
        if (_cfg.Enabled)
        {
            EnabledChip.Background = Res("GoldSoft");
            EnabledDot.Fill = Res("Gold");
            EnabledText.Foreground = Res("GoldBright");
            EnabledText.Text = "التعريب مفعّل";
        }
        else
        {
            EnabledChip.Background = Res("CardHi");
            EnabledDot.Fill = Res("Text3");
            EnabledText.Foreground = Res("Text2");
            EnabledText.Text = "التعريب متوقف";
        }

        // source chip
        bool hasPack = st.Pack != null;
        SourceText.Text = hasPack ? $"المصدر: {st.PackSource}" : "الحزمة غير موجودة";
        SourceText.Foreground = hasPack ? Res("Text2") : Res("Danger");
        SourceChip.Background = hasPack ? Res("CardHi") : Res("DangerSoft");

        // coverage
        CoverageValue.Text = string.Format(CultureInfo.InvariantCulture, "{0:F2}٪", st.CoveragePercent);
        CoverageValue.Foreground = hasPack ? Res("Text1") : Res("Text3");
        CoverageDetail.Text = hasPack
            ? $"{st.PackCount.ToString("N0", CultureInfo.InvariantCulture)} من {LocalizationCore.ExpectedStringCount.ToString("N0", CultureInfo.InvariantCulture)} نص"
            : "لا توجد حزمة ترجمة صالحة";
        AnimateProgress(hasPack ? st.PackCount / (double)LocalizationCore.ExpectedStringCount : 0, animate);

        // stat tiles
        StatCount.Text = hasPack ? st.PackCount.ToString("N0", CultureInfo.InvariantCulture) : "—";
        StatSize.Text = hasPack ? string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", st.PackSizeMb) : "—";
        bool filesReady = st.GameReady && st.VodkaReady;
        StatFiles.Text = filesReady ? "جاهزة" : "ناقصة";
        StatFiles.Foreground = filesReady ? Res("Emerald") : Res("Danger");

        // footer status
        string footer;
        Brush dot;
        if (!st.GameReady && !st.VodkaReady)
        {
            footer = "المسارات غير مكتملة — افتح «المسارات» وحدد مجلد اللعبة و VODKA";
            dot = Res("Warn");
        }
        else if (!st.GameReady)
        {
            footer = "مجلد اللعبة غير صحيح — لازم يحتوي game_scarlett_master.exe";
            dot = Res("Danger");
        }
        else if (!st.VodkaReady)
        {
            footer = "مجلد VODKA غير صحيح — لازم يحتوي vodka.exe";
            dot = Res("Danger");
        }
        else if (!st.Installed)
        {
            footer = "جاهز للتثبيت — لم يُثبَّت التعريب بعد";
            dot = Res("Gold");
        }
        else if (!_cfg.Enabled)
        {
            footer = "التعريب مثبّت لكنه متوقف من الإعدادات";
            dot = Res("Warn");
        }
        else
        {
            footer = "التعريب مثبّت ومفعّل — جاهز للتشغيل";
            dot = Res("Emerald");
        }
        FooterDot.Fill = dot;
        FooterStatus.Text = footer;
        FooterStatus.ToolTip = $"اللعبة: {(_cfg.GameDir.Length > 0 ? _cfg.GameDir : "غير محددة")}\nVODKA: {(_cfg.VodkaDir.Length > 0 ? _cfg.VodkaDir : "غير محدد")}";
    }

    private void ProgressTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double w = ProgressTrack.ActualWidth * _progressRatio;
        ProgressFill.BeginAnimation(WidthProperty, null);
        ProgressFill.Width = Math.Max(0, w);
    }

    private void AnimateProgress(double ratio, bool animate)
    {
        _progressRatio = Math.Clamp(ratio, 0, 1);
        double w = ProgressTrack.ActualWidth * _progressRatio;
        if (ProgressTrack.ActualWidth <= 0) return;
        if (animate)
        {
            ProgressFill.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(560)) { EasingFunction = EaseOut });
        }
        else
        {
            ProgressFill.BeginAnimation(WidthProperty, null);
            ProgressFill.Width = w;
        }
    }

    // ===== Log + toast =====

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

    private void AddLog(LogKind kind, string message)
    {
        _log.Insert(0, new LogEntry(kind, DateTime.Now, message));
        while (_log.Count > 200) _log.RemoveAt(_log.Count - 1);
        LogCountText.Text = _log.Count.ToString(CultureInfo.InvariantCulture);
        LogEmpty.Visibility = _log.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearLogBtn_Click(object sender, RoutedEventArgs e)
    {
        _log.Clear();
        LogCountText.Text = "0";
        LogEmpty.Visibility = Visibility.Visible;
        ShowToast("تم مسح السجل", ToastKind.Info);
    }

    private enum ToastKind
    {
        Success,
        Error,
        Warn,
        Info,
    }

    private void ShowToast(string message, ToastKind kind = ToastKind.Success)
    {
        _toastVersion++;
        switch (kind)
        {
            case ToastKind.Error:
                ToastIconBg.Background = Res("DangerSoft");
                ToastIcon.Foreground = Res("Danger");
                ToastIcon.Text = "\uE783";
                break;
            case ToastKind.Warn:
                ToastIconBg.Background = Res("WarnSoft");
                ToastIcon.Foreground = Res("Warn");
                ToastIcon.Text = "\uE7BA";
                break;
            case ToastKind.Info:
                ToastIconBg.Background = Res("InfoSoft");
                ToastIcon.Foreground = Res("Info");
                ToastIcon.Text = "\uE946";
                break;
            default:
                ToastIconBg.Background = Res("EmeraldSoft");
                ToastIcon.Foreground = Res("Emerald");
                ToastIcon.Text = "\uE73E";
                break;
        }

        ToastText.Text = message;
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut });
        ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = EaseOut });

        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromMilliseconds(2600);
        _toastTimer.Start();
    }

    private void ToastTimer_Tick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        int version = _toastVersion;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseIn };
        fade.Completed += (_, _) =>
        {
            if (version == _toastVersion) ToastShift.Y = 10;
        };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    // ===== Busy state =====

    private void SetBusy(bool busy, string text)
    {
        _busy = busy;
        InstallBusyText.Text = string.IsNullOrEmpty(text) ? "جارٍ التنفيذ..." : text;
        InstallContent.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        InstallBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        LaunchArabicBtn.IsEnabled = !busy;
        LaunchPlainBtn.IsEnabled = !busy;
        RebuildBtn.IsEnabled = !busy;
        ImportBtn.IsEnabled = !busy;
        TranslationBtn.IsEnabled = !busy;
        ModsBtn.IsEnabled = !busy;
        VodkaLauncherBtn.IsEnabled = !busy;
        PathsBtn.IsEnabled = !busy;
        CheckUpdateBtn.IsEnabled = !busy;

        var rotate = (RotateTransform)InstallSpinner.RenderTransform;
        if (busy)
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900))
            {
                RepeatBehavior = RepeatBehavior.Forever,
            });
        }
        else
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }

    // ===== Operations =====

    private bool ValidatePathsOrWarn()
    {
        string err = LocalizationCore.Validate(_cfg.GameDir, _cfg.VodkaDir);
        if (err.Length == 0) return true;
        AddLog(LogKind.Warn, err);
        ShowToast("أكمل المسارات أولاً", ToastKind.Warn);
        MessageDialog.Show(this, "تنبيه", err, DialogKind.Warn);
        return false;
    }

    private async void InstallBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SaveSettings();
        if (!ValidatePathsOrWarn()) return;

        string fontKey = SelectedFontKey();
        bool enabled = EnabledToggle.IsChecked == true;
        bool subs = SubsToggle.IsChecked == true;
        string vodka = _cfg.VodkaDir;

        SetBusy(true, "جارٍ التثبيت...");
        try
        {
            var logs = await Task.Run(() =>
            {
                var l = new List<string>();
                var pack = LocalizationCore.TryLoadPackBytes(out string src);
                if (pack == null) throw new Exception("لم أجد حزمة الترجمة ar_strings_packed.bin. ضعها بجانب البرنامج أو داخل مجلد Assets.");
                l.Add($"مصدر الحزمة: {src}");
                LocalizationCore.InstallCore(vodka, fontKey, enabled, subs, pack, m => l.Add(m));
                return l;
            });
            foreach (var line in logs) AddLog(KindFor(line), line);
            RefreshDashboard();
            ShowToast("تم تثبيت التعريب بنجاح");
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"خطأ أثناء التثبيت: {ex.Message}");
            ShowToast("فشل التثبيت — راجع السجل", ToastKind.Error);
            MessageDialog.Show(this, "خطأ", ex.Message, DialogKind.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private void LaunchArabicBtn_Click(object sender, RoutedEventArgs e) => Launch(withArabic: true);

    private void LaunchPlainBtn_Click(object sender, RoutedEventArgs e) => Launch(withArabic: false);

    private void Launch(bool withArabic)
    {
        if (_busy) return;
        SaveSettings();
        if (!ValidatePathsOrWarn()) return;
        LocalizationCore.Launch(_cfg.VodkaDir, _cfg.GameDir, SelectedFontKey(), withArabic,
            m => AddLog(KindFor(m), m));
        ShowToast(withArabic ? "جارٍ تشغيل اللعبة مع التعريب" : "جارٍ تشغيل اللعبة بدون تعريب", ToastKind.Info);
    }

    private void TranslationBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            LocalizationCore.OpenTranslationFolder();
            AddLog(LogKind.File, "تم فتح مجلد الترجمة.");
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل فتح مجلد الترجمة: {ex.Message}");
            ShowToast("تعذر فتح المجلد", ToastKind.Error);
        }
    }

    private void ModsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_cfg.VodkaDir))
        {
            AddLog(LogKind.Warn, "حدد مجلد VODKA أولاً لفتح مجلد mods.");
            ShowToast("حدد مجلد VODKA أولاً", ToastKind.Warn);
            return;
        }
        try
        {
            LocalizationCore.OpenModsFolder(_cfg.VodkaDir);
            AddLog(LogKind.File, $"تم فتح مجلد mods: {Path.Combine(_cfg.VodkaDir, "mods")}");
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل فتح مجلد mods: {ex.Message}");
            ShowToast("تعذر فتح المجلد", ToastKind.Error);
        }
    }

    private void VodkaLauncherBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        if (!ValidatePathsOrWarn()) return;
        string? problem = LocalizationCore.OpenVodkaLauncher(_cfg.VodkaDir, m => AddLog(KindFor(m), m));
        if (problem != null)
        {
            AddLog(LogKind.Warn, problem);
            ShowToast("لانشر VODKA غير موجود", ToastKind.Warn);
            MessageDialog.Show(this, "تنبيه", problem, DialogKind.Warn);
        }
    }

    private async void RebuildBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!LocalizationCore.TranslationDirExists)
        {
            const string msg = "ما لقيت مجلد Translation بجانب البرنامج.\nحط مجلد Translation (اللي فيه ملفات tsv) جنب exe ثم جرّب مرة ثانية.";
            AddLog(LogKind.Warn, msg.Replace("\n", " "));
            ShowToast("مجلد Translation غير موجود", ToastKind.Warn);
            MessageDialog.Show(this, "تنبيه", msg, DialogKind.Warn);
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
            ShowToast(logs.Any(x => x.StartsWith("تم بناء")) ? "تم تحديث الحزمة بنجاح" : "لم يتم تحديث الحزمة", logs.Any(x => x.StartsWith("تم بناء")) ? ToastKind.Success : ToastKind.Warn);
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل بناء الحزمة: {ex.Message}");
            ShowToast("فشل بناء الحزمة — راجع السجل", ToastKind.Error);
            MessageDialog.Show(this, "خطأ", ex.Message, DialogKind.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private async void ImportBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new OpenFileDialog
        {
            Filter = "ملفات ترجمة (*.tsv;*.txt)|*.tsv;*.txt|كل الملفات (*.*)|*.*",
            Title = "اختر ملف ترجمة معدل",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != true) return;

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
            ShowToast(imported ? "تم استيراد التعديلات بنجاح" : "لم يتم العثور على تعديلات صالحة", imported ? ToastKind.Success : ToastKind.Warn);
        }
        catch (Exception ex)
        {
            AddLog(LogKind.Error, $"فشل الاستيراد: {ex.Message}");
            ShowToast("فشل الاستيراد — راجع السجل", ToastKind.Error);
            MessageDialog.Show(this, "خطأ", ex.Message, DialogKind.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private void CreditsBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new CreditsWindow { Owner = this };
        dlg.ShowDialog();
    }

    // ===== Development screenshot hook =====

    internal void ApplyShotAction(string action)
    {
        switch (action)
        {
            case "paths":
                SetPathsExpanded(true, animate: false);
                break;
            case "paths-animated":
                SetPathsExpanded(true, animate: true);
                break;
            case "toast":
                ShowToast("تم تثبيت التعريب بنجاح");
                // Jump the toast to fully visible for the still render.
                Toast.BeginAnimation(OpacityProperty, null);
                Toast.Opacity = 1;
                ToastShift.BeginAnimation(TranslateTransform.YProperty, null);
                ToastShift.Y = 0;
                break;
            case "warn":
                AddLog(LogKind.Warn, "مجلد اللعبة غير صحيح — لازم يحتوي game_scarlett_master.exe");
                ShowToast("أكمل المسارات أولاً", ToastKind.Warn);
                Toast.BeginAnimation(OpacityProperty, null);
                Toast.Opacity = 1;
                ToastShift.BeginAnimation(TranslateTransform.YProperty, null);
                ToastShift.Y = 0;
                break;
            case "busy":
                SetBusy(true, "جارٍ التثبيت...");
                break;
            case "empty":
                _log.Clear();
                LogCountText.Text = "0";
                LogEmpty.Visibility = Visibility.Visible;
                break;
        }
    }
}
