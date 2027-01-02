using System;
using System.Windows;
using System.Windows.Threading;
using DaleelHub.Core;
using DaleelHub.Views;

namespace DaleelHub;

public partial class App : Application
{
    private RadioOverlayWindow? _overlay;
    private IntPtr _overlayReturnHwnd;

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
    }

    private void ToggleRadioOverlay()
    {
        if (_overlay is { IsLoaded: true })
        {
            IntPtr returnHwnd = _overlayReturnHwnd;
            _overlay.Close();
            _overlay = null;
            GlobalHotkey.RestoreForeground(returnHwnd);
            return;
        }

        if (MainWindow is not MainWindow main) return;
        if (_overlay != null)
        {
            _overlay.Close();
            _overlay = null;
        }

        _overlayReturnHwnd = GlobalHotkey.CaptureForeground();
        var overlay = new RadioOverlayWindow(main.Radio, _overlayReturnHwnd);
        overlay.Closed += (_, _) =>
        {
            if (ReferenceEquals(_overlay, overlay)) _overlay = null;
        };
        _overlay = overlay;
        overlay.Show();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length > 0 && e.Args[0].StartsWith("--radio-", StringComparison.OrdinalIgnoreCase))
        {
            int code = RadioCore.RunCli(e.Args);
            Shutdown(code);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--install", StringComparison.OrdinalIgnoreCase))
        {
            int code = LocalizationCore.RunCli(e.Args);
            Shutdown(code);
            return;
        }

        if (e.Args.Length > 1 && e.Args[0].Equals("--check-update", StringComparison.OrdinalIgnoreCase))
        {
            string? token = Environment.GetEnvironmentVariable("GITHUB_TOKEN")
                ?? Environment.GetEnvironmentVariable("GH_TOKEN");
            var info = UpdateService.CheckForUpdateAsync(e.Args[1], token: token).GetAwaiter().GetResult();
            string line = info.Failed
                ? "ERROR " + info.Error
                : $"OK current={info.Current} latest={info.Latest} available={info.Available} tag={info.Tag} asset={info.AssetName}";
            Console.WriteLine(line);
            string? outFile = Environment.GetEnvironmentVariable("GTA6_UPDATE_TEST_OUT");
            if (!string.IsNullOrEmpty(outFile))
            {
                try { System.IO.File.WriteAllText(outFile, line); } catch { }
            }
            Shutdown(info.Failed ? 2 : 0);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        // F4 is owned by the in-game local_radio.asi overlay; the launcher must not register
        // a global F4 hotkey or it swallows the key from the game process.

        // Development/verification hook: GTA6_SHOT_PATH=<file.png> [GTA6_SHOT_ACTION=paths|toast|credits]
        string? shotPath = Environment.GetEnvironmentVariable("GTA6_SHOT_PATH");
        if (!string.IsNullOrEmpty(shotPath))
        {
            string action = Environment.GetEnvironmentVariable("GTA6_SHOT_ACTION") ?? "";
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    if (action == "overlay")
                    {
                        var overlay = new RadioOverlayWindow(window.Radio, IntPtr.Zero);
                        overlay.Show();
                        overlay.UpdateLayout();
                        var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                        t2.Tick += (_, _) =>
                        {
                            t2.Stop();
                            try
                            {
                                overlay.UpdateLayout();
                                ShotHelper.SaveWindow(overlay, shotPath);
                            }
                            catch { }
                            overlay.Close();
                            Shutdown(0);
                        };
                        t2.Start();
                        return;
                    }

                    if (action == "credits")
                    {
                        var credits = new CreditsWindow { Owner = window };
                        credits.Show();
                        var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                        t2.Tick += (_, _) =>
                        {
                            t2.Stop();
                            try { ShotHelper.SaveWindow(credits, shotPath); } catch { }
                            credits.Close();
                            Shutdown(0);
                        };
                        t2.Start();
                        return;
                    }

                    window.ApplyShotAction(action);
                    // Let layout settle before rendering.
                    window.UpdateLayout();
                }
                catch { }
                // A second pass lets Loaded handlers and binding updates settle before the capture.
                var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                settle.Tick += (_, _) =>
                {
                    settle.Stop();
                    try
                    {
                        window.UpdateLayout();
                        ShotHelper.SaveWindow(window, shotPath);
                    }
                    catch { }
                    Shutdown(0);
                };
                settle.Start();
                return;
            };
            timer.Start();
        }
    }
}
