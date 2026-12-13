using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    bool languageRestartRequested;
    internal bool Relaunch { get; private set; }
    Button languageButton = null!;

    Button LanguageButton()
    {
        languageButton = Retro.Button("日本語 / EN", "", OpenLanguages);
        languageButton.Foreground = Retro.Cyan;
        AutomationProperties.SetAutomationId(languageButton, "UiLanguage");
        RefreshLanguageButton();
        return languageButton;
    }

    void RefreshLanguageButton()
    {
        var hint = UiLang.T("表示言語を変更", "Change display language");
        if (settings.Language != UiLang.Code)
            hint += UiLang.En ? " · 日本語 on next launch" : " · 次回から English";
        languageButton.ToolTip = hint;
        languageButton.Content = "日本語 / EN" + (settings.Language != UiLang.Code ? " *" : "");
        AutomationProperties.SetName(languageButton, "日本語 / English · " + hint);
    }

    bool CanRestartForLanguage => !driveBusy && !outputBusy && fileDeck?.Busy != true &&
        !monitorDeck.HasTerminal && !rest.Running && !rest.PendingSave && !monitorClosing &&
        !shuttingDown && updates.Phase is not (UpdatePhase.Downloading or UpdatePhase.Installing);

    internal static bool SaveLanguage(SettingsStore store, Settings settings, string code, out string? error)
    {
        if (code is not ("ja" or "en")) throw new ArgumentException(nameof(code));
        var previous = settings.Language;
        settings.Language = code;
        error = store.Save(settings);
        if (error == null) return true;
        settings.Language = previous;
        return false;
    }

    void OpenLanguages()
    {
        if (monitorClosing || shuttingDown) return;
        var dialog = new Window
        {
            Owner = this, Title = "日本語 / English · TOKU CONTROL",
            ShowInTaskbar = false, SizeToContent = SizeToContent.Height, Width = 442,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = Retro.Background, Foreground = Retro.Text, FontFamily = FontFamily
        };
        var choice = settings.Language;
        var title = Retro.Label(UiLang.T("表示言語", "Display language"), Retro.Cyan, 17);
        var status = Retro.Label("", Retro.Dim, 12);
        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0,8,0,8) };
        Button ja = null!, en = null!, later = null!, now = null!;
        Button Option(string code, string label)
        {
            var button = Retro.Button(label, label, () => { choice = code; Refresh(); });
            button.Height = 36;
            AutomationProperties.SetAutomationId(button, "Language-" + code);
            buttons.Children.Add(button);
            return button;
        }
        ja = Option("ja", "日本語");
        en = Option("en", "English");
        later = Retro.Button(UiLang.T("次回起動時", "Next launch"), UiLang.T("保存して作業を続ける", "Save and keep working"), () => Apply(false));
        now = Retro.Button(UiLang.T("今すぐ再起動", "Restart now"), UiLang.T("保存してアプリを開き直す", "Save and reopen the app"), () => Apply(true));
        var cancel = Retro.Button(UiLang.T("キャンセル", "Cancel"), "Esc", () => dialog.Close());
        AutomationProperties.SetAutomationId(later, "SaveLanguage");
        AutomationProperties.SetAutomationId(now, "RestartLanguage");
        var actions = Retro.Row(cancel, later, now);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0,12,0,0);
        dialog.Content = new Border { Padding = new Thickness(16), Child = Retro.Col(title, buttons, status, actions) };
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; dialog.Close(); } };
        void Refresh()
        {
            foreach (var button in new[] { ja, en })
            {
                var chosen = button == (choice == "en" ? en : ja);
                button.Foreground = chosen ? Retro.Green : Retro.Text;
                button.Background = chosen ? Retro.Title : Retro.Background;
                button.Content = (chosen ? "●  " : "○  ") + (button == en ? "English" : "日本語");
                AutomationProperties.SetItemStatus(button, chosen ? UiLang.T("選択中", "Selected") : "");
            }
            now.IsEnabled = choice != UiLang.Code && CanRestartForLanguage;
            later.IsEnabled = choice != settings.Language;
            later.Content = choice == UiLang.Code ? UiLang.T("設定を保存", "Save") : UiLang.T("次回起動時", "Next launch");
            AutomationProperties.SetName(later, (string)later.Content);
            status.Text = !CanRestartForLanguage
                ? UiLang.T("処理中のため、変更は次回起動時に反映できます。", "A task is active. You can save the change for the next launch.")
                : UiLang.T("再起動すると小窓や開いているタブも閉じます。作業を続ける場合は「次回起動時」を選んでください。",
                    "Restarting closes the open windows and tabs. Choose Next launch to keep working.");
        }
        bool restart = false;
        void Apply(bool immediately)
        {
            if (immediately && !CanRestartForLanguage) { Refresh(); return; }
            if (!SaveLanguage(store, settings, choice, out var error))
            {
                status.Text = UiLang.T("保存できませんでした。", "Could not save the preference.") + " " + error;
                return;
            }
            RefreshLanguageButton();
            restart = immediately;
            dialog.Close();
        }
        Refresh();
        dialog.ShowDialog();
        if (!restart || !CanRestartForLanguage) return;
        // Pass through the same close checks as the window close button. A
        // cancelled close must never arm a restart for a later manual exit.
        languageRestartRequested = true;
        try { Close(); }
        finally { languageRestartRequested = false; }
    }
}
