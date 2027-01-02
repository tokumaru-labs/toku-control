// Copyright (c) 2026 Tokumaru Labs. GPL-3.0-only; see LICENSE and LICENSE-NET-EXCEPTION.
using System.IO;
using System.Windows;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    // Explicit developer-only capture path: Program requires preview and a separate data directory.
    // The real WPF UI is rendered with illustrative data, never a user's machine details.
    public async Task CaptureGallery(string directory)
    {
        try
        {
            if (!preview) throw new InvalidOperationException("Gallery capture requires preview mode.");
            await RefreshSystemInfoAsync();
            slowTimer.Stop(); audioTimer.Stop(); peakTimer.Stop(); crtSaveTimer.Stop();
            SelectSection("local");
            Directory.CreateDirectory(directory);
            // Await any already queued layout work before replacing the displayed values.
            await Task.Delay(300);
            const ulong gib = 1073741824;
            machineSnapshot = new("Windows 11 / DEMO", "DEMO / X64", "Example 8-core CPU", 16,
                "DEMO WORKSTATION", 32 * gib, 32 * gib, 20 * gib,
                ["Example display adapter"], "C:\\", (long)(1024 * gib), (long)(640 * gib),
                TimeSpan.FromHours(6),
                [new("DISPLAY1", "Main display / DEMO", true, 2560, 1440, 0, 0, 144, 100, "0 deg"),
                 new("DISPLAY2", "Side display / DEMO", false, 1920, 1080, 2560, 0, 60, 100, "0 deg")],
                "DEMO DATA / ILLUSTRATIVE VALUES", DateTime.Now);
            RenderSystemInfo(machineSnapshot);
            var demoTime = new DateTime(2026, 10, 21, 10, 8, 20);
            topTime.Text = "2026.10.21  10:08:20\nDEMO / PREVIEW";
            clock?.SetTime(demoTime);
            if (clockDate != null) clockDate.Text = "2026.10.21  WED";
            SetAudioUi(audio.SetVolume(.62f));
            leftPeak.Level = .68; rightPeak.Level = .54;
            rightPeakRow!.Visibility = Visibility.Visible;
            peakStatus.Text = "L / R   ·   DEMO";
            for (int i = 0; i < 90; i++)
            {
                UpdateMetric(cpuValue, cpuGraph, 24 + 12 * Math.Sin(i / 6d));
                UpdateMetric(ramValue, ramGraph, 38 + 2 * Math.Cos(i / 10d));
                UpdateMetric(diskValue, diskGraph, 37.5);
            }
            logs.Clear();
            Log("DEMO", "illustrative system data / simulated audio");
            Log("READY", "clock / integrated output meter / CRT settings");
            Footer.Text = "DEMO DATA / PREVIEW                   TOKUMARU LABS";
            await Task.Delay(250);
            if (!topTime.Text.Contains("DEMO") || diskValue.Text != 37.5.ToString("0") + "%")
                throw new InvalidOperationException("Expected demo metrics before capture");
            Capture(this, Path.Combine(directory, "overview.png"));
            SelectSection("system");
            Footer.Text = "DEMO DATA / PREVIEW                   TOKUMARU LABS";
            await Task.Delay(250);
            Capture(this, Path.Combine(directory, "system.png"));
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "capture-error.txt"), ex.ToString());
            Environment.ExitCode = 1;
        }
        finally
        {
            if (Environment.ExitCode != 0) Application.Current.Shutdown(Environment.ExitCode);
            else Close();
        }
    }
}
