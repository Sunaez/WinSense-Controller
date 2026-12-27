using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;

namespace WinSense.App;

enum TrayCommand { None, Turn, OffUntilRestart, Open, Logs, Quit }

/// <summary>The icon in the notification area. Uses Windows directly, so nothing else has to be loaded for it.</summary>
sealed class TrayIcon : IDisposable
{
    /// <summary>What Windows has room for.</summary>
    internal const int MaxTip = 127;
    const int Message = 0x8001;
    const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    const uint HasMessage = 1, HasIcon = 2, HasTip = 4, HasInfo = 0x10, ShowTip = 0x80;

    readonly HwndSource window;
    readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    nint icon;
    Mark mark;
    string tip = "WinSenseController";
    bool? light;

    public event Action? Opened;
    public event Action<TrayCommand>? Chosen;
    /// <summary>What the menu should show: the status line, whether it is on, and the name of the first action (null for none).</summary>
    public Func<(string Status, bool On, string? Action)> Menu = () => ("", false, null);

    public TrayIcon()
    {
        // A hidden normal window, because a message-only one isn't told when Explorer restarts.
        window = new HwndSource(new HwndSourceParameters("WinSenseController tray") { Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000) /* a pop-up, never made visible */ });
        window.AddHook(OnMessage);
        ChangeWindowMessageFilterEx(window.Handle, taskbarCreated, 1, 0);
    }

    public void Show(Mark newMark, string newTip)
    {
        bool taskbar = LightTaskbar();
        if (icon != 0 && newMark == mark && newTip == tip && taskbar == light) return;
        (mark, tip) = (newMark, newTip);
        Redraw(taskbar);
    }

    void Redraw(bool taskbar)
    {
        nint before = icon;
        light = taskbar;
        icon = TrayImage.Icon(mark, Math.Max(16, GetSystemMetricsForDpi(49, GetDpiForSystem())), taskbar);
        Data d = Fill(HasMessage | HasIcon | HasTip | ShowTip);
        if (!Shell_NotifyIcon(Modify, ref d)) AddIcon(d);
        if (before != 0) TrayImage.DestroyIcon(before);
    }

    static void AddIcon(Data d)
    {
        if (!Shell_NotifyIcon(Add, ref d)) return; // Explorer isn't ready: it announces itself, or the next change tries again
        d.Version = 4;
        Shell_NotifyIcon(SetVersion, ref d);
    }

    public void Notify(Notice notice)
    {
        Data d = Fill(HasInfo);
        d.InfoTitle = Cut(notice.Title, 63);
        d.Info = Cut(notice.Text, 255);
        d.InfoFlags = 0x80; // respect "do not disturb"
        Shell_NotifyIcon(Modify, ref d);
    }

    Data Fill(uint flags) => new()
    {
        Size = Marshal.SizeOf<Data>(), Window = window.Handle, Id = 1, Flags = flags, CallbackMessage = Message, Icon = icon,
        Tip = Cut(tip, MaxTip), Info = "", InfoTitle = "",
    };

    static string Cut(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int settingChange = 0x1A, dpiChanged = 0x7E;
        if (message == taskbarCreated && icon != 0) AddIcon(Fill(HasMessage | HasIcon | HasTip | ShowTip));
        else if (message is settingChange or dpiChanged && icon != 0) Redraw(LightTaskbar());
        else if (message == Message)
        {
            handled = true;
            switch ((int)(lParam & 0xFFFF))
            {
                case 0x400 or 0x401 or 0x405: Opened?.Invoke(); break; // click, keyboard, or a click on a notification
                case 0x7B: ShowMenu((short)(wParam & 0xFFFF), (short)(wParam >> 16 & 0xFFFF)); break;
            }
        }
        return 0;
    }

    void ShowMenu(int x, int y)
    {
        const uint text = 0, grey = 1, separator = 0x800, returnCommand = 0x100, noNotify = 0x80, rightButton = 2;
        (string status, bool on, string? action) = Menu();
        nint menu = CreatePopupMenu();
        AppendMenu(menu, grey, 0, status);
        AppendMenu(menu, separator, 0, null);
        if (action is not null) AppendMenu(menu, text, (nint)TrayCommand.Turn, action);
        if (on) AppendMenu(menu, text, (nint)TrayCommand.OffUntilRestart, "Turn off until restart");
        AppendMenu(menu, text, (nint)TrayCommand.Open, "Open");
        AppendMenu(menu, text, (nint)TrayCommand.Logs, "View logs");
        AppendMenu(menu, separator, 0, null);
        AppendMenu(menu, text, (nint)TrayCommand.Quit, "Quit (the controller keeps working)");
        SetForegroundWindow(window.Handle); // otherwise the menu wouldn't close when clicking elsewhere
        var chosen = (TrayCommand)TrackPopupMenuEx(menu, returnCommand | noNotify | rightButton, x, y, window.Handle, 0);
        PostMessage(window.Handle, 0, 0, 0);
        DestroyMenu(menu);
        if (chosen != TrayCommand.None) Chosen?.Invoke(chosen);
    }

    static bool LightTaskbar()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is 1;
    }

    public void Dispose()
    {
        Data d = Fill(0);
        Shell_NotifyIcon(Delete, ref d);
        if (icon != 0) TrayImage.DestroyIcon(icon);
        icon = 0;
        window.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Data
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    static extern bool Shell_NotifyIcon(uint action, ref Data data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    static extern bool ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint result);
    [DllImport("user32.dll")]
    static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")]
    static extern uint GetDpiForSystem();
    [DllImport("user32.dll")]
    static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
    static extern bool AppendMenu(nint menu, uint flags, nint id, string? text);
    [DllImport("user32.dll")]
    static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint area);
    [DllImport("user32.dll")]
    static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
