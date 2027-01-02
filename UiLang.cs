using System.Diagnostics;
using System.Globalization;

namespace TokuControl;

// Only presentation follows the UI language. Keep thread culture, identifiers,
// saved state, file names and user-provided text independent of this preference.
internal static class UiLang
{
    internal static bool En { get; private set; }
    internal static string Code => En ? "en" : "ja";
    internal static string T(string ja, string en) => En ? en : ja;
    // Only fixed console commands go through this table. Launcher IDs and
    // arguments stay invariant, even when a button caption is translated.
    internal static string Caption(string command) => En ? command : command switch
    {
        "+ local options" => "+ ホーム",
        "+ devices" => "+ ドライブ",
        "+ audio" => "+ 音量・出力",
        "+ clock module" => "+ 時計",
        "+ system pulse" => "+ システム情報",
        "+ monitor deck" => "+ モニター",
        "+ file deck" => "+ FILE DECK",
        "+ disk deck" => "+ DISK DECK",
        "+ security radar" => "+ セキュリティ",
        "+ intel stream" => "+ ニュース",
        "+ launcher" => "+ ランチャー",
        "EDIT HOME" => "並べ替え",
        "RESET ORDER" => "配置を戻す",
        "DONE" => "完了",
        "+ CRT settings" => "+ CRT設定",
        "+ updates" => "+ 更新",
        "EJECT" => "取り出す",
        "CLOSE" => "閉じる",
        "SCAN" => "再検出",
        "SET OUTPUT" => "出力を切替",
        "MUTE" => "消音",
        "UNMUTE" => "消音解除",
        "UP" => "上げる",
        "DOWN" => "下げる",
        "RESTORE" => "初期化",
        "DIM" => "減光",
        "CLEAR" => "消去",
        "SAVE" => "保存",
        "PAUSE" => "追従停止",
        "FOLLOW" => "追従再開",
        "EXPLORER" => "エクスプローラー",
        "NOTEPAD" => "メモ帳",
        "CALC" => "電卓",
        "TASK MANAGER" => "タスク管理",
        "CONTROL PANEL" => "コントロールパネル",
        "TASK SCHEDULER" => "タスク設定",
        "STARTUP APPS" => "スタートアップ",
        "COMMAND PROMPT" => "コマンドプロンプト",
        _ => command
    };

    internal static void Initialize(string code)
    {
        En = code == "en";
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(En ? "en-US" : "ja-JP");
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
    }

    internal static ProcessStartInfo RestartInfo(string executable, string dataDir, bool preview)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false };
        info.ArgumentList.Add("--data-dir");
        info.ArgumentList.Add(dataDir);
        if (preview) info.ArgumentList.Add("--preview");
        return info;
    }
}
