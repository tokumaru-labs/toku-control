using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace TokuControl;

internal sealed class UpdateWindow : RetroWindow
{
    readonly UpdateSession session;
    readonly TextBlock status = Retro.Label("", Retro.Cyan, 18);
    readonly TextBlock detail = Retro.Label("", Retro.Text, 12);
    readonly ProgressBar progress = new() { Minimum = 0, Maximum = 100, Height = 12, Margin = new Thickness(3, 8, 3, 8) };
    readonly Button check, yes, later;
    public UpdateWindow(UpdateSession session, Settings settings, Action save, Action beforeRestart, Action shutdown, string[] restartArgs)
        : base("updates", "TOKU CONTROL / SOFTWARE UPDATE", 560, 365)
    {
        this.session = session;
        ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var auto = new CheckBox { Content = UiLang.T("起動時に更新を確認 / Check on startup", "Check on startup"), IsChecked = settings.CheckUpdatesOnStartup, Foreground = Retro.Text, Margin = new Thickness(3, 10, 3, 4) };
        auto.Click += (_, _) => { settings.CheckUpdatesOnStartup = auto.IsChecked == true; save(); };
        check = Retro.Button("CHECK NOW", UiLang.T("最新版を確認", "Check for the latest version"), () => _ = session.CheckAsync());
        yes = Retro.Button("YES / UPDATE", UiLang.T("更新をダウンロードして再起動", "Download the update and restart"), () => _ = session.InstallAsync(true, beforeRestart, shutdown, restartArgs));
        later = Retro.Button("LATER", UiLang.T("今回は更新せず閉じる", "Close without updating"), Close);
        var notes = Retro.Button("RELEASE NOTES", UiLang.T("GitHubのリリース情報をブラウザーで開く", "Open the GitHub release notes in your browser"), () =>
        {
            try { using var process = Process.Start(new ProcessStartInfo(GithubUpdates.Repository + "/releases/latest") { UseShellExecute = true }); }
            catch { Footer.Text = UiLang.T("ブラウザーを開けませんでした。", "Could not open the browser."); }
        });
        var content = Retro.Col(Retro.Label("CURRENT / v" + GithubUpdates.AppVersion, Retro.Dim, 11), status, detail, progress,
            Retro.Row(yes, later, check), auto,
            Retro.Label(UiLang.T("確認先: GitHub / tokumaru-labs/toku-control\n「Yes」を押したときだけ取得・更新・再起動します。", "Source: GitHub / tokumaru-labs/toku-control\nChoose Yes to download, install and restart."), Retro.Dim, 11), notes);
        content.Margin = new Thickness(14, 10, 14, 8); Layout.Children.Add(content);
        Footer.Text = UiLang.T("SETTINGS ARE KEPT / 設定は引き継がれます", "SETTINGS ARE KEPT");
        session.Changed += Render;
        Closing += (_, e) =>
        {
            if (session.Phase == UpdatePhase.Installing && Owner?.IsVisible == true) { e.Cancel = true; return; }
            session.Cancel();
        };
        Closed += (_, _) => session.Changed -= Render;
        Apply(settings); Render();
    }
    void Render()
    {
        status.Text = session.Phase switch
        {
            UpdatePhase.Checking => "Checking for updates...",
            UpdatePhase.Available => "New version available",
            UpdatePhase.Current => "You're up to date",
            UpdatePhase.Downloading => $"Downloading... {session.Progress}%",
            UpdatePhase.Installing => "Updating / restarting...",
            UpdatePhase.Cancelled => "Update cancelled",
            UpdatePhase.Error => "Update could not complete",
            UpdatePhase.Unavailable => "Updates unavailable in this build",
            _ => "Check for updates"
        };
        detail.Text = session.Phase switch
        {
            UpdatePhase.Available => (UiLang.En ? $"v{session.Offer!.Version} / {session.Offer.Bytes / 1000000d:0.0} MB\nUpdate now? The app will restart automatically." : $"v{session.Offer!.Version} / {session.Offer.Bytes / 1000000d:0.0} MB\n今すぐ更新しますか？ 更新後に自動で再起動します。"),
            UpdatePhase.Downloading => UiLang.T("ダウンロード・検証中です。Cancelで中止できます。", "Downloading and verifying. Click Cancel to stop."),
            UpdatePhase.Installing => UiLang.T("更新の完了をお待ちください。", "Please wait for the update to finish."),
            UpdatePhase.Current => UiLang.T("最新版を使用しています。", "You have the latest version."),
            UpdatePhase.Cancelled => UiLang.T("現在のバージョンを続けて使えます。", "You can keep using this version."),
            UpdatePhase.Error => session.Message,
            UpdatePhase.Unavailable => UiLang.T("配布ZIPをすべて展開し、一番上のTokuControl.exeを起動してください。プレビューでは更新しません。", "Extract the full ZIP and start the top-level TokuControl.exe. Updates are disabled in preview."),
            _ => UiLang.T("新しい正式版があるか確認します。", "Check for a new stable release.")
        };
        yes.Visibility = session.Offer != null && !session.Busy ? Visibility.Visible : Visibility.Collapsed;
        check.IsEnabled = !session.Busy && session.Phase != UpdatePhase.Unavailable;
        later.IsEnabled = session.Phase != UpdatePhase.Installing;
        later.Content = session.Phase == UpdatePhase.Downloading ? "CANCEL" : "LATER";
        progress.Visibility = session.Phase is UpdatePhase.Downloading or UpdatePhase.Checking ? Visibility.Visible : Visibility.Collapsed;
        progress.IsIndeterminate = session.Phase == UpdatePhase.Checking; progress.Value = session.Progress;
    }
}

