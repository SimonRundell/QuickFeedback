using System.Diagnostics;
using System.Windows.Forms;
using QuickFeedback.Models;
using QuickFeedback.Native;

namespace QuickFeedback;

/// <summary>
/// Owns the tray icon, the hidden hotkey window, the popup and the editor. This is the
/// application's root object; there is no main form (DESIGN.md section 5).
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private const string AboutText =
        "QuickFeedback\n\n" +
        "Simon Rundell, Programme Leader, Faculty of Cybersecurity and Information Technologies, Exeter College.\n\n" +
        "Licensed under Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International (CC BY-NC-SA 4.0).\n" +
        "You may use and adapt this work if you credit the author and say what you changed (Attribution).\n" +
        "You may not use it for commercial purposes (NonCommercial).\n" +
        "If you adapt it, you must release your version under the same licence (ShareAlike).\n\n" +
        "Full terms: https://creativecommons.org/licenses/by-nc-sa/4.0/";

    private readonly ConfigService _configService;
    private readonly AppConfig _config;
    private readonly PasteService _pasteService = new();
    private readonly HotkeyWindow _hotkeyWindow = new();
    private readonly NotifyIcon _trayIcon;
    private readonly PopupForm _popup;
    private readonly EventWaitHandle _showEvent;
    private readonly SynchronizationContext? _syncContext;

    private EditorForm? _editor;

    public TrayApplicationContext(ConfigService configService, EventWaitHandle showEvent)
    {
        _configService = configService;
        _config = configService.Load();
        _showEvent = showEvent;

        Icon appIcon = LoadAppIcon();

        _popup = new PopupForm(_configService, _pasteService, _config);
        _popup.EditTemplatesRequested += () => OpenEditor(focusHotkeyField: false);

        _pasteService.Notice += ShowBalloon;
        _configService.Notice += ShowBalloon;

        _hotkeyWindow.HotkeyPressed += ShowPopupFromHotkey;
        _hotkeyWindow.RegistrationFailed += message =>
        {
            ShowBalloon(message);
            OpenEditor(focusHotkeyField: true);
        };

        _trayIcon = new NotifyIcon
        {
            Icon = appIcon,
            Visible = true,
            Text = "QuickFeedback",
            ContextMenuStrip = BuildContextMenu(),
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowPopupFromHotkey();
            }
        };
        _trayIcon.DoubleClick += (_, _) => OpenEditor(focusHotkeyField: false);

        // Capture the WinForms synchronisation context now, while we are on the UI thread,
        // so the single-instance listener thread can safely hand off to it later.
        _syncContext = SynchronizationContext.Current;
        StartSingleInstanceListener();

        if (!_hotkeyWindow.Apply(_config.Hotkey))
        {
            // HotkeyWindow already raised RegistrationFailed, which shows a balloon and opens the editor.
        }
        else
        {
            _trayIcon.ShowBalloonTip(3000, "QuickFeedback is running", $"Press {HotkeyWindow.Describe(_config.Hotkey)} to open your templates.", ToolTipIcon.Info);
        }
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        }
        catch
        {
            return SystemIcons.Application;
        }
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show templates", null, (_, _) => ShowPopupFromHotkey());
        menu.Items.Add("Edit templates", null, (_, _) => OpenEditor(focusHotkeyField: false));
        menu.Items.Add("Open config folder", null, (_, _) => OpenConfigFolder());
        menu.Items.Add("About / Licence", null, (_, _) => MessageBox.Show(AboutText, "About QuickFeedback", MessageBoxButtons.OK, MessageBoxIcon.Information));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());
        return menu;
    }

    /// <summary>
    /// Listens for a signal from a second launched copy of the exe and shows the popup instead,
    /// per DESIGN.md section 6.1.
    /// </summary>
    private void StartSingleInstanceListener()
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    _showEvent.WaitOne();
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                _syncContext?.Post(_ => ShowPopupFromHotkey(), null);
            }
        })
        {
            IsBackground = true,
            Name = "QuickFeedback.SingleInstanceListener",
        };
        thread.Start();
    }

    private void ShowPopupFromHotkey()
    {
        IntPtr target = NativeMethods.GetForegroundWindow();
        if (target == IntPtr.Zero || target == _popup.Handle)
        {
            return;
        }

        string? processName = TryGetProcessName(target);
        _popup.ShowPopup(target, processName);
    }

    private static string? TryGetProcessName(IntPtr windowHandle)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(windowHandle, out uint processId);
            using Process process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private void OpenEditor(bool focusHotkeyField)
    {
        if (_editor is { IsDisposed: false })
        {
            _editor.Activate();
            return;
        }

        _editor = new EditorForm(_configService, _config, TryApplyHotkey, focusHotkeyField);
        _editor.FormClosed += (_, _) => _editor = null;
        _editor.Show();
        _editor.Activate();
    }

    /// <summary>
    /// Attempts to switch the live hotkey registration to <paramref name="candidate"/>, reverting
    /// to the still-active one in <c>_config.Hotkey</c> if it fails (DESIGN.md section 6.2).
    /// </summary>
    private bool TryApplyHotkey(HotkeyConfig candidate)
    {
        if (_hotkeyWindow.Apply(candidate))
        {
            return true;
        }

        _hotkeyWindow.Apply(_config.Hotkey);
        return false;
    }

    private void OpenConfigFolder()
    {
        string? folder = Path.GetDirectoryName(_configService.ConfigPath);
        if (!string.IsNullOrEmpty(folder))
        {
            Process.Start("explorer.exe", folder);
        }
    }

    private void ShowBalloon(string message)
    {
        _trayIcon.ShowBalloonTip(4000, "QuickFeedback", message, ToolTipIcon.Warning);
    }

    private void ExitApplication()
    {
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _hotkeyWindow.Dispose();
        _popup.Dispose();
        _editor?.Dispose();
        ExitThread();
    }
}
