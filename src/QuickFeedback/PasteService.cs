using System.Runtime.InteropServices;
using System.Windows.Forms;
using QuickFeedback.Models;
using QuickFeedback.Native;

namespace QuickFeedback;

/// <summary>
/// Restores focus to the window the user was working in and pastes a template as plain text.
/// Implements the sequence in DESIGN.md section 6.5, the Excel rule in 6.6 and the clipboard
/// handling in 6.7. Contains no UI dependencies other than clipboard access and a
/// <see cref="System.Windows.Forms.Timer"/> used to delay the clipboard restore without blocking.
/// </summary>
public sealed class PasteService
{
    private static readonly int[] ModifierVirtualKeys =
    {
        NativeMethods.VK_CONTROL,
        NativeMethods.VK_MENU,
        NativeMethods.VK_SHIFT,
        NativeMethods.VK_LWIN,
        NativeMethods.VK_RWIN,
    };

    private const int ModifierReleaseTimeoutMs = 400;
    private const int ModifierPollIntervalMs = 20;
    private const int ForegroundTimeoutMs = 750;
    private const int ForegroundPollIntervalMs = 25;
    private const int ClipboardRetryAttempts = 10;
    private const int ClipboardRetryDelayMs = 20;

    private System.Windows.Forms.Timer? _restoreTimer;
    private DataObject? _clipboardBackup;

    /// <summary>Raised with a message to show as a tray balloon, e.g. when focus cannot be restored.</summary>
    public event Action<string>? Notice;

    /// <summary>
    /// Runs the full restore-focus-and-paste sequence for <paramref name="rawText"/>, targeting
    /// <paramref name="targetWindow"/> (the window that was in the foreground when the hotkey fired).
    /// Must be called from the UI (STA) thread, after the popup has already been hidden.
    /// </summary>
    /// <param name="rawText">The template text, before line-ending normalisation or Excel quoting.</param>
    /// <param name="targetWindow">The window to restore focus to before pasting.</param>
    /// <param name="targetProcessName">Process name of <paramref name="targetWindow"/>'s owner, used for the Excel rule. May be null if it could not be determined.</param>
    /// <param name="settings">Current app settings (delays, Excel quoting, clipboard restore).</param>
    public void Paste(string rawText, IntPtr targetWindow, string? targetProcessName, AppSettings settings)
    {
        string text = NormaliseLineEndings(rawText);
        text = ApplyExcelQuotingIfNeeded(text, targetProcessName, settings);

        ReleaseHeldModifiers();

        if (targetWindow != IntPtr.Zero)
        {
            if (NativeMethods.IsIconic(targetWindow) != 0)
            {
                NativeMethods.ShowWindow(targetWindow, NativeMethods.SW_RESTORE);
            }

            NativeMethods.SetForegroundWindow(targetWindow);
        }

        if (targetWindow != IntPtr.Zero && !WaitForForeground(targetWindow))
        {
            Notice?.Invoke("Could not return to the previous window. The text has been left on the clipboard so you can paste it by hand with Ctrl+V.");
            SetClipboardTextOnly(text);
            return;
        }

        Thread.Sleep(settings.PasteDelayMs);

        if (settings.RestoreClipboard)
        {
            _clipboardBackup = BackupClipboard();
        }

        SetClipboardTextOnly(text);
        SendCtrlV();

        if (settings.RestoreClipboard)
        {
            StartRestoreTimer(settings.RestoreDelayMs);
        }
    }

    /// <summary>Converts any line-ending style in the source template to Windows CRLF, as DESIGN.md section 6.5 step 1 requires.</summary>
    private static string NormaliseLineEndings(string text)
    {
        return text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
    }

