using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DaleelHub.Core;
using DaleelHub.ViewModels;
using Microsoft.Win32;

namespace DaleelHub.Views;

public partial class LocalizationView : UserControl
{
    private const double WideThreshold = 840;

    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    private static readonly CubicEase EaseIn = new() { EasingMode = EasingMode.EaseIn };

    private LocalizationViewModel? _vm;
    private bool _advancedExpanded;
    private double _progressRatio;
    private bool _isWide;
    private bool _layoutApplied;

    public LocalizationView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachVm();
        Loaded += OnLoaded;
        Unloaded += (_, _) => DetachVm();
    }

    // ===== ViewModel wiring =====

    private void AttachVm()
    {
        var vm = DataContext as LocalizationViewModel;
        if (ReferenceEquals(vm, _vm)) return;
        DetachVm();
        _vm = vm;
        if (_vm == null) return;
        _vm.DialogRequested += OnDialogRequested;
        _vm.FontPreviewRequested += ApplyFontPreview;
        _vm.BusyChanged += UpdateBusyVisuals;
        _vm.DashboardChanged += OnDashboardChanged;
        _layoutApplied = false;
        if (IsLoaded) SyncFromVm();
    }

    private void DetachVm()
    {
        if (_vm == null) return;
        _vm.DialogRequested -= OnDialogRequested;
        _vm.FontPreviewRequested -= ApplyFontPreview;
        _vm.BusyChanged -= UpdateBusyVisuals;
        _vm.DashboardChanged -= OnDashboardChanged;
        _vm = null;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachVm();
        SyncFromVm();
    }

    private void SyncFromVm()
    {
        if (_vm == null) return;
        _layoutApplied = false;
        ApplyResponsive(ActualWidth >= WideThreshold, force: true);
        SetAdvancedExpanded(false, animate: false);
        ApplyFontPreview(_vm.CurrentFontKey);
        UpdateBusyVisuals(_vm.IsBusy);
        RefreshDashboard(false);
    }

    private void OnDialogRequested(string title, string message, DialogKind kind) =>
        MessageDialog.Show(Window.GetWindow(this), title, message, kind);

    private void OnDashboardChanged() => RefreshDashboard(true);

    // ===== Responsive layout =====

    private void View_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_vm == null) return;
        ApplyResponsive(e.NewSize.Width >= WideThreshold);
    }

    private void ApplyResponsive(bool wide, bool force = false)
    {
        if (!force && _layoutApplied && wide == _isWide) return;
        _isWide = wide;
        _layoutApplied = true;

        StackA.Children.Clear();
        StackB.Children.Clear();
        if (wide)
        {
            StackA.Children.Add(CardStatus);
            StackA.Children.Add(CardSettings);
            StackB.Children.Add(ActionsPanel);
            StackB.Children.Add(CardLog);
            ActionsPanel.Margin = new Thickness(0);
            ColGap.Width = new GridLength(14);
        }
        else
        {
            StackA.Children.Add(CardStatus);
            StackA.Children.Add(CardSettings);
            StackA.Children.Add(ActionsPanel);
            StackA.Children.Add(CardLog);
            ActionsPanel.Margin = new Thickness(0, 14, 0, 0);
            ColGap.Width = new GridLength(0);
        }
    }

    // ===== Font preview =====

    private void ApplyFontPreview(string key)
    {
        string? family = key switch
        {
            "ibm_plex" => "pack://application:,,,/DaleelHub;component/Assets/Fonts/#IBM Plex Sans Arabic",
            "tajawal_comfort" => "pack://application:,,,/DaleelHub;component/Assets/Fonts/#Tajawal",
            "cairo_comfort" => "pack://application:,,,/DaleelHub;component/Assets/Fonts/#Cairo",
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

    // ===== Paths =====

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (sender is TextBox tb) tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void BrowseGame_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        var dlg = new OpenFolderDialog { Title = "المجلد اللي فيه game_scarlett_master.exe", Multiselect = false };
        if (!string.IsNullOrWhiteSpace(_vm.GameDir) && Directory.Exists(_vm.GameDir)) dlg.InitialDirectory = _vm.GameDir;
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        _vm.GameDir = dlg.FolderName;
    }

    private void BrowseVodka_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        var dlg = new OpenFolderDialog { Title = "المجلد اللي فيه vodka.exe", Multiselect = false };
        if (!string.IsNullOrWhiteSpace(_vm.VodkaDir) && Directory.Exists(_vm.VodkaDir)) dlg.InitialDirectory = _vm.VodkaDir;
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        _vm.VodkaDir = dlg.FolderName;
    }

    private void BrowseSuspect_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        var dlg = new OpenFolderDialog { Title = "المجلد اللي فيه versions\\v*\\suspect-classic.exe", Multiselect = false };
        if (!string.IsNullOrWhiteSpace(_vm.SuspectDir) && Directory.Exists(_vm.SuspectDir)) dlg.InitialDirectory = _vm.SuspectDir;
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        _vm.SuspectDir = dlg.FolderName;
    }

    // ===== Advanced tools expander =====

    private void AdvancedBtn_Click(object sender, RoutedEventArgs e) =>
        SetAdvancedExpanded(!_advancedExpanded, animate: true);

    private void SetAdvancedExpanded(bool expanded, bool animate)
    {
        _advancedExpanded = expanded;

        var chevronFrom = AdvancedChevron.Angle;
        var chevronTo = expanded ? 180 : 0;
        if (animate)
        {
            AdvancedChevron.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(chevronFrom, chevronTo, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = EaseOut,
            });
        }
        else
        {
            AdvancedChevron.BeginAnimation(RotateTransform.AngleProperty, null);
            AdvancedChevron.Angle = chevronTo;
        }

        AdvancedClip.BeginAnimation(HeightProperty, null);

        if (expanded)
        {
            AdvancedCard.Visibility = Visibility.Visible;
            double width = AdvancedClip.ActualWidth > 0 ? AdvancedClip.ActualWidth : 420;
            AdvancedCard.Measure(new Size(width, double.PositiveInfinity));
            double target = AdvancedCard.DesiredSize.Height;
            if (target <= 0) target = 132;
            if (!animate || !IsLoaded || AdvancedClip.ActualHeight >= target - 0.5)
            {
                AdvancedClip.Height = double.NaN;
                return;
            }
            AdvancedClip.Height = double.NaN;
            AdvancedCard.Measure(new Size(width, double.PositiveInfinity));
            target = AdvancedCard.DesiredSize.Height;
            var grow = new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut };
            grow.Completed += (_, _) =>
            {
                if (_advancedExpanded)
                {
                    AdvancedClip.BeginAnimation(HeightProperty, null);
                    AdvancedClip.Height = double.NaN;
                }
            };
            AdvancedClip.Height = 0;
            AdvancedClip.BeginAnimation(HeightProperty, grow);
            AdvancedClip.Opacity = 0;
            AdvancedClip.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = EaseOut });
        }
        else
        {
            double current = AdvancedClip.ActualHeight;
            if (!animate || current <= 0.5)
            {
                AdvancedClip.Height = 0;
                AdvancedClip.Opacity = 1;
                AdvancedCard.Visibility = Visibility.Collapsed;
                return;
            }
            var shrink = new DoubleAnimation(current, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseIn };
            shrink.Completed += (_, _) =>
            {
                if (_advancedExpanded) return;
                AdvancedClip.BeginAnimation(HeightProperty, null);
                AdvancedClip.Height = 0;
                AdvancedCard.Visibility = Visibility.Collapsed;
                AdvancedClip.Opacity = 1;
            };
            AdvancedClip.BeginAnimation(HeightProperty, shrink);
        }
    }

    // ===== Status card =====

    private Brush Res(string key) => (Brush)FindResource(key);

    private void RefreshDashboard(bool animate = true)
    {
        if (_vm == null) return;
        var st = LocalizationCore.GetStatus(_vm.Config);

        // installed chip (in the active launcher)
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
        if (_vm.Config.Enabled)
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
        string vodka = st.VodkaReady ? (st.VodkaInstalled ? "مثبّت" : "غير مثبّت") : "غير موجود";
        string suspect = st.SuspectReady ? (st.SuspectInstalled ? "مثبّت" : "غير مثبّت") : "غير موجود";
        CoverageDetail.Text = hasPack
            ? $"{st.PackCount.ToString("N0", CultureInfo.InvariantCulture)} من {LocalizationCore.ExpectedStringCount.ToString("N0", CultureInfo.InvariantCulture)} نص • {string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", st.PackSizeMb)} • VODKA: {vodka} • Suspect: {suspect}"
            : "لا توجد حزمة ترجمة صالحة";
        AnimateProgress(hasPack ? st.PackCount / (double)LocalizationCore.ExpectedStringCount : 0, animate);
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

    // ===== Busy state =====

    private void UpdateBusyVisuals(bool busy)
    {
        InstallContent.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        InstallBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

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

    // ===== Development screenshot hook =====

    internal void ApplyShotAction(string action)
    {
        switch (action)
        {
            case "warn-log":
                _vm?.AddLog(LogKind.Warn, "مجلد اللعبة غير صحيح — لازم يحتوي game_scarlett_master.exe");
                break;
            case "paths":
            case "advanced":
                SetAdvancedExpanded(true, animate: false);
                break;
            case "paths-animated":
                SetAdvancedExpanded(true, animate: true);
                break;
            case "busy":
                _vm?.BeginExternalBusy("جارٍ التثبيت...");
                break;
            case "empty":
                _vm?.Log.Clear();
                break;
        }
    }
}
