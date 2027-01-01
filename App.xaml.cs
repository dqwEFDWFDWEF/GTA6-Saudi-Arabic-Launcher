using System;
using System.Windows;
using System.Windows.Threading;
using Gta6SaudiLauncher.Core;

namespace Gta6SaudiLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length > 0 && e.Args[0].Equals("--install", StringComparison.OrdinalIgnoreCase))
        {
            int code = LocalizationCore.RunCli(e.Args);
            Shutdown(code);
            return;
        }

        if (e.Args.Length > 1 && e.Args[0].Equals("--check-update", StringComparison.OrdinalIgnoreCase))
        {
            string? token = Environment.GetEnvironmentVariable("GITHUB_TOKEN")
                ?? Environment.GetEnvironmentVariable("GH_TOKEN")
                ?? UpdateService.DefaultToken;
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
                    ShotHelper.SaveWindow(window, shotPath);
                }
                catch { }
                Shutdown(0);
            };
            timer.Start();
        }
    }
}
