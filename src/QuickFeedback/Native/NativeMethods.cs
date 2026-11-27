using System.Runtime.InteropServices;

namespace QuickFeedback.Native;

/// <summary>
/// All Win32 P/Invoke declarations used by the app, kept in one place per DESIGN.md section 5.
/// No keyboard hook (<c>SetWindowsHookEx</c>) is used anywhere: only <c>RegisterHotKey</c>,
/// which needs no elevated privileges and is less likely to be flagged by endpoint security tools.
/// </summary>
internal static partial class NativeMethods
{
    // --- Window-message constants ---

    /// <summary>Posted to a window when a registered hotkey is pressed.</summary>
    public const int WM_HOTKEY = 0x0312;

    /// <summary>Special parent handle that creates a message-only window (never visible, no taskbar entry).</summary>
    public static readonly IntPtr HWND_MESSAGE = new(-3);

    // --- RegisterHotKey modifier flags ---

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;

    /// <summary>Stops Windows from auto-repeating WM_HOTKEY while the key is held down.</summary>
    public const uint MOD_NOREPEAT = 0x4000;

    // --- ShowWindow commands ---

    public const int SW_RESTORE = 9;

    // --- Virtual-key codes used for modifier-release polling (section 6.5 step 3) ---

    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12; // Alt
    public const int VK_LWIN = 0x5B;
    public const int VK_RWIN = 0x5C;

    // --- SendInput structures ---

    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_KEYUP = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    // The union must be as large as the Win32 API's own union (its biggest member is
    // MOUSEINPUT), or SendInput rejects every call with ERROR_INVALID_PARAMETER because the
    // cbSize we pass (sizeof(INPUT) as .NET sees it) would not match the size the OS expects.
    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>Unused by this app directly; present only so <see cref="InputUnion"/> matches the real native union size.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>Registers a system-wide hotkey. The owning window receives WM_HOTKEY when it is pressed.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    /// <summary>Releases a hotkey previously registered with <see cref="RegisterHotKey"/>.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>Returns the handle of the window the user was last interacting with, used to restore focus after the popup closes.</summary>
    [LibraryImport("user32.dll")]
    public static partial IntPtr GetForegroundWindow();

    /// <summary>Brings a window to the foreground and gives it keyboard focus.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int SetForegroundWindow(IntPtr hWnd);

    /// <summary>Checks whether a window is minimised, so it can be restored before SetForegroundWindow.</summary>
    [LibraryImport("user32.dll")]
    public static partial int IsIconic(IntPtr hWnd);

    /// <summary>Restores, minimises or otherwise changes a window's show state.</summary>
    [LibraryImport("user32.dll")]
    public static partial int ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>Gets the id of the thread (and optionally process) that owns a window, used for the Excel-process check.</summary>
    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>Returns the id of the calling thread, needed for the AttachThreadInput fallback.</summary>
    [LibraryImport("kernel32.dll")]
    public static partial uint GetCurrentThreadId();

    /// <summary>Attaches/detaches the input processing of two threads, used as a fallback so SetForegroundWindow is allowed to succeed.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int AttachThreadInput(uint idAttach, uint idAttachTo, int fAttach);

    /// <summary>Polls whether a key (including modifier keys) is currently held down, used before and during the paste sequence.</summary>
    [LibraryImport("user32.dll")]
    public static partial short GetAsyncKeyState(int vKey);

    /// <summary>Synthesises keyboard input (used to send Ctrl+V and to release modifier keys still held from the popup shortcut).</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial uint SendInput(uint cInputs, INPUT[] pInputs, int cbSize);

    /// <summary>Registers a custom clipboard format (used for the clipboard-history / cloud-sync opt-out markers).</summary>
    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterClipboardFormat(string lpszFormat);

    /// <summary>Opens the clipboard for exclusive access before reading or writing custom formats.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int OpenClipboard(IntPtr hWndNewOwner);

    /// <summary>Closes the clipboard after <see cref="OpenClipboard"/>.</summary>
    [LibraryImport("user32.dll")]
    public static partial int CloseClipboard();

    /// <summary>Empties the clipboard of all formats; must be called after <see cref="OpenClipboard"/> and before adding new formats.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int EmptyClipboard();

    /// <summary>Standard clipboard format id for null-terminated UTF-16 text.</summary>
    public const uint CF_UNICODETEXT = 13;

    /// <summary>Places data on the clipboard under a given format, used to set the DWORD marker formats.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    /// <summary>Allocates movable global memory, used to build the small DWORD buffers for the marker clipboard formats.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    /// <summary>Locks a global memory handle so its bytes can be written.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial IntPtr GlobalLock(IntPtr hMem);

    /// <summary>Unlocks a global memory handle after writing to it.</summary>
    [LibraryImport("kernel32.dll")]
    public static partial int GlobalUnlock(IntPtr hMem);

    public const uint GMEM_MOVEABLE = 0x0002;
}
