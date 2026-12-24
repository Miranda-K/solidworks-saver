// Finds open KiCad editors and presses Save in their File menu.
//
// KiCad has no COM interface like SolidWorks does, but its editors use normal Windows menus.
// Sending the menu command works in the background and does not move the keyboard focus.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public class KiCadWindow
{
    const uint WM_COMMAND = 0x0111;
    const uint MF_BYPOSITION = 0x0400;
    const string TitleSeparator = " \u2014 "; // an em dash

    delegate bool EnumWindowsProc(IntPtr window, IntPtr param);

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretRect;
    }

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")]
    static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")]
    static extern IntPtr GetMenu(IntPtr window);
    [DllImport("user32.dll")]
    static extern IntPtr GetSubMenu(IntPtr menu, int position);
    [DllImport("user32.dll")]
    static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")]
    static extern uint GetMenuItemID(IntPtr menu, int position);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetMenuString(IntPtr menu, uint item, StringBuilder text, int size, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    readonly IntPtr handle;

    // The title without the "*" and the editor name, such as "amp" or "power [/power/]".
    public string Document { get; private set; }
    public bool IsBoard { get; private set; }
    public bool Modified { get; private set; }
    public bool ReadOnly { get; private set; }
    public bool NeverSaved { get; private set; }

    KiCadWindow(IntPtr handle)
    {
        this.handle = handle;
    }

    // Lists open schematic and board editors. "running" is true if any KiCad window is open.
    public static List<KiCadWindow> FindEditors(out bool running)
    {
        var processes = new HashSet<uint>();
        foreach (string name in new[] { "kicad", "eeschema", "pcbnew" })
            foreach (Process process in Process.GetProcessesByName(name))
                using (process) processes.Add((uint)process.Id);

        var editors = new List<KiCadWindow>();
        bool any = false;
        if (processes.Count > 0)
        {
            EnumWindows((window, param) =>
            {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                if (!processes.Contains(owner) || !IsWindowVisible(window)) return true;
                any = true;
                var editor = new KiCadWindow(window);
                if (editor.ReadTitle()) editors.Add(editor);
                return true;
            }, IntPtr.Zero);
        }
        running = any;
        return editors;
    }

    // Titles look like "*name [sheet] [Read Only] [Unsaved] - PCB Editor", with an em dash.
    // Returns false if this is not a schematic or board editor.
    public bool ReadTitle()
    {
        var text = new StringBuilder(1024);
        GetWindowText(handle, text, text.Capacity);
        string title = text.ToString();

        int split = title.LastIndexOf(TitleSeparator, StringComparison.Ordinal);
        if (split < 0) return false;
        string editor = title.Substring(split + TitleSeparator.Length);
        if (editor != "PCB Editor" && editor != "Schematic Editor") return false;

        string document = title.Substring(0, split);
        IsBoard = editor == "PCB Editor";
        Modified = document.StartsWith("*", StringComparison.Ordinal);
        if (Modified) document = document.Substring(1);
        NeverSaved = TrimEnd(ref document, " [Unsaved]");
        ReadOnly = TrimEnd(ref document, " [Read Only]");
        Document = document;
        return true;
    }

    static bool TrimEnd(ref string text, string ending)
    {
        if (!text.EndsWith(ending, StringComparison.Ordinal)) return false;
        text = text.Substring(0, text.Length - ending.Length);
        return true;
    }

    public bool IsOpen { get { return IsWindow(handle); } }

    // KiCad disables the editor while one of its dialogs is open.
    public bool HasDialog { get { return !IsWindowEnabled(handle); } }

    // True while KiCad is working, a menu is open or something is being dragged.
    public bool IsBusy
    {
        get
        {
            if (IsHungAppWindow(handle)) return true;
            uint process;
            var info = new GuiThreadInfo();
            info.Size = Marshal.SizeOf(typeof(GuiThreadInfo));
            if (!GetGUIThreadInfo(GetWindowThreadProcessId(handle, out process), ref info)) return true;
            return info.Capture != IntPtr.Zero || info.MenuOwner != IntPtr.Zero || info.MoveSize != IntPtr.Zero;
        }
    }

    // Asks KiCad to save. Returns false if the request could not be sent.
    public bool RequestSave()
    {
        uint id;
        if (!FindSaveCommand(out id)) return false;
        return PostMessage(handle, WM_COMMAND, (IntPtr)(id & 0xFFFF), IntPtr.Zero);
    }

    // The command number changes between KiCad versions, so look for the item with Ctrl+S.
    bool FindSaveCommand(out uint id)
    {
        id = 0;
        IntPtr bar = GetMenu(handle);
        if (bar == IntPtr.Zero) return false;
        for (int i = 0; i < GetMenuItemCount(bar); i++)
        {
            IntPtr menu = GetSubMenu(bar, i);
            if (menu == IntPtr.Zero) continue;
            for (int j = 0; j < GetMenuItemCount(menu); j++)
            {
                var text = new StringBuilder(256);
                GetMenuString(menu, (uint)j, text, text.Capacity, MF_BYPOSITION);
                if (!text.ToString().EndsWith("\tCtrl+S", StringComparison.OrdinalIgnoreCase)) continue;
                id = GetMenuItemID(menu, j);
                return id != uint.MaxValue;
            }
        }
        return false;
    }
}
