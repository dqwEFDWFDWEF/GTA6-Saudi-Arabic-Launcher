using System;
using System.Windows;
using Gta6SaudiLauncher.Core;

namespace Gta6SaudiLauncher.Services;

/// <summary>Restores and persists the shell window bounds in settings.json.</summary>
public static class WindowStateHelper
{
    public const double DefaultWidth = 1180;
    public const double DefaultHeight = 760;
    public const double MinWidth = 960;
    public const double MinHeight = 620;

    public static void Apply(Window window, Settings cfg)
    {
        var work = SystemParameters.WorkArea;
        double width = cfg.WindowWidth > 0 ? cfg.WindowWidth : DefaultWidth;
        double height = cfg.WindowHeight > 0 ? cfg.WindowHeight : DefaultHeight;
        double maxWidth = Math.Max(MinWidth, work.Width);
        double maxHeight = Math.Max(MinHeight, work.Height);

        // Dev screenshot overrides (same convention as GTA6_SHOT_PATH).
        if (int.TryParse(Environment.GetEnvironmentVariable("GTA6_WIDTH"), out int forcedWidth))
            width = Math.Clamp(forcedWidth, MinWidth, 2600);
        if (int.TryParse(Environment.GetEnvironmentVariable("GTA6_HEIGHT"), out int forcedHeight))
            height = Math.Clamp(forcedHeight, MinHeight, 1800);

        window.Width = Math.Min(Math.Max(width, MinWidth), maxWidth);
        window.Height = Math.Min(Math.Max(height, MinHeight), maxHeight);

        if (cfg.WindowLeft is double left && cfg.WindowTop is double top &&
            IsVisibleOnVirtualScreen(left, top, window.Width, window.Height))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = left;
            window.Top = top;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (cfg.WindowMaximized) window.WindowState = WindowState.Maximized;
    }

    public static void Capture(Window window, Settings cfg)
    {
        switch (window.WindowState)
        {
            case WindowState.Normal:
                cfg.WindowWidth = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
                cfg.WindowHeight = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
                cfg.WindowLeft = window.Left;
                cfg.WindowTop = window.Top;
                cfg.WindowMaximized = false;
                break;
            case WindowState.Maximized:
                cfg.WindowMaximized = true;
                // Keep the restored (normal) rectangle so un-maximizing next launch lands where the user left it.
                Rect rb = window.RestoreBounds;
                if (rb.Width >= MinWidth && rb.Height >= MinHeight && !rb.IsEmpty)
                {
                    cfg.WindowWidth = rb.Width;
                    cfg.WindowHeight = rb.Height;
                    cfg.WindowLeft = rb.Left;
                    cfg.WindowTop = rb.Top;
                }
                break;
            // Minimized: leave the last saved normal bounds untouched.
        }
    }

    private static bool IsVisibleOnVirtualScreen(double left, double top, double width, double height)
    {
        double vLeft = SystemParameters.VirtualScreenLeft;
        double vTop = SystemParameters.VirtualScreenTop;
        double vRight = vLeft + SystemParameters.VirtualScreenWidth;
        double vBottom = vTop + SystemParameters.VirtualScreenHeight;
        double overlapX = Math.Min(left + width, vRight) - Math.Max(left, vLeft);
        double overlapY = Math.Min(top + height, vBottom) - Math.Max(top, vTop);
        return overlapX >= 160 && overlapY >= 80;
    }
}
