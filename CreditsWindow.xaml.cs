using System;
using System.Windows;
using System.Windows.Input;
using Gta6SaudiLauncher.Core;

namespace Gta6SaudiLauncher;

public partial class CreditsWindow : Window
{
    public CreditsWindow()
    {
        InitializeComponent();
        CreditsText.Text = LocalizationCore.CreditsText().Replace("\r\n", "\n");
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