    /// <summary>
    /// Applies the Excel single-cell quoting rule from DESIGN.md section 6.6: when the target
    /// process is Excel and the text spans multiple lines, wrap it in double quotes and double
    /// any inner double quotes, so the text lands in one cell instead of splitting into rows.
    /// </summary>
    private static string ApplyExcelQuotingIfNeeded(string text, string? targetProcessName, AppSettings settings)
    {
        if (!settings.ExcelMultilineQuoting)
        {
            return text;
        }

        bool isExcel = string.Equals(targetProcessName, "EXCEL", StringComparison.OrdinalIgnoreCase);
        if (!isExcel || !text.Contains("\r\n"))
        {
            return text;
        }

        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>
    /// Polls up to 400ms for Ctrl/Alt/Shift/Win to be released (they may still be held from a
    /// shortcut like Ctrl+Enter). Any still held after the timeout get an explicit synthetic
    /// key-up, so the target app does not see a stray modifier on top of the Ctrl+V we send.
    /// </summary>
    private static void ReleaseHeldModifiers()
    {
        int waited = 0;
        while (waited < ModifierReleaseTimeoutMs && AnyModifierHeld())
        {
            Thread.Sleep(ModifierPollIntervalMs);
            waited += ModifierPollIntervalMs;
        }

        foreach (int vk in ModifierVirtualKeys)
        {
            if (IsKeyDown(vk))
            {
                SendKeyUp(vk);
            }
        }
    }

    private static bool AnyModifierHeld()
    {
        foreach (int vk in ModifierVirtualKeys)
        {
            if (IsKeyDown(vk))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsKeyDown(int virtualKey)
    {
        const int keyDownBit = 0x8000;
        return (NativeMethods.GetAsyncKeyState(virtualKey) & keyDownBit) != 0;
    }

    /// <summary>Polls until the target window is the foreground window, or <see cref="ForegroundTimeoutMs"/> elapses.</summary>
    private static bool WaitForForeground(IntPtr target)
    {
        int waited = 0;
        while (waited < ForegroundTimeoutMs)
        {
            if (NativeMethods.GetForegroundWindow() == target)
            {
                return true;
            }

            Thread.Sleep(ForegroundPollIntervalMs);
            waited += ForegroundPollIntervalMs;
        }

        return NativeMethods.GetForegroundWindow() == target;
    }

    /// <summary>Sends Ctrl down, V down, V up, Ctrl up as a single SendInput batch (DESIGN.md section 6.5 step 8).</summary>
    private static void SendCtrlV()
    {
        const ushort vkV = 0x56;
        var inputs = new NativeMethods.INPUT[]
        {
            KeyDown(NativeMethods.VK_CONTROL),
            KeyDown(vkV),
            KeyUp(vkV),
            KeyUp(NativeMethods.VK_CONTROL),
        };

        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static void SendKeyUp(int virtualKey)
    {
        var inputs = new[] { KeyUp((ushort)virtualKey) };
        NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static NativeMethods.INPUT KeyDown(ushort vk) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        U = new NativeMethods.InputUnion { ki = new NativeMethods.KEYBDINPUT { wVk = vk } },
    };

    private static NativeMethods.INPUT KeyUp(ushort vk) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        U = new NativeMethods.InputUnion { ki = new NativeMethods.KEYBDINPUT { wVk = vk, dwFlags = NativeMethods.KEYEVENTF_KEYUP } },
    };

    /// <summary>Clipboard formats worth backing up, per DESIGN.md section 6.7.</summary>
    private static readonly string[] BackupFormats =
    {
        DataFormats.UnicodeText,
        DataFormats.Html,
        DataFormats.Rtf,
        DataFormats.Bitmap,
        DataFormats.FileDrop,
    };

    /// <summary>
    /// Captures the current clipboard contents (text, HTML, RTF, bitmap, file drop) so they can
    /// be restored later. <see cref="Clipboard.GetDataObject"/> returns a live COM reference into
    /// the current clipboard, not a disconnected snapshot: once we overwrite the clipboard with
    /// our own raw <c>SetClipboardData</c> calls, that reference stops yielding its old data. So
    /// each present format is read out into a plain, disconnected <see cref="DataObject"/> here.
    /// Returns null if nothing could be captured, meaning the restore step should be a no-op
    /// rather than corrupting whatever is on the clipboard by then.
    /// </summary>
    private static DataObject? BackupClipboard()
    {
        DataObject? snapshot = null;
        RetryClipboard(() =>
        {
            IDataObject? live = Clipboard.GetDataObject();
            if (live is null)
            {
                return;
            }

            var clone = new DataObject();
            bool any = false;
            foreach (string format in BackupFormats)
            {
                try
                {
                    if (live.GetDataPresent(format))
                    {
                        object? data = live.GetData(format);
                        if (data is not null)
                        {
                            clone.SetData(format, data);
                            any = true;
                        }
                    }
                }
                catch (ExternalException)
                {
                    // Skip this one format; still try to capture the others.
                }
            }

            snapshot = any ? clone : null;
        });
        return snapshot;
    }

    /// <summary>
    /// Replaces the clipboard with exactly the given text, plus the marker formats that tell
    /// Windows Clipboard History and Cloud Clipboard to ignore the entry (DESIGN.md section 6.7).
    /// Deliberately bypasses <see cref="Clipboard"/> so no extra formats get added.
    /// </summary>
    private static void SetClipboardTextOnly(string text)
    {
        RetryClipboard(() =>
        {
            if (NativeMethods.OpenClipboard(IntPtr.Zero) == 0)
            {
                throw new ExternalException("OpenClipboard failed.");
            }

            try
            {
                NativeMethods.EmptyClipboard();
                SetUnicodeTextData(text);
                SetDwordFormat("ExcludeClipboardContentFromMonitorProcessing", 1);
                SetDwordFormat("CanIncludeInClipboardHistory", 0);
                SetDwordFormat("CanUploadToCloudClipboard", 0);
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        });
    }

    private static void SetUnicodeTextData(string text)
    {
        int byteCount = (text.Length + 1) * 2; // UTF-16 chars plus null terminator
        IntPtr hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (nuint)byteCount);
        if (hGlobal == IntPtr.Zero)
        {
            return;
        }

        IntPtr locked = NativeMethods.GlobalLock(hGlobal);
        if (locked != IntPtr.Zero)
        {
            byte[] bytes = System.Text.Encoding.Unicode.GetBytes(text + "\0");
            Marshal.Copy(bytes, 0, locked, bytes.Length);
            NativeMethods.GlobalUnlock(hGlobal);
        }

        // Ownership of hGlobal passes to the clipboard on success; we must not free it ourselves.
        NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hGlobal);
    }

    private static void SetDwordFormat(string formatName, int value)
    {
        uint format = NativeMethods.RegisterClipboardFormat(formatName);
        IntPtr hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, sizeof(int));
        if (hGlobal == IntPtr.Zero)
        {
            return;
        }

        IntPtr locked = NativeMethods.GlobalLock(hGlobal);
        if (locked != IntPtr.Zero)
        {
            Marshal.WriteInt32(locked, value);
            NativeMethods.GlobalUnlock(hGlobal);
        }

        NativeMethods.SetClipboardData(format, hGlobal);
    }

    /// <summary>Starts a non-blocking timer that restores the backed-up clipboard after the configured delay.</summary>
    private void StartRestoreTimer(int delayMs)
    {
        _restoreTimer?.Stop();
        _restoreTimer?.Dispose();

        _restoreTimer = new System.Windows.Forms.Timer { Interval = Math.Max(delayMs, 1) };
        _restoreTimer.Tick += (_, _) =>
        {
            _restoreTimer?.Stop();
            _restoreTimer?.Dispose();
            _restoreTimer = null;
            RestoreClipboardBackup();
        };
        _restoreTimer.Start();
    }

    private void RestoreClipboardBackup()
    {
        DataObject? data = _clipboardBackup;
        if (data is not null)
        {
            RetryClipboard(() => Clipboard.SetDataObject(data, copy: true));
        }

        _clipboardBackup = null;
    }

    /// <summary>
    /// Runs a clipboard operation with retries, since the clipboard can be briefly locked by
    /// another app. Swallows failures after the final attempt rather than crashing the app.
    /// </summary>
    private static void RetryClipboard(Action action)
    {
        for (int attempt = 1; attempt <= ClipboardRetryAttempts; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (ExternalException)
            {
                if (attempt == ClipboardRetryAttempts)
                {
                    return;
                }

                Thread.Sleep(ClipboardRetryDelayMs);
            }
        }
    }
}
