using System.Windows.Forms;
using QuickFeedback.Models;
using QuickFeedback.Native;

namespace QuickFeedback;

/// <summary>
/// A hidden, message-only window that owns the global hotkey registration and raises an event
/// when it fires. Deliberately uses <c>RegisterHotKey</c>, never a keyboard hook, per DESIGN.md
/// section 2.
/// </summary>
public sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int HotkeyId = 1;
    private bool _registered;

    /// <summary>Raised on the UI thread when the registered hotkey is pressed.</summary>
    public event Action? HotkeyPressed;

    /// <summary>Raised with a human-readable message when registration fails, so the caller can show a balloon and open the editor.</summary>
    public event Action<string>? RegistrationFailed;

    public HotkeyWindow()
    {
        var parameters = new CreateParams
        {
            Caption = "QuickFeedbackHotkeyWindow",
            Parent = NativeMethods.HWND_MESSAGE,
        };
        CreateHandle(parameters);
    }

    /// <summary>Unregisters any existing hotkey, then registers the one described by <paramref name="hotkey"/>.</summary>
    /// <returns>True if registration succeeded.</returns>
    public bool Apply(HotkeyConfig hotkey)
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            _registered = false;
        }

        if (!TryParseKey(hotkey.Key, out Keys key))
        {
            RegistrationFailed?.Invoke($"The saved hotkey key \"{hotkey.Key}\" is not recognised.");
            return false;
        }

        uint modifiers = NativeMethods.MOD_NOREPEAT;
        if (hotkey.Ctrl) modifiers |= NativeMethods.MOD_CONTROL;
        if (hotkey.Alt) modifiers |= NativeMethods.MOD_ALT;
        if (hotkey.Shift) modifiers |= NativeMethods.MOD_SHIFT;
        if (hotkey.Win) modifiers |= NativeMethods.MOD_WIN;

        int result = NativeMethods.RegisterHotKey(Handle, HotkeyId, modifiers, (uint)key);
        _registered = result != 0;

        if (!_registered)
        {
            RegistrationFailed?.Invoke($"Could not register the hotkey {Describe(hotkey)}. Another application may already be using it.");
        }

        return _registered;
    }

    /// <summary>Formats a hotkey for display, e.g. "Ctrl+Alt+Space".</summary>
    public static string Describe(HotkeyConfig hotkey)
    {
        var parts = new List<string>();
        if (hotkey.Ctrl) parts.Add("Ctrl");
        if (hotkey.Alt) parts.Add("Alt");
        if (hotkey.Shift) parts.Add("Shift");
        if (hotkey.Win) parts.Add("Win");
        parts.Add(hotkey.Key);
        return string.Join("+", parts);
    }

    private static bool TryParseKey(string name, out Keys key)
    {
        return Enum.TryParse(name, ignoreCase: true, out key) && key != Keys.None;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke();
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            _registered = false;
        }

        if (Handle != IntPtr.Zero)
        {
            DestroyHandle();
        }
    }
}
