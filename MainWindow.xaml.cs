using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DaleelHub.Core;
using DaleelHub.Services;
using DaleelHub.ViewModels;
using DaleelHub.Views;

namespace DaleelHub;

public partial class MainWindow : Window
{
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    private static readonly CubicEase EaseIn = new() { EasingMode = EasingMode.EaseIn };

    private readonly ShellViewModel _vm;
    private readonly DispatcherTimer _toastTimer = new();
    private int _toastVersion;
    private bool _loaded;

    public RadioViewModel Radio => _vm.Radio;

    public MainWindow()
    {
        InitializeComponent();

        _vm = new ShellViewModel();
        DataContext = _vm;
        _vm.ToastRequested += ShowToast;
        _vm.PropertyChanged += Vm_PropertyChanged;

        _toastTimer.Tick += ToastTimer_Tick;
        WindowStateHelper.Apply(this, SettingsStore.Current);
        SyncMaxGlyph();
    }

    // ===== Lifecycle =====

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        FadeInPage();
        // Startup update check stays silent when offline; runs after first paint.
        _ = _vm.AutoCheckUpdateAsync();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        try
        {
            WindowStateHelper.Capture(this, SettingsStore.Current);
            LocalizationCore.SaveSettings(SettingsStore.Current);
        }
        catch
        {
            // Never block closing on a settings write failure.
        }
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.SelectedModule) && _loaded) FadeInPage();
    }

    private void FadeInPage()
    {
        PageContent.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = EaseOut });
    }

    // ===== Title bar / window controls =====

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch (InvalidOperationException) { }
        }
    }

    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaxBtn_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Window_StateChanged(object? sender, EventArgs e) => SyncMaxGlyph();

    private void SyncMaxGlyph()
    {
        if (MaxGlyph == null) return;
        bool maximized = WindowState == WindowState.Maximized;
        MaxGlyph.Text = maximized ? "\uE923" : "\uE922";
        MaxBtn.ToolTip = maximized ? "استعادة" : "تكبير";
    }

    private void CreditsBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new CreditsWindow { Owner = this };
        dlg.ShowDialog();
    }

    // ===== Toast =====

    private Brush Res(string key) => (Brush)FindResource(key);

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

    private void SnapToastVisible()
    {
        _toastTimer.Stop();
        Toast.BeginAnimation(OpacityProperty, null);
        Toast.Opacity = 1;
        ToastShift.BeginAnimation(TranslateTransform.YProperty, null);
        ToastShift.Y = 0;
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

    // ===== Development screenshot hook =====

    internal void ApplyShotAction(string action)
    {
        if (action.StartsWith("tab:", StringComparison.OrdinalIgnoreCase))
        {
            _vm.SelectModule(action.Substring(4));
            return;
        }

        if (_vm.SelectedModule.Id != ShellViewModel.LocalizationModuleId)
        {
            _vm.SelectModule(ShellViewModel.LocalizationModuleId);
        }

        // The content template is instantiated on the next layout pass; defer so the view exists.
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        delay.Tick += (_, _) =>
        {
            delay.Stop();
            UpdateLayout();
            var loc = FindVisualChild<LocalizationView>(PageContent);
            switch (action)
            {
                case "toast":
                    ShowToast("تم تثبيت التعريب بنجاح");
                    SnapToastVisible();
                    break;
                case "warn":
                    loc?.ApplyShotAction("warn-log");
                    ShowToast("أكمل المسارات أولاً", ToastKind.Warn);
                    SnapToastVisible();
                    break;
                default:
                    loc?.ApplyShotAction(action);
                    break;
            }
        };
        delay.Start();
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }
}
