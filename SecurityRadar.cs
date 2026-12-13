using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace TokuControl;

internal enum RadarSource { Defender, Firewall, RunKeys, StartupFolders, Services, ScheduledTasks, Authentication, Tcp, Udp, DefenderHistory }
internal enum RadarCoverage { Complete, Partial, Unavailable, Cancelled }
internal enum RadarSignal { Observed, Review, Unknown, NotCompared }
internal sealed record RadarOwner(int Pid, string? Name);
internal sealed record RadarRow(string Key, string Label, string Value, RadarOwner? Owner = null, DateTimeOffset? RecordedAt = null, DateTimeOffset? DetectedAt = null);
internal sealed record RadarRead(RadarSource Source, RadarCoverage Coverage, DateTimeOffset CapturedAt, string Note, RadarRow[] Rows);
internal sealed record RadarAssessment(RadarSignal Signal, string Summary, string Explanation);
internal sealed record RadarChange(string Kind, string Name, string Before, string After);
internal sealed record RadarTechnique(string Id, string Title, RadarSource[] Sources, string Explanation, string Url);

internal static class RadarKnowledge
{
    public static readonly RadarSource[] Persistence = [RadarSource.RunKeys, RadarSource.StartupFolders, RadarSource.Services, RadarSource.ScheduledTasks];
    public static readonly RadarTechnique[] Techniques =
    [
        new("T1685", UiLang.T("保護機能の妨害", "Protection interference"), [RadarSource.Defender], UiLang.T("Defender の設定状態を確認。回避や改ざんの実行を検出するものではありません。", "Checks Defender settings. It does not detect attempts to evade or tamper with protection."), "https://attack.mitre.org/techniques/T1685/"),
        new("T1686", UiLang.T("ファイアウォールの変更", "Firewall changes"), [RadarSource.Firewall], UiLang.T("各プロファイルの有効状態。許可ルールや実際の到達可能性は未検証です。", "Shows which profiles are enabled. Allow rules and actual reachability are not tested."), "https://attack.mitre.org/techniques/T1686/"),
        new("T1547.001", UiLang.T("ログオン時の自動起動", "Logon startup"), [RadarSource.RunKeys, RadarSource.StartupFolders], UiLang.T("Run / RunOnce と Startup の変化を比較。正規インストール・更新でも変わります。", "Compares Run / RunOnce and Startup changes. Routine installs and updates may change them."), "https://attack.mitre.org/techniques/T1547/001/"),
        new("T1543.003", UiLang.T("Windows サービス", "Windows services"), [RadarSource.Services], UiLang.T("実行パス・起動方式・実行アカウントの差分。サービスの存在だけでは悪性と判断しません。", "Compares paths, startup types and accounts. The presence of a service alone does not indicate a threat."), "https://attack.mitre.org/techniques/T1543/003/"),
        new("T1053.005", UiLang.T("スケジュールされたタスク", "Scheduled tasks"), [RadarSource.ScheduledTasks], UiLang.T("取得できたタスク定義を比較。権限で見えないタスクが残る可能性があります。", "Compares available task definitions. Permissions may hide some tasks."), "https://attack.mitre.org/techniques/T1053/005/"),
        new("T1110", UiLang.T("認証試行の確認", "Authentication"), [RadarSource.Authentication], UiLang.T("直近24時間の4624・4625・1102。失敗は入力ミスや古い保存資格情報でも発生します。", "Events 4624, 4625 and 1102 from the last 24 hours. Typos and old saved credentials can cause failures."), "https://attack.mitre.org/techniques/T1110/"),
        new("T1071", UiLang.T("通信の手がかり", "Network activity"), [RadarSource.Tcp, RadarSource.Udp], UiLang.T("現在のTCP接続とUDP待受。通信内容・C2・情報流出・アプリ層プロトコルは判定しません。", "Shows current TCP connections and UDP listeners. Does not identify content, C2, data leaks or application protocols."), "https://attack.mitre.org/techniques/T1071/")
    ];
    public static string Title(RadarSource source) => source switch
    {
        RadarSource.Defender => "Windows Defender", RadarSource.Firewall => "Windows Firewall",
        RadarSource.RunKeys => "Run / RunOnce", RadarSource.StartupFolders => "Startup folders",
        RadarSource.Services => "Services", RadarSource.ScheduledTasks => "Scheduled tasks",
        RadarSource.Authentication => "Authentication / 24h", RadarSource.Tcp => "TCP connections", RadarSource.Udp => "UDP endpoints",
        RadarSource.DefenderHistory => UiLang.T("Defender 検出履歴 / 24h", "Defender detections / 24h"), _ => throw new ArgumentOutOfRangeException(nameof(source))
    };
    public static string NextCheck(RadarSource source, RadarSignal signal)
    {
        string check = source switch
        {
            RadarSource.Defender => UiLang.T("Windows セキュリティで使用中の保護プロバイダー、リアルタイム保護、定義ファイルの更新日時を確認する。他社製AVを使用中なら、その製品の保護状態も確かめる。", "In Windows Security, check the active protection provider, real-time protection and definition update time. If you use another antivirus, check its status too."),
            RadarSource.Firewall => UiLang.T("Windows セキュリティの「ファイアウォールとネットワーク保護」で使用中のプロファイルを確認し、対応する Domain・Private・Public の有効状態を照合する。組織管理の端末では管理方針も確かめる。", "In Windows Security, open Firewall & network protection. Match the active profile to its Domain, Private or Public setting. On managed devices, check your organization's policy too."),
            RadarSource.RunKeys => UiLang.T("Run / RunOnce の値名と登録コマンドのパス・引数を、最近インストールまたは更新したアプリと照合する。見覚えのないコマンドは実行せず、保護の履歴を確認する。", "Compare Run / RunOnce names, command paths and arguments with recently installed or updated apps. Leave unknown commands unexecuted and check Protection history."),
            RadarSource.StartupFolders => UiLang.T("自分用・全ユーザー用のどちらの Startup フォルダーかを確かめ、ファイル名を最近追加したアプリと照合する。ショートカットのハッシュが示すのはショートカット自体の内容。", "Check whether the Startup folder is for you or all users. Compare names with recent installations. A shortcut hash describes the shortcut itself."),
            RadarSource.Services => UiLang.T("「サービス」のプロパティで実行パス・起動方式・実行アカウントを確認し、そのサービスを登録したソフトの設定と照合する。", "In Services, open Properties and compare the executable path, startup type and account with the software that registered the service."),
            RadarSource.ScheduledTasks => UiLang.T("タスク スケジューラで同じフォルダーのタスクを探し、「操作」の内容を作成元のソフトと照合する。「プログラムの開始」ならパスと引数を確認する。", "Locate the task in its Task Scheduler folder. Check Actions against the original software. For Start a program, review the path and arguments."),
            RadarSource.Authentication => UiLang.T("4625 はログオン失敗。時刻・アカウント・ログオン種別を自分の操作と照合する。4624 の種別10はリモート対話ログオン。心当たりがなければ、その時間帯のリモート利用を確認する。1102 はセキュリティ監査ログの消去。自分や管理者がその時刻に消去したか確認する。", "Event 4625 is a failed logon. Compare the time, account and type with your activity. Event 4624 type 10 is a remote interactive logon. Check remote use at that time. Event 1102 indicates that the audit log was cleared. Verify whether you or an administrator cleared it."),
            RadarSource.DefenderHistory => UiLang.T("Windows セキュリティの「保護の履歴」で検出名・時刻・対処結果を照合する。通信一覧は今回の手動取得時点の観測。検出時の通信履歴や、その後の対処結果は取得していません。", "Check the name, time and response in Windows Security under Protection history. Connection lists are manual snapshots. They do not show traffic at detection time or actions taken later."),
            RadarSource.Tcp => UiLang.T("接続先と状態を読み、PID とプロセス名をタスク マネージャーの「詳細」で照合する。自分で開いたアプリを通常終了して READ / REFRESH で変化を確認する。海外IPへの接続だけで攻撃と判断しない。", "Check the destination and state. Match the PID and process name in Task Manager under Details. Close your app normally and click READ / REFRESH to compare. A foreign IP alone does not indicate an attack."),
            RadarSource.Udp => UiLang.T("UDP の待受ポートと PID を確認し、所有プロセスをタスク マネージャーで照合する。通信相手や転送内容はこの一覧では分からない。", "Match the UDP listening port and PID to the owner in Task Manager. These entries do not show peers or transferred data."),
            _ => UiLang.T("取得元と確認できた範囲を確認する。", "Review the source and its coverage.")
        };
        string context = signal switch
        {
            RadarSignal.Unknown => UiLang.T("取得できなかった範囲は未確認。取得済みの行があれば、取得時刻・理由と合わせて読む。", "Unavailable data remains unknown. Check any available rows with their capture times and reasons."),
            RadarSignal.NotCompared => UiLang.T("初回一覧は未比較。永続化の4情報源をすべて取得して内容を確認したら、SET REFERENCE で基準に固定し、同じ起動中に再取得して比べる。", "The first list has no reference. Review all four startup sources, click SET REFERENCE and refresh in the same session to compare."),
            RadarSignal.Review when Persistence.Contains(source) => UiLang.T("BEFORE / AFTER を直前のインストールや更新と照合する。構成の変更だけでは侵入は確定しない。", "Compare BEFORE and AFTER with recent installations or updates. Configuration changes alone do not prove intrusion."),
            RadarSignal.Review => UiLang.T("要確認となった項目を、自分の操作や端末の管理方針と照合する。", "Check flagged items against your own activity and device management policy."),
            _ => ""
        };
        return context.Length == 0 ? check : context + Environment.NewLine + check;
    }
    public static string Coverage(RadarCoverage value) => value switch
    { RadarCoverage.Complete => UiLang.T("取得済み / 対象範囲内", "Complete within scope"), RadarCoverage.Partial => UiLang.T("一部のみ取得", "Partial"), RadarCoverage.Cancelled => UiLang.T("中止", "Cancelled"), _ => UiLang.T("取得できず", "Unavailable") };
    public static string Signal(RadarSignal value) => value switch
    { RadarSignal.Observed => UiLang.T("OBSERVED / 観測", "OBSERVED"), RadarSignal.Review => UiLang.T("REVIEW / 要確認", "REVIEW"), RadarSignal.NotCompared => UiLang.T("NO REFERENCE / 未比較", "NO REFERENCE"), _ => UiLang.T("UNKNOWN / 未確認", "UNKNOWN") };
}

