using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace TokuControl;

internal sealed class QuickGuideWindow : Window
{
    internal enum Topic { Home, Radar, Changes, Intel, Clock, Monitors }
    readonly TabControl topics = new() { Background = Retro.Panel, BorderBrush = Retro.Border, Padding = new Thickness(12) };

    internal static Button Entry(Window owner, Topic topic)
    {
        return Retro.Button(UiLang.T("使い方", "Guide"), UiLang.T("この画面の使い方をオフラインで読む", "Read this screen's guide offline"), () =>
        {
            var guide = owner.OwnedWindows.OfType<QuickGuideWindow>().FirstOrDefault();
            if (guide == null)
            {
                guide = new QuickGuideWindow { Owner = owner };
                guide.topics.SelectedIndex = (int)topic;
                guide.Show();
            }
            else
            {
                guide.topics.SelectedIndex = (int)topic;
                if (guide.WindowState == WindowState.Minimized) guide.WindowState = WindowState.Normal;
                guide.Activate();
            }
        });
    }

    QuickGuideWindow()
    {
        Title = UiLang.T("使い方 · GCM-90", "Guide · GCM-90");
        Width = 620; Height = 510; MinWidth = 350; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Retro.Background;
        FontFamily = new System.Windows.Media.FontFamily("Meiryo UI, Segoe UI");
        AutomationProperties.SetName(topics, UiLang.T("使い方の項目", "Guide topics"));
        AddPage(UiLang.T("ホーム", "Home"), UiLang.T("よく使うパネルを手前に置く", "Arrange your dashboard"),
            (UiLang.T("01  好きな順番に並べる", "01  Change the order"), UiLang.T("青い見出しをつかみ、移動先のパネルで離します。ドラッグ中は Esc で中止できます。「並べ替え」を押すと、↑ で前へ、↓ で次へ動かせます。例えば温度・ファンをオンにして、一番上に移せます。", "Drag a blue header onto another panel. Press Esc to cancel a drag. EDIT HOME also provides ↑ and ↓ buttons to move a panel earlier or later. Try enabling Sensors and moving it to the first slot.")),
            (UiLang.T("02  ホームに表示する項目を選ぶ", "02  Choose panels"), UiLang.T("「並べ替え」で基本の6項目を選び、「完了」で戻ります。モニターの項目は左の「+ モニター」から選べます。順番と表示は自動保存されます。「配置を戻す」は順番だけを初期状態に戻します。", "Use EDIT HOME to select the six main panels, then DONE. Use + monitor deck for monitoring panels. The app saves the order and visibility. RESET ORDER changes only the order.")),
            (UiLang.T("03  パネルを大きく見る", "03  Expand a panel"), UiLang.T("左のメニューで時計、音量・出力、CRT設定などを開きます。「+ ホーム」で一覧に戻ります。音量の下に再生音の左右のピークが出ます。PIN は本体を最前面に固定します。", "Select the clock, audio, CRT settings or other panels on the left to expand them. Use + local options to return. The L/R meters appear under the master volume. PIN keeps the console on top.")));
        AddPage(UiLang.T("PCを点検", "PC checks"), UiLang.T("このPCの保護と通信を確認する", "Check protection and connections on this PC"),
            (UiLang.T("01  まず1回、状態を読む", "01  Read the current status"), UiLang.T("メインの「+ セキュリティ」で READ / REFRESH を押します。SOURCES → Windows Defender または Windows Firewall を選び、取得時刻を見ます。保護がオフなら Windows セキュリティや利用中の対策製品でも状態を確認します。", "Open + security radar and click READ / REFRESH. Under SOURCES, select Windows Defender or Windows Firewall and check the capture time. If protection is off, check Windows Security or your antivirus too.")),
            (UiLang.T("02  気になる項目の根拠を見る", "02  Inspect an item"), UiLang.T("ATTACK MAP は手口と確認項目の対応図です。項目を押して「次の確認」へ。OBSERVED は取得した範囲、REVIEW は照合が必要な項目、UNKNOWN は権限不足などで確認できなかった範囲を示します。", "ATTACK MAP links techniques to checks. Select an item and read Next steps. OBSERVED covers the available data. REVIEW needs verification. UNKNOWN means the check was incomplete, for example due to permissions.")),
            (UiLang.T("03  見覚えのない通信やログオンがあったら", "03  Check unfamiliar connections or logons"), UiLang.T("TCP connections ではアプリ名と PID を見ます。自分が開いたブラウザーを通常終了して再取得すると、接続の変化を比べられます。Authentication / 24h のログオン失敗は、まず時刻とアカウントを自分の操作と照合します。", "Under TCP connections, check the app name and PID. Close your browser normally and refresh to compare. For failed logons under Authentication / 24h, compare the time and account with your own activity.")),
            (UiLang.T("04  Defender の検出があったら", "04  Review Defender detections"), UiLang.T("「検出履歴」で直近24時間の検出名と時刻を読みます。前後5分に取得した TCP・UDP 一覧の同名候補は、通信元を確定する情報ではありません。Windows セキュリティの「保護の履歴」で対処結果を確認します。", "Open Detections for names and times from the last 24 hours. Matching names in TCP or UDP snapshots within five minutes do not identify the source. Check Protection history in Windows Security for actions taken.")));
        AddPage(UiLang.T("前後を比較", "Compare"), UiLang.T("アプリを入れる前後で自動起動の変化を見る", "Compare startup items before and after installing an app"),
            (UiLang.T("01  インストール前に基準を作る", "01  Set a reference before installation"), UiLang.T("Security Radar で READ / REFRESH。自動起動・サービス・タスクに関する4項目をすべて取得できたら、一覧を確認して SET REFERENCE を押します。", "Click READ / REFRESH in Security Radar. When all four startup, service and task sources are available, review the list and click SET REFERENCE.")),
            (UiLang.T("02  アプリを入れた後でもう一度読む", "02  Refresh after installation"), UiLang.T("GCM-90 を起動したまま再取得し、SOURCES から Run / RunOnce、Startup folders、Services、Scheduled tasks を選びます。基準はアプリ終了時に消えます。", "Keep GCM-90 open and refresh. Under SOURCES, select Run / RunOnce, Startup folders, Services or Scheduled tasks. The reference is cleared on exit.")),
            (UiLang.T("03  追加・変更の理由を確かめる", "03  Check what changed"), UiLang.T("BEFORE と AFTER の名前やパスを、直前に入れたアプリと照合します。心当たりがなければ、そのファイルを開かずに Windows セキュリティの「保護の履歴」を確認します。", "Compare BEFORE and AFTER names and paths with the app you installed. If a file looks unfamiliar, leave it closed and check Protection history in Windows Security.")));
        AddPage(UiLang.T("ニュース", "News"), UiLang.T("選んだ情報源からニュースを読む", "Read news from selected sources"),
            (UiLang.T("01  読みたい情報源を選ぶ", "01  Select your feeds"), UiLang.T("メインの「+ ニュース」を開き、読みたい情報源にチェックを入れます。「オンライン取得」をオンにすると、選んだ配信から見出しが届きます。", "Open + intel stream and select your sources. Turn on Online to fetch headlines from those feeds.")),
            (UiLang.T("02  見出しを止めて読む", "02  Pause to read"), UiLang.T("「Ⅱ 一時停止」で流れを止め、気になる見出しを選びます。「原文を開く」で記事をブラウザーに表示できます。", "Click Ⅱ Pause and choose a headline. Click Open article to read it in your browser.")),
            (UiLang.T("03  オフラインで振り返る", "03  Read offline"), UiLang.T("通信を止めるには「オンライン取得」をオフにします。取得済みの見出しは「CACHE / 履歴」、保存した見出しは「★ あとで読む」で確認できます。", "Turn off Online to stop fetching. Use CACHE / History for cached headlines and ★ Read later for saved ones.")));
        AddPage(UiLang.T("時計", "Clock"), UiLang.T("集中する時間と休憩を選ぶ", "Set focus sessions and breaks"),
            (UiLang.T("01  一度だけ休憩する", "01  Take a single break"), UiLang.T("左の「+ 時計」で大きく表示できます。時計のホイールで分数を選んで START。途中でやめるときは RESET を押します。", "Open + clock module, select the minutes on the wheel and press START. Press RESET to stop early.")),
            (UiLang.T("02  集中と休憩を繰り返す", "02  Repeat focus sessions and breaks"), UiLang.T("「20/5 ▶」で集中20分と休憩5分が交互に始まります。左上のテーマで「宵環曼荼羅」を選ぶと、休憩を完了した日ごとに絵が広がります。", "Press 20/5 ▶ to alternate 20 minutes of focus with a 5-minute break. Choose Mandala at the top left to reveal more of the picture each day you finish a break.")),
            (UiLang.T("03  時計から根拠を見る", "03  Inspect a snapshot from the clock"), UiLang.T("テーマを「TRACE 端末」に切り替え、保護・自動起動・認証・通信の項目を押すと、Security Radar で最後に読み取った結果を開けます。", "Select TRACE and choose protection, startup, authentication or network to view the latest reading in Security Radar.")));

        AddPage(UiLang.T("モニター", "Monitors"), UiLang.T("好きなモニターをONにする", "Choose which monitors to show"),
            (UiLang.T("01  表示を選ぶ", "01  Select monitors"), UiLang.T("「+ モニター」で表示の設定に移動します。通信・プロセス・GPU・温度・端末・地球儀・配線を個別にON/OFFできます。「モニター表示」でまとめて切り替えられ、設定は次回起動にも引き継がれます。SYSTEM PULSEはそのまま使えます。Pipesは装飾用です。", "Select + monitor deck. Toggle Network, Processes, GPU, Sensors, Terminal, Globe and Pipes separately or use Show deck for all panels. Your choices are saved. SYSTEM PULSE remains available. Pipes is decorative.")),
            (UiLang.T("02  温度・ファン・電力を表示する", "02  Show temperature, fans and power"), UiLang.T("「温度・ファン」をONにすると、WindowsとGPUドライバーから読み取れる項目が表示されます。追加ソフトや管理者権限は不要です。対応PCでは約6秒後にCPUパッケージの平均電力が表示されます。CPU温度は任意です。「CPU温度を有効化」で初回のみ管理者の許可を得ると、専用サービスが計測時に同梱のHAWKドライバーを使います。「CPU温度の解除」で削除できます。", "Turn on Sensors to see readings from Windows and your GPU driver. No extra software or administrator access is required. On supported PCs, average CPU package power appears after about six seconds. Enable CPU temp optionally registers an on-demand service using the bundled HAWK driver. Approve setup once as an administrator. Select Remove CPU temp to uninstall it.")),
            (UiLang.T("03  画面内でPowerShellを使う", "03  Use PowerShell"), UiLang.T("端末をONにしてSTART POWERSHELLを押します。Ctrl+Cで中断、右クリックでコピー・貼り付け、exitまたはSTOPで終了できます。端末をOFFにすると実行中のコマンドも終了するため、確認が出ます。最小化や別の画面への移動では実行を続けます。", "Enable Terminal and press START POWERSHELL. Use Ctrl+C to interrupt, right-click to copy or paste, and exit or STOP to finish. Turning off Terminal asks for confirmation because it stops running commands. Minimizing or switching views leaves them running.")),
            (UiLang.T("04  地球儀で通信先を見る", "04  View current connections"), UiLang.T("地球儀をONにして「詳細 / 切替」から「通信先 (TCP)」を選びます。通常権限で使えます。確立済みのTCP接続をIPごとにまとめ、水色の点で表示します。選択すると接続数と相手のポートを確認できます。LAN内など地域不明のIPは一覧にだけ表示します。", "Turn on Globe and choose Details / Mode → Connections (TCP). This works as a standard user. Cyan dots group established connections by remote IP. Select a peer for its connection count and ports. LAN and unresolved addresses appear only in the list.")),
            (UiLang.T("05  遮断・失敗の記録を見る", "05  View blocks and failed logons"), UiLang.T("「遮断・失敗」でWindowsの受信遮断・ログオン失敗を確認できます。権限が必要な場合は「初回設定」で専用リーダーを登録し、「リーダー解除」で元に戻せます。両モードで地理データを共用します。切替時と手動操作時に更新し、詳細画面では30秒ごとの更新も選べます。モードだけを記憶し、接続履歴は保存しません。", "Choose Blocks / Failures for Windows records of inbound blocks and failed logons. If needed, use Set up reader once and Remove reader to undo it. Both modes share offline location data. Switch modes or refresh manually, or choose 30-second updates in Details. Globe remembers the mode without saving connection history.")));

        var layout = new DockPanel();
        var heading = Retro.Label(UiLang.T("GCM-90   /   使い方", "GCM-90   /   GUIDE"), Retro.Cyan, 18);
        DockPanel.SetDock(heading, Dock.Top); layout.Children.Add(heading);
        var close = Retro.Button(UiLang.T("閉じる", "Close"), UiLang.T("元の画面に戻る（Esc）", "Return to the previous screen (Esc)"), Close);
        close.HorizontalAlignment = HorizontalAlignment.Right; close.MinWidth = 90;
        DockPanel.SetDock(close, Dock.Bottom); layout.Children.Add(close);
        topics.Margin = new Thickness(0, 8, 0, 8); layout.Children.Add(topics);
        Content = new Border { Background = Retro.Background, Padding = new Thickness(14), Child = layout };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
    }

    void AddPage(string tab, string title, params (string Heading, string Text)[] steps)
    {
        var body = Retro.Col(Retro.Label(title, Retro.Green, 17));
        foreach (var step in steps)
        {
            var label = Retro.Label(step.Heading, Retro.Cyan, 14);
            label.Margin = new Thickness(3, 12, 3, 2);
            body.Children.Add(label);
            body.Children.Add(Retro.Label(step.Text, Retro.Text, 14));
        }
        topics.Items.Add(new TabItem { Header = tab, Padding = new Thickness(10, 5, 10, 5),
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } });
    }
}
