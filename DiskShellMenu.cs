using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using static TokuControl.UiLang;

namespace TokuControl;

// Keep the shell objects, PIDLs and HWND hook scoped to one modal popup on
// the WPF STA. No shell handler is created during a scan, selection or hover.
internal static class DiskShellMenu
{
    internal enum Action { Cancel, Open, Preview, Associated, Locate, Cut, Copy, Recycle, Refresh }
    const uint First = 1, Last = 0x6fff, Extra = 0x7000;
    const uint Separator = 0x800, Disabled = 0x3;
    const uint ReturnCommand = 0x100, RightButton = 2;
    static readonly Guid ShellItemId = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    static readonly Guid ShellUi = new("3981E225-F559-11D3-8E3A-00C04F6837D5");
    static readonly Guid MenuId = new("000214E4-0000-0000-C000-000000000046");

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(nint context, in Guid handler, in Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(nuint id, uint flags, nint reserved, nint buffer, uint length);
    }

    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        void Slot3(); void Slot4(); void Slot5();
        [PreserveSig] int HandleMenuMsg(uint msg, nint wParam, nint lParam);
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu3
    {
        void Slot3(); void Slot4(); void Slot5(); void Slot6();
        [PreserveSig] int HandleMenuMsg2(uint msg, nint wParam, nint lParam, out nint result);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct InvokeInfo
    {
        public uint Size, Mask;
        public nint Owner, Verb, Parameters, Directory;
        public int Show;
        public uint HotKey;
        public nint Icon;
    }

    [DllImport("shell32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string name, nint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
    [DllImport("shell32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void SHParseDisplayName(string name, nint context, out nint pidl, uint flags, nint attributes);
    [DllImport("shell32.dll", ExactSpelling=true, PreserveSig=false)]
    static extern void SHOpenFolderAndSelectItems(nint pidl, uint count, nint items, uint flags);
    [DllImport("user32.dll", SetLastError=true)] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", ExactSpelling=true, SetLastError=true, CharSet=CharSet.Unicode)]
    static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? title);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll", SetLastError=true)]
    static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint parameters);

    internal static void Locate(string path)
    {
        SHParseDisplayName(path, 0, out var pidl, 0, 0);
        try { SHOpenFolderAndSelectItems(pidl, 0, 0, 0); }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern nint ILFindLastID(nint pidl);
    [DllImport("shell32.dll",ExactSpelling=true,EntryPoint="SHOpenFolderAndSelectItems",PreserveSig=false)]
    static extern void SelectInFolder(nint pidl,uint count,[In] nint[] items,uint flags);

    internal static void LocateGroup(string folder,DeckItem[] files)
    {
        var full=new nint[files.Length];
        var children=new nint[files.Length];
        SHParseDisplayName(folder,0,out var parent,0,0);
        try
        {
            for(int i=0;i<full.Length;i++)
            {
                if(Path.GetDirectoryName(files[i].Path)!=folder) throw DiskTarget.Changed();
                SHParseDisplayName(files[i].Path,0,out full[i],0,0);
                children[i]=ILFindLastID(full[i]);
                if(children[i]==0) throw DiskTarget.Changed();
            }
            SelectInFolder(parent,(uint)children.Length,children,0);
        }
        finally
        {
            foreach(var pidl in full) if(pidl!=0) Marshal.FreeCoTaskMem(pidl);
            Marshal.FreeCoTaskMem(parent);
        }
    }

    // A selection may span unrelated folders. Use a native popup with a
    // fixed set of batch verbs, never a single file's extension handlers.
    internal static Action ShowBatch(Window parent,Point at,int count,bool allowRecycle,bool sameFolder)
    {
        nint popup=CreatePopupMenu();
        if(popup==0) throw new Win32Exception();
        void Add(Action action,string? title,uint flags=0)
        {
            if(!AppendMenuW(popup,flags,(uint)action,title)) throw new Win32Exception();
        }
        try
        {
            Add(Action.Cancel,T($"{count:N0} 件選択中",$"{count:N0} items selected"),Disabled);
            Add(Action.Cancel,null,Separator);
            Add(Action.Locate,sameFolder?T("エクスプローラーで全件を表示","Show all in File Explorer"):
                T("右クリックした項目の場所を表示","Show this item's location"));
            Add(Action.Cancel,null,Separator);
            Add(Action.Cut,T("切り取り\tCtrl+X","Cut\tCtrl+X"));
            Add(Action.Copy,T("コピー\tCtrl+C","Copy\tCtrl+C"));
            Add(Action.Cancel,null,Separator);
            Add(Action.Recycle,T("ごみ箱へ移動…\tDel","Move to Recycle Bin…\tDel"),allowRecycle?0:Disabled);
            return (Action)TrackPopupMenuEx(popup,ReturnCommand|RightButton,(int)at.X,(int)at.Y,
                new WindowInteropHelper(parent).Handle,0);
        }
        finally { DestroyMenu(popup); }
    }

    internal static void ToClipboard(string[] paths, bool move)
    {
        // CF_HDROP plus the shell's copy/move intent. Cut does not move
        // anything until the user actually pastes in a destination.
        var data = new DataObject();
        var files=new System.Collections.Specialized.StringCollection();
        files.AddRange(paths);
        data.SetFileDropList(files);
        using var effect = new MemoryStream(BitConverter.GetBytes(move ? 2 : 1));
        data.SetData("Preferred DropEffect", effect);
        Clipboard.SetDataObject(data, true);
    }

    static string Canonical(IContextMenu cm, uint offset)
    {
        const int capacity = 260;
        nint buffer = Marshal.AllocCoTaskMem(capacity*2);
        try
        {
            foreach (uint flag in new uint[]{4,0}) // GCS_VERBW, then GCS_VERBA
            {
                Marshal.WriteInt16(buffer,0);
                Marshal.WriteInt16(buffer,capacity*2-2,0);
                if (cm.GetCommandString(offset,flag,0,buffer,capacity-1) != 0) continue;
                string? name = flag == 4 ? Marshal.PtrToStringUni(buffer) : Marshal.PtrToStringAnsi(buffer);
                if (!string.IsNullOrEmpty(name)) return name.ToLowerInvariant();
            }
            return "";
        }
        finally { Marshal.FreeCoTaskMem(buffer); }
    }

    internal static Action Show(Window parent, Point screen, DeckItem target, Func<bool> valid, bool allowRecycle)
    {
        nint owner = new WindowInteropHelper(parent).Handle;
        var source = HwndSource.FromHwnd(owner) ?? throw new InvalidOperationException();
        nint popup = CreatePopupMenu();
        if (popup == 0) throw new Win32Exception();
        IShellItem? shell = null;
        IContextMenu? menu = null;
        bool hook = false;
        nint Forward(nint hwnd, int msg, nint w, nint l, ref bool handled)
        {
            // Dynamic submenus, owner-drawn items and keyboard mnemonics.
            if (msg is not (0x117 or 0x2b or 0x2c or 0x120)) return 0;
            if (msg is 0x2b or 0x2c && w != 0) return 0;
            if (menu is IContextMenu3 m3 && m3.HandleMenuMsg2((uint)msg,w,l,out var reply)==0)
            { handled=true; return reply; }
            if (msg != 0x120 && menu is IContextMenu2 m2 && m2.HandleMenuMsg((uint)msg,w,l)==0)
            { handled=true; return msg==0x117 ? 0 : 1; }
            return 0;
        }
        void Add(Action choice, string label, bool enabled=true)
        {
            if (!AppendMenuW(popup, enabled ? 0 : Disabled, Extra+(uint)choice, label)) throw new Win32Exception();
        }
        try
        {
            if (target.Folder) Add(Action.Open,T("FILE DECK で開く","Open in FILE DECK"));
            else if (FileDeckPreview.Supports(target)) Add(Action.Preview,T("プレビュー\tF3","Preview\tF3"));
            Add(Action.Locate,target.Folder ? T("エクスプローラーで開く","Open in File Explorer")
                : T("エクスプローラーで場所を開く","Show in File Explorer"));
            AppendMenuW(popup,Separator,0,null);
            bool native=false;
            try
            {
                SHCreateItemFromParsingName(target.Path,0,in ShellItemId,out shell);
                shell.BindToHandler(0,in ShellUi,in MenuId,out menu);
                int code = menu.QueryContextMenu(popup,(uint)GetMenuItemCount(popup),First,Last,0);
                native = code >= 0 && (code & 0xffff) > 0;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException or UnauthorizedAccessException) { }
            if (native) { source.AddHook(Forward); hook=true; }
            else
            {
                if (!target.Folder) Add(Action.Associated,T("既定のアプリで開く","Open in default app"));
                Add(Action.Cut,T("切り取り\tCtrl+X","Cut\tCtrl+X"));
                Add(Action.Copy,T("コピー\tCtrl+C","Copy\tCtrl+C"));
                Add(Action.Recycle,T("ごみ箱へ移動…\tDel","Move to Recycle Bin…\tDel"),allowRecycle);
            }
            uint command = TrackPopupMenuEx(popup,ReturnCommand|RightButton,(int)screen.X,(int)screen.Y,owner,0);
            if (hook) { source.RemoveHook(Forward); hook=false; }
            if (command==0 || !valid()) return Action.Cancel;
            if (command>=Extra) return (Action)(command-Extra);
            if (!native || menu==null || command>Last) return Action.Cancel;
            uint offset=command-First;
            string verb=Canonical(menu,offset);
            // Always use the app's confirmation for the standard delete verb.
            if (verb=="delete") return Action.Recycle;
            if (verb=="open" && !target.Folder) return Action.Associated;
            var info=new InvokeInfo { Size=(uint)Marshal.SizeOf<InvokeInfo>(),Owner=owner,Verb=(nint)offset,Show=1 };
            Marshal.ThrowExceptionForHR(menu.InvokeCommand(ref info));
            return verb is "copy" or "cut" or "properties" or "open" or "explore" or "openas" ? Action.Cancel : Action.Refresh;
        }
        finally
        {
            if (hook) source.RemoveHook(Forward);
            DestroyMenu(popup);
            if (menu!=null) Marshal.ReleaseComObject(menu);
            if (shell!=null) Marshal.ReleaseComObject(shell);
        }
    }
}