public sealed partial class ConsoleWindow
{
    UpdateSession updates = null!;
    UpdateWindow? updateWindow;
    bool automaticUpdateCheck;
    void InitializeUpdates(bool enabled)
    {
        updates = new(enabled && !preview ? new GithubUpdates() : null);
        updates.Changed += () =>
        {
            if (shuttingDown) return;
            if (updates.Phase == UpdatePhase.Available && automaticUpdateCheck) ShowUpdates();
            if (updates.Phase == UpdatePhase.Error) Log("UPDATE", updates.Message);
        };
        Loaded += async (_, _) =>
        {
            if (!enabled || preview || !settings.CheckUpdatesOnStartup) return;
            await Task.Delay(2000);
            if (shuttingDown || !settings.CheckUpdatesOnStartup) return;
            automaticUpdateCheck = true;
            try { await updates.CheckAsync(); }
            finally { automaticUpdateCheck = false; }
        };
        Closed += (_, _) => { updates.Stop(); updateWindow?.Close(); };
    }
    void ShowUpdates()
    {
        if (updateWindow != null) { updateWindow.Activate(); return; }
        updateWindow = new UpdateWindow(updates, settings, Save, () =>
        {
            if (outputBusy || driveBusy) throw new InvalidOperationException(UiLang.T("音声・ドライブの操作が完了してから、もう一度Yesを押してください。", "Wait for the audio or drive operation to finish, then press Yes again."));
            if (fileDeck?.Busy == true) throw new InvalidOperationException(UiLang.T("FILE DECK の処理が終わってから更新してください。", "Wait for FILE DECK to finish before updating."));
            if (monitorDeck.HasTerminal) throw new InvalidOperationException(UiLang.T("下段の端末をSTOPで終了してから、もう一度Yesを押してください。", "Press STOP in the lower terminal, then press Yes again."));
            settings.Windows["main"] = WindowPlacement.Read(this);
            foreach (var window in modules.Values) settings.Windows[window.Key] = WindowPlacement.Read(window);
            var error = store.Save(settings);
            if (error != null) throw new InvalidOperationException(UiLang.T("設定を保存できないため更新を中止しました。", "Update cancelled because settings could not be saved."));
        }, () => { updateWindow!.Owner = null; updateWindow.Close(); Close(); }, ["--data-dir", store.DirectoryPath]) { Owner = this };
        updateWindow.Closed += (_, _) => updateWindow = null;
        updateWindow.Show();
    }
}
