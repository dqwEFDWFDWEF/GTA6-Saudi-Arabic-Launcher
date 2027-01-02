using System;
using System.Windows;
using System.Windows.Input;
using DaleelHub.Core;
using DaleelHub.ViewModels;

namespace DaleelHub.Views;

/// <summary>F4 in-game simplified radio overlay: logo, theme, background and radio settings only.</summary>
public partial class RadioOverlayWindow : Window
{
    private IntPtr _returnHwnd;

    public RadioOverlayWindow(RadioViewModel radio, IntPtr returnHwnd)
    {
        InitializeComponent();
        _returnHwnd = returnHwnd;
        CompactRadio.DataContext = radio;
        radio.RefreshSettings();
        Loaded += (_, _) => PositionNearCursor();
        Closed += (_, _) => GlobalHotkey.RestoreForeground(_returnHwnd);
    }

    private void PositionNearCursor()
    {
        var area = SystemParameters.WorkArea;
        double left = Math.Min(Math.Max(area.Left + 16, area.Right - Width - 32), area.Right - Width - 16);
        double top = Math.Min(Math.Max(area.Top + 16, area.Bottom - Height - 48), area.Bottom - Height - 16);
        Left = left;
        Top = top;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.F4)
        {
            e.Handled = true;
            Close();
        }
    }
}
