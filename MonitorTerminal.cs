using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32.SafeHandles;
using VirtualTerminal;
using VirtualTerminal.Extensions;
using VirtualTerminal.Session;

namespace TokuControl;

// ConPTY owns the child console. Keep draining output while ClosePseudoConsole
// runs, and wait for that reader before disposing the decoder/buffer.
internal sealed class LocalShellSession : TerminalSession
{
    nint console;
    readonly FileStream input, output;
    readonly Task reader;
    readonly Task processExit;
    readonly Channel<byte[]> inputQueue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(128) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    readonly Task writer;
    Task? stopping;
    volatile bool ended;
    public int ProcessId { get; }
    public bool Ended => ended;
    public event Action<string>? Notice;
    public LocalShellSession()
    {
        Title = "PowerShell";
        ((TerminalDecoder)Decoder).Options.AllowClipboard = false;
        Buffer.SetScrollbackMax(2000);
        nint inRead = 0, inWrite = 0, outRead = 0, outWrite = 0, attributes = 0;
        bool attributesReady = false;
        PROCESS_INFORMATION process = default;
        try
        {
            Check(CreatePipe(out inRead, out inWrite, 0, 0));
            Check(CreatePipe(out outRead, out outWrite, 0, 0));
            Marshal.ThrowExceptionForHR(CreatePseudoConsole(new(100, 18), inRead, outWrite, 0, out console));
            nint size = 0;
            InitializeProcThreadAttributeList(0, 1, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            Check(InitializeProcThreadAttributeList(attributes, 1, 0, ref size)); attributesReady = true;
            Check(UpdateProcThreadAttribute(attributes, 0, (nint)0x20016, console, (nuint)IntPtr.Size, 0, 0));
            var startup = new STARTUPINFOEX { StartupInfo = new() { cb = Marshal.SizeOf<STARTUPINFOEX>(), dwFlags = 1, wShowWindow = 0 }, Attributes = attributes };
            string shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            Check(CreateProcess(shell, new StringBuilder('"' + shell + "\" -NoLogo -NoProfile"), 0, 0, false,
                0x00080000, 0, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ref startup, out process));
            ProcessId = (int)process.ProcessId;
            input = new FileStream(new SafeFileHandle(inWrite, true), FileAccess.Write, 4096, false); inWrite = 0;
            output = new FileStream(new SafeFileHandle(outRead, true), FileAccess.Read, 4096, false); outRead = 0;
        }
        catch
        {
            if (console != 0) { ClosePseudoConsole(console); console = 0; }
            throw;
        }
        finally
        {
            if (attributesReady) DeleteProcThreadAttributeList(attributes);
            if (attributes != 0) Marshal.FreeHGlobal(attributes);
            foreach (nint handle in new[] { inRead, inWrite, outRead, outWrite, process.Process, process.Thread })
                if (handle != 0) CloseHandle(handle);
        }
        reader = Task.Run(() =>
        {
            byte[] bytes = new byte[8192];
            try
            {
                int read;
                while ((read = output.Read(bytes)) != 0)
                {
                    Decoder.WriteFromEncoding(InputEncoding, bytes.AsSpan(0, read));
                    Decoder.Flush(); NotifyBufferUpdated();
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
            finally { ended = true; NotifyDisconnected(); }
        });
        processExit = Task.Run(async () =>
        {
            try
            {
                using var process = Process.GetProcessById(ProcessId);
                await process.WaitForExitAsync();
            }
            catch (ArgumentException) { }
            finally { ended = true; NotifyDisconnected(); }
        });
        writer = Task.Run(async () =>
        {
            try
            {
                await foreach (var bytes in inputQueue.Reader.ReadAllAsync())
                {
                    await input.WriteAsync(bytes);
                    await input.FlushAsync();
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        });
    }
    public override void Write(ReadOnlySpan<byte> bytes)
    {
        if (ended || stopping != null) return;
        if (bytes.Length > 65536 || !inputQueue.Writer.TryWrite(bytes.ToArray()))
            Notice?.Invoke(UiLang.T("入力待ちです。貼り付けは64 KiB以内に分けてください。", "Input pending. Paste no more than 64 KiB at a time."));
    }
    public override void Resize(ushort columns, ushort rows, bool pushScrollback = false)
    {
        if (ended || stopping != null) return;
        base.Resize(columns, rows, false);
        if (console != 0) ResizePseudoConsole(console, new(columns, rows));
    }
    public Task StopAsync() => stopping ??= StopCoreAsync();
    async Task StopCoreAsync()
    {
        nint handle = console; console = 0;
        inputQueue.Writer.TryComplete();
        // Never block the WPF dispatcher while the console drains its pipes.
        if (handle != 0) await Task.Run(() => ClosePseudoConsole(handle));
        await reader;
        await processExit;
        await writer;
        ended = true; input.Dispose(); output.Dispose();
        Dispose();
    }
    protected override void Dispose(bool disposing) { }
    static void Check(bool success) { if (!success) throw new Win32Exception(Marshal.GetLastWin32Error()); }
    [StructLayout(LayoutKind.Sequential)] readonly struct COORD(ushort x, ushort y) { public readonly short X = (short)x, Y = (short)y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct STARTUPINFO
    {
        public int cb; public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, dwFlags;
        public short wShowWindow, ReservedSize; public nint Reserved2, StdInput, StdOutput, StdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public nint Attributes; }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public nint Process, Thread; public uint ProcessId, ThreadId; }
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool CreatePipe(out nint read, out nint write, nint attributes, uint size);
    [DllImport("kernel32.dll")] static extern int CreatePseudoConsole(COORD size, nint input, nint output, uint flags, out nint console);
    [DllImport("kernel32.dll")] static extern int ResizePseudoConsole(nint console, COORD size);
    [DllImport("kernel32.dll")] static extern void ClosePseudoConsole(nint console);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool InitializeProcThreadAttributeList(nint list, int count, uint flags, ref nint size);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nuint size, nint previous, nint returned);
    [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool CreateProcess(string application, StringBuilder command, nint processAttributes, nint threadAttributes, bool inheritHandles, uint flags, nint environment, string directory, ref STARTUPINFOEX startup, out PROCESS_INFORMATION process);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool CloseHandle(nint handle);
}

internal sealed class MonitorTerminal : Grid
{
    readonly bool preview;
    readonly TextBlock status = Retro.Label(UiLang.T("STOPPED / 起動ボタンで開始", "STOPPED / Press Start"), Retro.Dim, 10);
    readonly Grid screen = new() { Height = 235, Margin = new Thickness(3) };
    readonly Button start, stop;
    TerminalControl? terminal;
    LocalShellSession? session;
    bool stopping;
    Task stopOperation = Task.CompletedTask;
    public bool HasSession => session != null || stopping;
    internal LocalShellSession? Session => session;
    public MonitorTerminal(bool preview)
    {
        this.preview = preview;
        RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new()); RowDefinitions.Add(new() { Height = GridLength.Auto });
        start = Retro.Button("START POWERSHELL", UiLang.T("アプリと同じ権限でPowerShellを画面内に起動", "Start PowerShell here with the same privileges as the app"), () => Start());
        stop = Retro.Button("STOP", UiLang.T("端末と実行中のコマンドを終了", "Stop the terminal and any running commands"), async () => { if (ConfirmStop()) await StopAsync(); });
        stop.IsEnabled = false;
        Children.Add(Retro.Row(start, stop, status));
        Grid.SetRow(screen, 1); Children.Add(screen);
        ShowPlaceholder();
        var hint = Retro.Label(UiLang.T("Ctrl+C: 中断   右クリック: コピー／貼付   exit: 終了   管理者起動は QUICK LAUNCH から", "Ctrl+C: Interrupt   Right-click: Copy/Paste   exit: Quit   For admin, use QUICK LAUNCH"), Retro.Dim, 10);
        Grid.SetRow(hint, 2); Children.Add(hint);
    }
    void ShowPlaceholder()
    {
        screen.Children.Clear();
        screen.Children.Add(Retro.Label(preview ? "PREVIEW / SHELL NOT STARTED\n\nPS C:\\Users\\User> Get-Date\n\nLOCAL POWERSHELL / ANSI / INTERACTIVE" : UiLang.T("PS >\n\nここでPowerShellを操作できます。\n表示をONにするだけでは、端末は起動しません。", "PS >\n\nRun PowerShell here.\nShowing this panel does not start a shell."), Retro.Green, 12));
    }
    internal void Start(bool test = false)
    {
        if (HasSession || (preview && !test)) { if (preview) status.Text = UiLang.T("PREVIEW / 起動しません", "PREVIEW / Shell disabled"); return; }
        try
        {
            session = new();
            var owned = session;
            owned.Disconnected += (_, _) => Dispatcher.BeginInvoke(() => { if (session == owned) { status.Text = UiLang.T("EXITED / 終了しました", "EXITED"); _ = StopAsync(); } });
            owned.Notice += message => Dispatcher.BeginInvoke(() => { if (session == owned) status.Text = message; });
            terminal = new TerminalControl
            {
                Session = session, AllowDirectInput = true, ScrollbackLines = 2000,
                ScreenBackground = Color.FromRgb(3, 7, 11), ScreenForeground = Color.FromRgb(198, 205, 215)
            };
            // Setting Session configures the decoder; keep OSC 52 clipboard access disabled.
            ((TerminalDecoder)session.Decoder).Options.AllowClipboard = false;
            ((TerminalDecoder)session.Decoder).Options.FontFallback = new[] { "Yu Gothic UI", "Meiryo", "MS Gothic", "Segoe UI Symbol" }
                .Where(name => new Typeface(name).TryGetGlyphTypeface(out _)).ToArray();
            // Configure fonts after the fallback list, so the renderer rebuilds its glyph cache.
            terminal.FontFamily = new FontFamily("Consolas"); terminal.FontSize = 13;
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Header = UiLang.T("コピー", "Copy"), Command = TerminalControl.CopyCommand, CommandTarget = terminal });
            menu.Items.Add(new MenuItem { Header = UiLang.T("貼り付け", "Paste"), Command = TerminalControl.PasteCommand, CommandTarget = terminal });
            terminal.ContextMenu = menu;
            screen.Children.Clear(); screen.Children.Add(terminal); terminal.Focus();
            start.IsEnabled = false; stop.IsEnabled = true; status.Text = UiLang.T("LOCAL POWERSHELL / アプリと同じ権限", "LOCAL POWERSHELL / App privileges");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or NotSupportedException)
        { status.Text = UiLang.T("起動できません / ", "Could not start / ") + ex.GetType().Name; _ = StopAsync(); }
    }
    public bool ConfirmStop() => !HasSession || MessageBox.Show(Window.GetWindow(this),
        UiLang.T("端末と実行中のコマンドを終了しますか？", "Stop the terminal and any running commands?"), "TOKU CONTROL / TERMINAL", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    public Task StopAsync() => stopping ? stopOperation : stopOperation = StopCoreAsync();
    async Task StopCoreAsync()
    {
        var old = session; session = null; stopping = old != null;
        if (terminal != null) { terminal.Session = null; screen.Children.Clear(); terminal.Dispose(); terminal = null; }
        start.IsEnabled = false; stop.IsEnabled = false;
        try { if (old != null) await old.StopAsync(); }
        finally { stopping = false; start.IsEnabled = true; status.Text = UiLang.T("STOPPED / 起動ボタンで開始", "STOPPED / Press Start"); ShowPlaceholder(); }
    }
    public void SetActive(bool active)
    {
        // Removing the visual stops the library render timer. The user's shell
        // continues while minimized or viewing another section.
        if (terminal == null) return;
        if (active && !screen.Children.Contains(terminal)) screen.Children.Add(terminal);
        else if (!active) screen.Children.Remove(terminal);
    }
}