internal static class RadarAnalysis
{
    public static string NetworkOwnerSummary(RadarRead? tcp, RadarRead? udp)
    {
        static string Scope(RadarRead? read) => read == null ? UiLang.T("未取得", "Not read") :
            $"{RadarKnowledge.Coverage(read.Coverage)} {read.CapturedAt.ToLocalTime():HH:mm:ss}";
        var text = new StringBuilder(UiLang.T("TCP・UDP の所有プロセス照合", "TCP / UDP process comparison")).AppendLine()
            .AppendLine($"TCP: {Scope(tcp)} / UDP: {Scope(udp)}");
        if (tcp?.Coverage != RadarCoverage.Complete || udp?.Coverage != RadarCoverage.Complete)
            return text.Append(UiLang.T("照合保留。両方の一覧を取得した後に照合できます。", "Comparison pending. Read both lists first.")).ToString();

        var rows = tcp.Rows.Select(row => (row.Owner, Tcp: true))
            .Concat(udp.Rows.Select(row => (row.Owner, Tcp: false))).ToArray();
        int unidentified = rows.Count(r => r.Owner is not { Pid: > 0 } || string.IsNullOrWhiteSpace(r.Owner.Name));
        int conflicts = 0, matches = 0;
        const int displayLimit = 20;
        foreach (var group in rows.Where(r => r.Owner is { Pid: > 0 }).GroupBy(r => r.Owner!.Pid).OrderBy(g => g.Key))
        {
            int tcpCount = group.Count(r => r.Tcp), udpCount = group.Count() - tcpCount;
            if (tcpCount == 0 || udpCount == 0) continue;
            var names = group.Select(r => r.Owner!.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (names.Length > 1) { conflicts++; continue; }
            if (group.Any(r => string.IsNullOrWhiteSpace(r.Owner!.Name))) continue;
            matches++;
            if (matches <= displayLimit)
                text.AppendLine((UiLang.En ? $"PID {group.Key} / {names[0]}   TCP rows: {tcpCount} · UDP rows: {udpCount}" : $"PID {group.Key} / {names[0]}　TCP {tcpCount} 行・UDP {udpCount} 行"));
        }
        if (matches == 0) text.AppendLine(UiLang.T("照合できた行に PID・名前の一致なし。", "No matching PID and name among comparable rows."));
        if (matches > displayLimit) text.AppendLine((UiLang.En ? $"Showing the first {displayLimit} of {matches} matches." : $"一致 {matches} 件のうち先頭 {displayLimit} 件を表示。"));
        if (conflicts > 0) text.AppendLine((UiLang.En ? $"Excluded due to different names for the same PID: {conflicts}." : $"同じ PID で名前が異なるため除外: {conflicts} 件。"));
        if (unidentified > 0) text.AppendLine((UiLang.En ? $"Rows without a valid PID or name: {unidentified}." : $"有効な PID または名前が得られなかった行: {unidentified} 件。"));
        return text.Append(UiLang.T("TCP と UDP は別々の時点の観測です。PID は再利用されます。一致だけでは同じプロセスの実体、通信相手、侵入の有無は確定できません。", "TCP and UDP are sampled separately. PIDs may be reused. A match alone cannot confirm a process instance, its peer or an intrusion.")).ToString();
    }

    public static RadarChange[] Compare(RadarRead reference, RadarRead current)
    {
        // Never turn missing or truncated observations into removals.
        if (reference.Source != current.Source || reference.Coverage != RadarCoverage.Complete || current.Coverage != RadarCoverage.Complete) return [];
        var before = reference.Rows.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
        var after = current.Rows.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
        return before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            .Select(key => !before.TryGetValue(key, out var old) ? new RadarChange("ADDED", after[key].Label, "", after[key].Value)
                : !after.TryGetValue(key, out var next) ? new RadarChange("REMOVED", old.Label, old.Value, "")
                : old.Value != next.Value ? new RadarChange("CHANGED", next.Label, old.Value, next.Value) : null)
            .OfType<RadarChange>().ToArray();
    }
    public static RadarAssessment Assess(RadarRead read, RadarRead? reference = null)
    {
        if (read.Source == RadarSource.DefenderHistory && (read.Coverage == RadarCoverage.Complete || (read.Coverage == RadarCoverage.Partial && read.Rows.Length > 0)))
            return new(read.Rows.Length > 0 ? RadarSignal.Review : RadarSignal.Observed,
                (UiLang.En ? $"Detection records read: {read.Rows.Length} / {RadarKnowledge.Coverage(read.Coverage)}" : $"読み取れた検出記録 {read.Rows.Length} 件 / {RadarKnowledge.Coverage(read.Coverage)}"),
                UiLang.T("記録時刻が直近24時間の Defender イベント1116。ログの保持範囲・現在の感染や保護状態は分かりません。", "Defender event 1116 recorded within 24 hours. Log retention, current infection and protection status are unknown."));
        if (read.Coverage != RadarCoverage.Complete) return new(RadarSignal.Unknown, RadarKnowledge.Coverage(read.Coverage), read.Note + UiLang.T(" 取得できた行があっても全体の安全性や削除は判断できません。", " Available rows do not establish overall safety or removal."));
        if (RadarKnowledge.Persistence.Contains(read.Source))
        {
            if (reference == null) return new(RadarSignal.NotCompared, (UiLang.En ? $"{read.Rows.Length} entries / No reference" : $"{read.Rows.Length} 件 / 比較基準なし"), UiLang.T("初回一覧は侵入の証拠ではありません。内容を確認して、このセッションの比較基準に固定できます。", "The first list does not prove intrusion. Review it before using it as a reference for this session."));
            var changes = Compare(reference, read);
            return new(changes.Length > 0 ? RadarSignal.Review : RadarSignal.Observed, (UiLang.En ? $"{changes.Length} changes / {read.Rows.Length} current entries" : $"{changes.Length} 件の変化 / {read.Rows.Length} 件の現状"), UiLang.T("比較基準からの構成変化です。正規の更新でも発生します。変化なしでも安全の証明にはなりません。", "Changes since the reference may result from normal updates. No changes does not guarantee safety."));
        }
        var values = read.Rows.ToDictionary(r => r.Key, r => r.Value, StringComparer.OrdinalIgnoreCase);
        if (read.Source == RadarSource.Defender)
        {
            string[] required = ["AMServiceEnabled", "AntivirusEnabled", "RealTimeProtectionEnabled", "BehaviorMonitorEnabled", "IsTamperProtected"];
            bool missing = required.Any(k => !values.TryGetValue(k, out var v) || !bool.TryParse(v, out _));
            bool disabled = required.Any(k => values.TryGetValue(k, out var v) && bool.TryParse(v, out var b) && !b);
            return new(disabled ? RadarSignal.Review : missing ? RadarSignal.Unknown : RadarSignal.Observed,
                disabled ? UiLang.T("無効の項目あり / 設定を確認", "Disabled items / Check settings") : missing ? UiLang.T("一部の保護状態が不明", "Some protection states unknown") : UiLang.T("照会した保護項目は有効", "Queried protections enabled"),
                UiLang.T("Defender の報告値です。他社AV・パッシブモード・組織ポリシーも確認してください。回避耐性や未感染を保証しません。", "Reported by Defender. Check other antivirus, passive mode and organization policies too. This cannot guarantee protection against evasion or rule out infection."));
        }
        if (read.Source == RadarSource.Firewall)
        {
            bool missing = new[] { "Domain", "Private", "Public" }.Any(k => !values.TryGetValue(k, out var v) || v is not ("True" or "False"));
            bool disabled = values.Values.Contains("False");
            return new(disabled ? RadarSignal.Review : missing ? RadarSignal.Unknown : RadarSignal.Observed,
                disabled ? UiLang.T("無効のプロファイルあり", "Some profiles disabled") : missing ? UiLang.T("プロファイル状態が不明", "Unknown profile status") : UiLang.T("3プロファイル有効", "All three profiles enabled"),
                UiLang.T("ActiveStore のプロファイル設定です。現在使われていないプロファイルも含みます。許可ルール・外部からの到達性は未検証です。", "ActiveStore includes inactive profiles. Allow rules and external reachability are untested."));
        }
        if (read.Source == RadarSource.Authentication)
        {
            int failures = read.Rows.Count(r => r.Label.StartsWith("4625 /", StringComparison.Ordinal));
            int cleared = read.Rows.Count(r => r.Label.StartsWith("1102 /", StringComparison.Ordinal));
            return new(failures > 0 || cleared > 0 ? RadarSignal.Review : RadarSignal.Observed, (UiLang.En ? $"Failed logons: {failures} / Audit log cleared: {cleared} / Events: {read.Rows.Length}" : $"ログオン失敗 {failures} 件 / 監査ログ消去 {cleared} 件 / 対象イベント {read.Rows.Length} 件"),
                UiLang.T("24時間の取得範囲のみ。ログオン成功は侵入を意味せず、失敗は入力ミス等でも発生します。監査設定・ログ保持の完全性は未確認。0件は攻撃なしを意味しません。", "Last 24 hours only. Successful logons do not imply intrusion. Typos can cause failures. Audit settings and retention are unverified. Zero events cannot rule out attacks."));
        }
        return new(RadarSignal.Observed, (UiLang.En ? $"{read.Rows.Length} entries / Connections or listeners at refresh" : $"{read.Rows.Length} 件 / 更新時点の接続・待受"), UiLang.T("接続先やポートだけでは悪性判定できません。待受は外部から接続可能という意味ではありません。PIDは再利用され、プロセス情報が取得できない場合もあります。", "Endpoints or ports alone do not prove a threat. Listening does not imply external access. PIDs may be reused and process data may be unavailable."));
    }
}

internal interface IRadarProbe { Task<RadarRead> ReadAsync(RadarSource source, CancellationToken cancellation); }

internal sealed class RadarSession(IRadarProbe probe)
{
    public Dictionary<RadarSource, RadarRead> Current { get; } = new();
    public Dictionary<RadarSource, RadarRead> Reference { get; } = new();
    public bool Busy { get; private set; }
    public event Action? Changed;
    public bool SetReference()
    {
        if (Busy || !RadarKnowledge.Persistence.All(s => Current.TryGetValue(s, out var r) && r.Coverage == RadarCoverage.Complete)) return false;
        Reference.Clear();
        foreach (var source in RadarKnowledge.Persistence) Reference[source] = Current[source];
        Changed?.Invoke();
        return true;
    }
    public async Task RefreshAsync(CancellationToken cancellation)
    {
        if (Busy) return;
        Busy = true;
        // Discard prior current observations on refresh, retaining the explicit reference only.
        Current.Clear();
        Changed?.Invoke();
        try
        {
            foreach (var source in Enum.GetValues<RadarSource>())
            {
                RadarRead read;
                try { read = await probe.ReadAsync(source, cancellation); }
                catch (OperationCanceledException) { read = new(source, RadarCoverage.Cancelled, DateTimeOffset.Now, UiLang.T("ユーザーが取得を中止しました。", "Read cancelled by user."), []); }
                catch (Exception ex) { read = new(source, RadarCoverage.Unavailable, DateTimeOffset.Now, UiLang.T("取得失敗: ", "Read failed: ") + ex.GetType().Name, []); }
                Current[source] = read; Changed?.Invoke();
            }
        }
        finally { Busy = false; Changed?.Invoke(); }
    }
}

internal sealed class WindowsRadarProbe : IRadarProbe
{
    internal const int MaxOutputChars = 4 * 1024 * 1024;
    static readonly string Script = ReadScript();
    static string ReadScript()
    {
        using var stream = typeof(WindowsRadarProbe).Assembly.GetManifestResourceStream("TokuControl.SecurityRadarProbe.ps1")!;
        using var reader = new StreamReader(stream); return reader.ReadToEnd();
    }
    internal static ProcessStartInfo StartInfo(RadarSource source)
    {
        if (!Enum.IsDefined(source)) throw new ArgumentOutOfRangeException(nameof(source));
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        var command = "$source = '" + source + "'\n" + Script;
        // ArgumentList quotes the fixed command; no shell or user text is interpolated.
        // Leave space for worst-case Windows argument quoting, including CRLF checkouts.
        if (command.Length > 15000) throw new InvalidDataException("Probe command exceeds Windows argument budget");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command }) psi.ArgumentList.Add(argument);
        // Only OS module locations: user/working-directory modules must not shadow read cmdlets.
        psi.Environment["PSModulePath"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "Modules");
        psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return psi;
    }
    internal static async Task<string> BoundedReadAsync(StreamReader reader, int limit, CancellationToken token)
    {
        var text = new StringBuilder(); var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token)) > 0)
        { if (text.Length + count > limit) throw new InvalidDataException("OutputLimit"); text.Append(buffer, 0, count); }
        return text.ToString();
    }
    public async Task<RadarRead> ReadAsync(RadarSource source, CancellationToken cancellation)
    {
        if (cancellation.IsCancellationRequested) return new(source, RadarCoverage.Cancelled, DateTimeOffset.Now, UiLang.T("ユーザーが取得を中止しました。", "Read cancelled by user."), []);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var process = new Process { StartInfo = StartInfo(source) };
        try
        {
            if (!process.Start()) throw new IOException("StartFailed");
            var stdout = BoundedReadAsync(process.StandardOutput, MaxOutputChars, timeout.Token);
            var stderr = BoundedReadAsync(process.StandardError, 65536, timeout.Token);
            // A fault cancels both readers and the process wait so a full pipe cannot hang the scan.
            _ = stdout.ContinueWith(_ => timeout.Cancel(), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            _ = stderr.ContinueWith(_ => timeout.Cancel(), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            var exit = process.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(stdout, stderr, exit);
            if (process.ExitCode != 0) return new(source, RadarCoverage.Unavailable, DateTimeOffset.Now, UiLang.T("PowerShellが取得を完了できませんでした (exit ", "PowerShell read failed (exit ") + process.ExitCode + UiLang.T(")。権限やOSポリシーは変更していません。", "). Permissions and OS policy are unchanged."), []);
            return Parse(source, await stdout);
        }
        catch (OperationCanceledException)
        { return new(source, cancellation.IsCancellationRequested ? RadarCoverage.Cancelled : RadarCoverage.Unavailable, DateTimeOffset.Now, cancellation.IsCancellationRequested ? UiLang.T("ユーザーが取得を中止しました。", "Read cancelled by user.") : UiLang.T("取得タイムアウト (20秒)。", "Read timed out (20 s)."), []); }
        catch (Exception ex)
        { return new(source, RadarCoverage.Unavailable, DateTimeOffset.Now, UiLang.T("取得失敗: ", "Read failed: ") + ex.GetType().Name + UiLang.T("。権限の追加や設定変更はしていません。", ". No privileges added or settings changed."), []); }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }
    }
    internal static RadarRead Parse(RadarSource source, string json)
    {
        if (json.Length > MaxOutputChars) throw new InvalidDataException("OutputLimit");
        using var doc = JsonDocument.Parse(json); var root = doc.RootElement;
        var coverageText = root.GetProperty("State").GetString();
        if (!Enum.GetNames<RadarCoverage>().Contains(coverageText) || !Enum.TryParse<RadarCoverage>(coverageText, out var coverage)) throw new InvalidDataException("Coverage");
        var time = root.GetProperty("CapturedAt").GetDateTimeOffset();
        var note = root.GetProperty("Note").GetString() ?? "";
        var rows = root.GetProperty("Rows").EnumerateArray().Select(r => new RadarRow(
            r.GetProperty("Key").GetString()!, r.GetProperty("Label").GetString()!, r.GetProperty("Value").GetString()!,
            r.TryGetProperty("Owner", out var owner) ? owner.Deserialize<RadarOwner>() : null,
            r.TryGetProperty("RecordedAt", out var recorded) ? recorded.GetDateTimeOffset() : null,
            r.TryGetProperty("DetectedAt", out var detected) ? detected.GetDateTimeOffset() : null)).ToArray();
        if (rows.Length > 2000 || rows.Any(r => string.IsNullOrEmpty(r.Key) || r.Label == null || r.Value == null) || rows.Select(r => r.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows.Length) throw new InvalidDataException("Rows");
        return new(source, coverage, time, note, rows);
    }
}
