using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    // Two real preview processes share an isolated profile. Each selects the
    // other language, and the next launch must render the saved preference.
    internal async Task CheckLanguage(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string,bool>();
        var expected = File.Exists(Path.Combine(directory,"ja.json")) ? "en" : "ja";
        bool english = expected == "en";
        string next = english ? "ja" : "en";
        string Image(string name) => Path.Combine(directory, expected + "-" + name + ".png");
        try
        {
            await Task.Delay(300);
            checks["correct startup language"] = UiLang.Code == expected && settings.Language == expected;
            var guideLabel = english ? "Guide" : "使い方";
            var aboutLabel = english ? "About" : "このアプリについて";
            Button Find(string text) => Descendants<Button>(this).Single(b => (string)b.Content == text);
            void Click(Button b)
            {
                if (!b.IsEnabled) throw new InvalidOperationException("Disabled: " + b.Content);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            checks["header"] = Find(guideLabel).IsVisible && Find(aboutLabel).IsVisible && languageButton.IsVisible;
            checks["audio hint"] = ((string)setOutput.ToolTip).Contains(english ? "default playback" : "通常再生");
            Capture(this, Image("home"));
            Width = 720; Height = 500; UpdateLayout();
            var pos = languageButton.TranslatePoint(new Point(), this);
            checks["selector fits at minimum width"] = pos.X >= 0 && pos.X + languageButton.ActualWidth <= ActualWidth
                && languageButton.ActualWidth > 50 && languageButton.ActualHeight >= 20;
            Capture(this, Image("small"));
            Width = 1080; Height = 740; UpdateLayout();
            Click(Find(guideLabel)); await Task.Delay(120);
            var guide = OwnedWindows.OfType<QuickGuideWindow>().Single();
            checks["guide language"] = guide.Title.Contains(guideLabel, StringComparison.OrdinalIgnoreCase);
            Capture(guide, Image("guide")); guide.Close();
            fileDeckCheckPaths = Enumerable.Range(1,4).Select(i => Directory.CreateDirectory(Path.Combine(directory, "Pane " + i)).FullName).ToArray();
            OpenFileDeck(); await Task.Delay(250);
            checks["file deck"] = Descendants<Button>(fileDeck!).Any(b => (string)b.Content == (english ? "F5  Copy" : "F5  コピー"));
            Capture(fileDeck!, Image("files")); fileDeck!.Close();
            Click(nav["disk"]);
            var disk = diskDeck ?? throw new InvalidOperationException("Missing DISK DECK");
            disk.UpdateLayout();
            checks["disk deck"] = Descendants<Button>(disk).Any(b => b.Content as string == (english ? "BACK" : "戻る"))
                && disk.Footer.Text.Contains(english ? "SAMPLE" : "サンプル");
            Capture(disk, Image("disk")); disk.Close();
            Exception? failure = null;
            void Select(bool save)
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    var dialog = OwnedWindows.OfType<Window>().FirstOrDefault(w => w.Title.StartsWith("日本語 / English", StringComparison.Ordinal));
                    try
                    {
                        if (dialog == null) throw new InvalidOperationException("Missing language dialog");
                        Button ById(string id) => Descendants<Button>(dialog).Single(b => AutomationProperties.GetAutomationId(b) == id);
                        Click(ById("Language-" + next));
                        dialog.UpdateLayout();
                        checks["valid options"] = ById("SaveLanguage").IsEnabled && ById("RestartLanguage").IsEnabled;
                        Capture(dialog, Image("selector"));
                        if (save) Click(ById("SaveLanguage"));
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { if (dialog?.IsVisible == true) dialog.Close(); }
                });
                Click(languageButton);
                if (failure != null) throw failure;
            }
            Select(false);
            checks["cancel keeps preference"] = settings.Language == expected && store.Load().Language == expected;
            Select(true);
            checks["persisted without forced restart"] = store.Load().Language == next && !Relaunch &&
                UiLang.Code == expected && Find(guideLabel).IsVisible && languageButton.Content.ToString()!.EndsWith('*');
            checks["old settings retained"] = store.Load().Windows.ContainsKey("main");
            checks["passed"] = checks.Values.All(v => v);
        }
        catch (Exception ex)
        {
            checks["passed"] = false;
            File.WriteAllText(Path.Combine(directory, expected + "-error.txt"), ex.ToString());
        }
        File.WriteAllText(Path.Combine(directory, expected + ".json"), JsonSerializer.Serialize(checks));
        Application.Current.Shutdown(checks["passed"] ? 0 : 1);
    }
}
