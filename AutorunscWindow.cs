using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;

namespace TokuControl;

internal sealed class AutorunscWindow : Window
{
    sealed record DisplayRow(string Kind, string Entry, string Location, string Profile, string Category,
        string Enabled, string Image, string Command);

    readonly bool preview;
    readonly Button scan, import, reference, cancel;
    readonly TextBlock status = Retro.Label(UiLang.T("未取得", "Not read"), Retro.Cyan, 12);
    readonly TextBlock baselineLabel = Retro.Label(UiLang.T("比較基準なし", "No reference"), Retro.Dim, 12);
    readonly DataGrid table = new()
    {
        IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false,
        CanUserDeleteRows = false, EnableColumnVirtualization = true, EnableRowVirtualization = true,
        HeadersVisibility = DataGridHeadersVisibility.Column
    };
    List<StartupItem>? latest, baseline;
    string lastRead = "";
    CancellationTokenSource? reading;
    bool closed;

    internal static void Open(Window owner, bool preview)
    {
        var window = owner.OwnedWindows.OfType<AutorunscWindow>().FirstOrDefault();
        if (window == null) new AutorunscWindow(preview) { Owner = owner }.Show();
        else { if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); }
    }

    internal AutorunscWindow(bool preview)
    {
        this.preview = preview;
        Title = "Autorunsc · Security Radar"; Width = 940; Height = 520; MinWidth = 510; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Retro.Background;
        var root = new DockPanel { Margin = new Thickness(10) };
        scan = Retro.Button(UiLang.T("EXEを選んで取得", "Run EXE once"), UiLang.T("Microsoft の Autorunsc 14.3 を通常権限で1回だけ実行", "Run Microsoft Autorunsc 14.3 once without elevation"), () => Choose(true));
        import = Retro.Button(UiLang.T("CSV読込", "Import CSV"), UiLang.T("保存済みのローカルCSVを開く", "Open a saved local CSV file"), () => Choose(false));
        reference = Retro.Button(UiLang.T("比較基準にする", "Set reference"), UiLang.T("表示中の取得結果をこのウィンドウの比較基準にする", "Use the current results as this window's reference"), SetReference);
        cancel = Retro.Button(UiLang.T("中止", "Cancel"), UiLang.T("実行中の取得を中止", "Stop the current read"), () => reading?.Cancel());
        var buttons = new WrapPanel();
        foreach (var button in new[] { scan, import, reference, cancel }) buttons.Children.Add(button);
        var header = Retro.Col(Retro.Label(UiLang.T("自動起動項目 / AUTORUNSC", "STARTUP ITEMS / AUTORUNSC"), Retro.Green, 16),
            Retro.Label(preview ? UiLang.T("プレビューではこの PC の取得・ファイル読込は無効です。", "Preview mode does not read this PC or import files.") :
                UiLang.T("Microsoft から別途入手した EXE で1回取得、または保存済み CSV を読込。初回の利用条件はご自身で確認してください。", "Run the EXE from Microsoft once or open a saved CSV. Review the license on first use."), Retro.Text, 12),
            Retro.Label(UiLang.T("CSV読込は登録先にアクセスしません。EXE取得では、登録に含まれる共有先をWindowsが参照する場合があります。", "CSV import does not access listed paths. Running the EXE may cause Windows to access network shares listed in entries."), Retro.Dim, 12),
            Retro.Label(UiLang.T("同じPC・アカウント・取得条件の結果を比較してください。差分は登録内容の変化を示します。", "Compare results from the same PC, account and settings. Differences show changes to entries."), Retro.Text, 12),
            buttons, baselineLabel, status);
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        foreach (var (label, field) in new[] { (UiLang.T("表示", "Status"), "Kind"), (UiLang.T("項目", "Entry"), "Entry"), (UiLang.T("登録場所", "Location"), "Location"),
            (UiLang.T("プロファイル", "Profile"), "Profile"), (UiLang.T("分類", "Category"), "Category"), (UiLang.T("有効", "Enabled"), "Enabled"), (UiLang.T("実行ファイル", "Image"), "Image"), (UiLang.T("コマンド", "Command"), "Command") })
            table.Columns.Add(new DataGridTextColumn { Header = label, Binding = new Binding(field), MaxWidth = 700 });
        root.Children.Add(table); Content = root;
        Closed += (_, _) => { closed = true; reading?.Cancel(); };
        Controls();
    }

    void Controls()
    {
        scan.IsEnabled = import.IsEnabled = !preview && reading == null;
        cancel.IsEnabled = reading != null;
        reference.IsEnabled = latest != null && reading == null;
    }

    internal bool CanCollect => scan.IsEnabled;
    internal string StatusText => status.Text;
    internal int DisplayedRows => table.Items.Count;

    async void Choose(bool collect)
    {
        if (preview || reading != null) return;
        var dialog = new OpenFileDialog
        {
            Title = collect ? UiLang.T("選んだ Autorunsc で1回取得", "Run the selected Autorunsc once") : UiLang.T("Autorunsc CSV を選択", "Choose an Autorunsc CSV file"),
            Filter = collect ? "Autorunsc 14.3|autorunsc64.exe;autorunsc.exe" : "Autorunsc CSV|*.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            AddToRecent = false, DereferenceLinks = false
        };
        if (dialog.ShowDialog(this) == true) await ReadFile(dialog.FileName, collect);
    }

    internal async Task ReadFile(string file, bool collect)
    {
        if (closed || preview || reading != null) return;
        using var cancelSource = new CancellationTokenSource();
        reading = cancelSource; Controls(); status.Text = UiLang.T("読み取り中…", "Reading…");
        try
        {
            var data = await Task.Run(() => AutorunscReader.Read(file, collect, cancelSource.Token));
            cancelSource.Token.ThrowIfCancellationRequested();
            if (closed) return;
            latest = data;
            lastRead = (collect ? UiLang.T("EXE 取得", "EXE scan") : UiLang.T("CSV 読込", "CSV import")) + (UiLang.En ? $" {DateTime.Now:HH:mm:ss} · {data.Count} entries" : $" {DateTime.Now:HH:mm:ss} · {data.Count} 件");
            Display();
        }
        catch (OperationCanceledException) { status.Text = UiLang.T("中止しました。前回の結果と基準を保持します。", "Cancelled. Previous results and reference kept."); }
        catch (Exception ex) { status.Text = UiLang.T("取得失敗（前回の結果と基準を保持） ", "Read failed. Previous results and reference kept. ") + ex.Message; }
        finally { reading = null; if (!closed) Controls(); }
    }

    internal void SetReference()
    {
        if (latest == null) return;
        baseline = latest;
        baselineLabel.Text = UiLang.T("比較基準 ", "Reference: ") + lastRead + UiLang.T("（この画面を閉じるまで）", " (until this window closes)");
        Display();
    }

    void Display()
    {
        if (latest == null) return;
        static DisplayRow Row(string kind, StartupIdentity id, StartupValue value) =>
            new(kind, id.Entry, id.Location, id.Profile, id.Category, value.Enabled, value.Image, value.Command);
        if (baseline == null || ReferenceEquals(baseline, latest))
        {
            status.Text = lastRead + UiLang.T(" · 取得範囲の一覧", " · All entries in scope");
            table.ItemsSource = latest.Select(i => Row(UiLang.T("一覧", "Entry"), i.Identity, i.Value)).ToList();
            return;
        }
        var changes = AutorunscSnapshot.Compare(baseline, latest);
        var rows = new List<DisplayRow>();
        foreach (var change in changes)
        {
            string label = (UiLang.En, change.Kind) switch
            {
                (true, "追加") => "Added",
                (true, "削除") => "Removed",
                _ => change.Kind
            };
            if (change.Before != null) rows.Add(Row(change.Kind == "変更" ? UiLang.T("変更前", "Before") : label, change.Identity, change.Before));
            if (change.After != null) rows.Add(Row(change.Kind == "変更" ? UiLang.T("変更後", "After") : label, change.Identity, change.After));
        }
        status.Text = lastRead + (UiLang.En ? $" · Changes since reference: {changes.Count}" : $" · 基準との差分 {changes.Count} 件");
        table.ItemsSource = rows;
    }
}
