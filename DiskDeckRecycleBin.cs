using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using static TokuControl.UiLang;

namespace TokuControl;

internal readonly record struct BinInfo(long Count, long Bytes, string VolumeId);

internal interface IDriveRecycleBin
{
    string VolumeId(string drive);
    BinInfo Query(string drive);
    void EmptyConfirmed(nint owner, string drive, string volumeId);
}

internal sealed class WindowsDriveRecycleBin : IDriveRecycleBin
{
    // Windows x64 shellapi.h uses natural alignment for the two 64-bit fields.
    [StructLayout(LayoutKind.Sequential)]
    struct QueryInfo { public uint Size; public long Bytes, Count; }

    internal static bool ShellLayoutMatchesX64 => Marshal.SizeOf<QueryInfo>() == 24 &&
        Marshal.OffsetOf<QueryInfo>(nameof(QueryInfo.Bytes)) == 8 &&
        Marshal.OffsetOf<QueryInfo>(nameof(QueryInfo.Count)) == 16;

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern bool GetVolumeNameForVolumeMountPointW(string root, [Out] StringBuilder volume, uint capacity);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBinW(string root, ref QueryInfo info);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int SHEmptyRecycleBinW(nint owner, string root, uint flags);

    internal static bool IsDriveRoot(string? root) =>
        root is { Length: 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':' && root[2] == '\\';

    public string VolumeId(string root)
    {
        // An empty or null Shell path would target ALL drives. Never fall back to it.
        if (!IsDriveRoot(root) || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new IOException();
        // A drive letter can be reassigned while the confirmation dialog is open.
        var volume = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPointW(root, volume, (uint)volume.Capacity) || volume.Length == 0)
            throw new IOException();
        return volume.ToString();
    }

    public BinInfo Query(string drive)
    {
        if (!ShellLayoutMatchesX64) throw new IOException();
        var id = VolumeId(drive);
        var info = new QueryInfo { Size = (uint)Marshal.SizeOf<QueryInfo>() };
        if (SHQueryRecycleBinW(drive, ref info) != 0 || info.Count < 0 || info.Bytes < 0)
            throw new IOException();
        if (VolumeId(drive) != id) throw new IOException();
        return new(info.Count, info.Bytes, id);
    }

    public void EmptyConfirmed(nint owner, string drive, string volumeId)
    {
        if (VolumeId(drive) != volumeId) throw new IOException();
        // The owned dialog below has already obtained explicit, drive-specific consent.
        const uint NoSecondConfirmation = 0x00000001;
        if (owner == 0 || SHEmptyRecycleBinW(owner, drive, NoSecondConfirmation) != 0)
            throw new IOException();
    }
}

internal sealed partial class DiskDeckWindow
{
    string? ScanVolume(string folder)
    {
        // A volume without a stable ID may still be mapped, never emptied.
        string? drive = Path.GetPathRoot(folder);
        if (recycleBin == null || !WindowsDriveRecycleBin.IsDriveRoot(drive)) return null;
        try { return recycleBin.VolumeId(drive!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    string? BinDrive()
    {
        if (recycleBin == null || snapshot is not { Demo: false }) return null;
        string? drive = Path.GetPathRoot(snapshot.Root.Name);
        return WindowsDriveRecycleBin.IsDriveRoot(drive) ? drive : null;
    }

    void UpdateBinButton()
    {
        string? drive = BinDrive();
        emptyBin.Visibility = drive == null ? Visibility.Collapsed : Visibility.Visible;
        emptyBin.IsEnabled = drive != null && snapshot?.ScanVolumeId != null &&
            request == null && !opening && !itemBusy && !handlingBin && !closed;
        if (drive == null) return;
        string label = drive[..2] + T(" ごみ箱を空に…", " EMPTY BIN…");
        emptyBin.Content = label;
        AutomationProperties.SetName(emptyBin, label);
    }

    void ReviewBin()
    {
        if (closed || handlingBin || opening || request != null || !emptyBin.IsVisible || !emptyBin.IsEnabled ||
            recycleBin == null || snapshot == null || BinDrive() is not string drive) return;

        var source = snapshot;
        handlingBin = true;
        UpdateBinButton();
        void Notice(string text, bool warning = false)
        {
            Footer.Text = text;
            Footer.ToolTip = text;
            Footer.Foreground = warning ? Retro.Amber : Retro.Green;
        }
        try
        {
            if (source.ScanVolumeId is not string id || recycleBin.VolumeId(drive) != id)
            {
                Notice(T("ドライブが変わりました。再解析してください。", "Drive changed. Scan again."), true);
                return;
            }
            BinInfo info = recycleBin.Query(drive);
            if (info.VolumeId != id) throw new IOException();
            if (info.Count == 0)
            {
                Notice(T($"{drive} のごみ箱は空です", $"Recycle Bin on {drive} is empty"));
                return;
            }
            var dialog = new RecycleBinDialog(this, drive, info);
            if (dialog.ShowDialog() != true || closed || snapshot != source || request != null || opening ||
                BinDrive() != drive) return;
            if (recycleBin.Query(drive) != info)
            {
                Notice(T("ごみ箱の内容が変わりました。もう一度確認してください。",
                    "Recycle Bin contents changed. Review again."), true);
                return;
            }
            recycleBin.EmptyConfirmed(new WindowInteropHelper(this).Handle, drive, id);
            if (!closed && snapshot == source && request == null)
                PendingScan = Load(source.Root.Name, T($"{drive} のごみ箱を空にしました", $"Emptied Recycle Bin on {drive}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            Notice(T($"{drive} のごみ箱の操作を完了できませんでした。Windows で確認してください。",
                $"Could not complete the Recycle Bin operation on {drive}. Check in Windows."), true);
        }
        finally { handlingBin = false; UpdateBinButton(); }
    }
}

internal sealed class RecycleBinDialog : Window
{
    internal readonly Button CancelAction, DeleteAction;

    internal RecycleBinDialog(Window owner, string drive, BinInfo info)
    {
        Owner = owner;
        Title = T("GCM-90  /  ごみ箱", "GCM-90  /  RECYCLE BIN");
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 450;
        SizeToContent = SizeToContent.Height;
        FontFamily = owner.FontFamily;
        Background = Retro.Background;
        string volume = drive[..2];
        var scope = Retro.Label(T($"{volume} ドライブのごみ箱を空にしますか？", $"Empty the Recycle Bin on drive {volume}?"), Retro.Text, 16);
        var summary = Retro.Label(T($"{info.Count:N0} 件", info.Count == 1 ? "1 item" : $"{info.Count:N0} items") +
            "   /   " + DiskItem.FormatBytes(info.Bytes), Retro.Cyan, 18);
        var warning = Retro.Label(T("このドライブのごみ箱にある全項目を完全に削除します。選択中のフォルダー以外の項目も対象です。元に戻せません。",
            "Permanently delete all items in this drive’s Recycle Bin, including items from outside the selected folder. This cannot be undone."), Retro.Amber, 13);
        CancelAction = Retro.Button(T("キャンセル", "CANCEL"), "Esc", () => DialogResult = false);
        CancelAction.IsCancel = true;
        CancelAction.IsDefault = true;
        DeleteAction = Retro.Button(T("完全に削除", "DELETE PERMANENTLY"), warning.Text, () => DialogResult = true);
        DeleteAction.Foreground = Retro.Red;
        var buttons = Retro.Row(DeleteAction, CancelAction);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 12, 0, 0);
        Content = Retro.Box("GCM-90   /   RECYCLE BIN", new Border { Padding = new Thickness(7), Child = Retro.Col(scope, summary, warning, buttons) });
        Loaded += (_, _) => CancelAction.Focus();
    }
}
