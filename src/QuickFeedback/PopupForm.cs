using System.Drawing;
using System.Windows.Forms;
using QuickFeedback.Models;
using QuickFeedback.Native;

namespace QuickFeedback;

/// <summary>
/// The popup shown when the hotkey fires: a list of the ten templates, and a tweak pad for
/// one-shot edits before pasting. See DESIGN.md sections 4 and 7.1-7.2 for the intended
/// behaviour this implements.
/// </summary>
public sealed class PopupForm : Form
{
    private const int PopupWidth = 520;
    private const int RowHeight = 46;
    private const int FooterHeight = 28;
    private const int ForegroundCheckDelayMs = 150;

    private readonly ConfigService _configService;
    private readonly PasteService _pasteService;
    private readonly AppConfig _config;

    private readonly Panel _listPanel = new();
    private readonly Label _footerLabel = new();
    private readonly Panel _tweakPanel = new();
    private readonly TextBox _tweakBox = new();
    private readonly Button _tweakPasteButton = new();
    private readonly Button _tweakSaveButton = new();
    private readonly Button _tweakBackButton = new();
    private readonly Label _tweakSlotLabel = new();

    private readonly List<RowControls> _rows = new();

    private IntPtr _targetWindow;
    private string? _targetProcessName;
    private int _tweakSlotIndex = -1; // 0-based index into _config.Templates while tweak pad is open
    private bool _isClosing;
    private System.Windows.Forms.Timer? _foregroundCheckTimer;

    /// <summary>Raised when the user asks to open the template editor (F2 or the editor button).</summary>
    public event Action? EditTemplatesRequested;

    private sealed class RowControls
    {
        public required Panel Row { get; init; }
        public required Label Badge { get; init; }
        public required Label Title { get; init; }
        public required Label Preview { get; init; }
        public required Button Pencil { get; init; }
    }

    public PopupForm(ConfigService configService, PasteService pasteService, AppConfig config)
    {
        _configService = configService;
        _pasteService = pasteService;
        _config = config;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        BackColor = Color.White;
        Font = new Font("Trebuchet MS", 9F);
        Width = PopupWidth;

        BuildListPanel();
        BuildTweakPanel();

        Controls.Add(_listPanel);
        Controls.Add(_tweakPanel);

        Deactivate += OnDeactivate;
    }

    private void BuildListPanel()
    {
        _listPanel.Dock = DockStyle.Top;
        _listPanel.AutoSize = false;
        _listPanel.Width = PopupWidth;
        _listPanel.Padding = new Padding(4);

        for (int i = 0; i < 10; i++)
        {
            RowControls row = BuildRow(i);
            row.Row.Top = i * RowHeight;
            _listPanel.Controls.Add(row.Row);
            _rows.Add(row);
        }

        _listPanel.Height = 10 * RowHeight + FooterHeight;

        _footerLabel.Text = "1-0 paste   Ctrl+1-0 tweak first   F2 edit templates   Esc cancel";
        _footerLabel.ForeColor = Color.Gray;
        _footerLabel.Font = new Font("Trebuchet MS", 8F);
        _footerLabel.Top = 10 * RowHeight;
        _footerLabel.Left = 8;
        _footerLabel.AutoSize = true;
        _listPanel.Controls.Add(_footerLabel);
    }

    private RowControls BuildRow(int index)
    {
        var row = new Panel
        {
            Width = PopupWidth - 8,
            Height = RowHeight,
            Left = 0,
            Tag = index,
            Cursor = Cursors.Hand,
        };

        var badge = new Label
        {
            Width = 32,
            Height = 32,
            Top = 7,
            Left = 6,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Trebuchet MS", 11F, FontStyle.Bold),
            BackColor = Color.FromArgb(0, 112, 192),
            ForeColor = Color.White,
        };

        var title = new Label
        {
            Top = 5,
            Left = 46,
            Width = PopupWidth - 46 - 40,
            Height = 18,
            Font = new Font("Trebuchet MS", 9.5F, FontStyle.Bold),
            AutoEllipsis = true,
        };

        var preview = new Label
        {
            Top = 23,
            Left = 46,
            Width = PopupWidth - 46 - 40,
            Height = 18,
            ForeColor = Color.Gray,
            AutoEllipsis = true,
        };

        var pencil = new Button
        {
            Width = 28,
            Height = 28,
            Top = 9,
            Left = PopupWidth - 44,
            Text = "✏", // pencil glyph
            FlatStyle = FlatStyle.Flat,
            Tag = index,
        };
        var toolTip = new ToolTip();
        toolTip.SetToolTip(pencil, $"Edit before pasting (Ctrl+{DigitForIndex(index)})");

        row.Controls.Add(badge);
        row.Controls.Add(title);
        row.Controls.Add(preview);
        row.Controls.Add(pencil);

        var rowControls = new RowControls { Row = row, Badge = badge, Title = title, Preview = preview, Pencil = pencil };

        EventHandler rowClick = (_, _) => PasteSlot(index);
        row.Click += rowClick;
        badge.Click += rowClick;
        title.Click += rowClick;
        preview.Click += rowClick;
        pencil.Click += (_, _) => EnterTweakMode(index);

        return rowControls;
    }

    private static string DigitForIndex(int index) => index == 9 ? "0" : (index + 1).ToString();

    private void BuildTweakPanel()
    {
        _tweakPanel.Dock = DockStyle.Top;
        _tweakPanel.Visible = false;
        _tweakPanel.Width = PopupWidth;
        _tweakPanel.Height = 10 * RowHeight + FooterHeight;
        _tweakPanel.Padding = new Padding(8);

        _tweakSlotLabel.AutoSize = true;
        _tweakSlotLabel.Top = 4;
        _tweakSlotLabel.Left = 4;
        _tweakSlotLabel.Font = new Font("Trebuchet MS", 9F, FontStyle.Bold);

        _tweakBox.Multiline = true;
        _tweakBox.WordWrap = true;
        _tweakBox.ScrollBars = ScrollBars.Vertical;
        _tweakBox.Font = new Font("Trebuchet MS", 10F);
        _tweakBox.Top = 26;
        _tweakBox.Left = 4;
        _tweakBox.Width = PopupWidth - 24;
        _tweakBox.Height = 10 * RowHeight - 40;
        _tweakBox.KeyDown += TweakBox_KeyDown;

        _tweakPasteButton.Text = "Paste (Ctrl+Enter)";
        _tweakSaveButton.Text = "Save to slot (Ctrl+S)";
        _tweakBackButton.Text = "Back (Esc)";

        int buttonsTop = _tweakBox.Top + _tweakBox.Height + 6;
        _tweakBackButton.Top = buttonsTop;
        _tweakBackButton.Left = 4;
        _tweakBackButton.Width = 110;

        _tweakSaveButton.Top = buttonsTop;
        _tweakSaveButton.Left = 118;
        _tweakSaveButton.Width = 160;

        _tweakPasteButton.Top = buttonsTop;
        _tweakPasteButton.Left = 282;
        _tweakPasteButton.Width = 150;

        _tweakBackButton.Click += (_, _) => ExitTweakMode();
        _tweakSaveButton.Click += (_, _) => SaveTweak();
        _tweakPasteButton.Click += (_, _) => PasteTweak();

        _tweakPanel.Controls.Add(_tweakSlotLabel);
        _tweakPanel.Controls.Add(_tweakBox);
        _tweakPanel.Controls.Add(_tweakBackButton);
        _tweakPanel.Controls.Add(_tweakSaveButton);
        _tweakPanel.Controls.Add(_tweakPasteButton);
    }

    /// <summary>
    /// Shows the popup near the current mouse position, clamped to the working area of the
    /// screen it is on, and takes focus. Call once per hotkey press.
    /// </summary>
    public void ShowPopup(IntPtr targetWindow, string? targetProcessName)
    {
        _targetWindow = targetWindow;
        _targetProcessName = targetProcessName;
        _isClosing = false;

        RefreshRows();
        ShowListMode();

        Screen screen = Screen.FromPoint(Cursor.Position);
        Rectangle area = screen.WorkingArea;
        int x = Math.Min(Cursor.Position.X, area.Right - Width);
        int y = Math.Min(Cursor.Position.Y, area.Bottom - Height);
        x = Math.Max(x, area.Left);
        y = Math.Max(y, area.Top);
        Location = new Point(x, y);

        Show();
        Activate();

        _foregroundCheckTimer?.Stop();
        _foregroundCheckTimer?.Dispose();
        _foregroundCheckTimer = new System.Windows.Forms.Timer { Interval = ForegroundCheckDelayMs };
        _foregroundCheckTimer.Tick += (_, _) =>
        {
            _foregroundCheckTimer?.Stop();
            _foregroundCheckTimer?.Dispose();
            _foregroundCheckTimer = null;
            if (IsDisposed || !Visible)
            {
                return;
            }

            if (NativeMethods.GetForegroundWindow() != Handle)
            {
                ForceForeground();
            }
        };
        _foregroundCheckTimer.Start();
    }

    /// <summary>
    /// Fallback described in DESIGN.md section 6.4: attach our thread's input to the current
    /// foreground thread so SetForegroundWindow is allowed to succeed, then detach immediately.
    /// </summary>
    private void ForceForeground()
    {
        IntPtr foreground = NativeMethods.GetForegroundWindow();
        uint foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        uint currentThread = NativeMethods.GetCurrentThreadId();

        if (foregroundThread != currentThread)
        {
            NativeMethods.AttachThreadInput(currentThread, foregroundThread, 1);
        }

        NativeMethods.SetForegroundWindow(Handle);
        Activate();

        if (foregroundThread != currentThread)
        {
            NativeMethods.AttachThreadInput(currentThread, foregroundThread, 0);
        }
    }

    private void RefreshRows()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            Template template = _config.Templates[i];
            RowControls row = _rows[i];
            row.Badge.Text = template.DigitLabel;

            if (template.IsEmpty)
            {
                row.Title.Text = "(empty)";
                row.Title.ForeColor = Color.Gray;
                row.Preview.Text = string.Empty;
                row.Pencil.Enabled = false;
            }
            else
            {
                row.Title.Text = template.Title;
                row.Title.ForeColor = Color.Black;
                row.Preview.Text = SingleLinePreview(template.Text);
                row.Pencil.Enabled = true;
            }
        }
    }

    private static string SingleLinePreview(string text) => text.Replace("\r\n", " ").Replace("\n", " ");

    private void ShowListMode()
    {
        _tweakPanel.Visible = false;
        _listPanel.Visible = true;
        Height = _listPanel.Height;
        _tweakSlotIndex = -1;
    }

    private void EnterTweakMode(int index)
    {
        Template template = _config.Templates[index];
        _tweakSlotIndex = index;
        _tweakSlotLabel.Text = $"Editing slot {template.DigitLabel} — this paste only, unless you save";
        _tweakBox.Text = template.Text;
        _tweakBox.SelectionStart = _tweakBox.Text.Length;
        _tweakBox.SelectionLength = 0;

        _listPanel.Visible = false;
        _tweakPanel.Visible = true;
        Height = _tweakPanel.Height;
        _tweakBox.Focus();
    }

    private void ExitTweakMode()
    {
        _tweakSlotIndex = -1;
        ShowListMode();
        Focus();
    }

    private bool TweakHasUnsavedEdit()
    {
        if (_tweakSlotIndex < 0)
        {
            return false;
        }

        return _tweakBox.Text != _config.Templates[_tweakSlotIndex].Text;
    }

    private void TweakBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            PasteTweak();
        }
        else if (e.Control && e.KeyCode == Keys.S)
        {
            e.SuppressKeyPress = true;
            SaveTweak();
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            ExitTweakMode();
        }
    }

    private void SaveTweak()
    {
        if (_tweakSlotIndex < 0)
        {
            return;
        }

        _config.Templates[_tweakSlotIndex].Text = _tweakBox.Text;
        _configService.Save(_config);
        RefreshRows();
    }

    private void PasteTweak()
    {
        if (_tweakSlotIndex < 0)
        {
            return;
        }

        PasteText(_tweakBox.Text);
    }

    private void PasteSlot(int index)
    {
        Template template = _config.Templates[index];
        if (template.IsEmpty)
        {
            System.Media.SystemSounds.Beep.Play();
            return;
        }

        PasteText(template.Text);
    }

    private void PasteText(string text)
    {
        _isClosing = true;
        Hide();
        _pasteService.Paste(text, _targetWindow, _targetProcessName, _config.Settings);
    }

    /// <summary>Closes the popup without pasting and restores focus to the window that had it before the hotkey fired.</summary>
    private void CancelAndRestoreFocus()
    {
        _isClosing = true;
        Hide();
        if (_targetWindow != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(_targetWindow);
        }
    }

    private void OnDeactivate(object? sender, EventArgs e)
    {
        if (_isClosing)
        {
            return;
        }

        if (TweakHasUnsavedEdit())
        {
            // Spec: do not discard an in-progress tweak when the popup loses focus.
            return;
        }

        CancelAndRestoreFocus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys keyCode = keyData & Keys.KeyCode;
        Keys modifiers = keyData & Keys.Modifiers;

        if (_tweakPanel.Visible)
        {
            // In tweak mode digits type normally; only the shortcuts above apply, handled by the textbox itself.
            return base.ProcessCmdKey(ref msg, keyData);
        }

        if (keyCode == Keys.Escape)
        {
            CancelAndRestoreFocus();
            return true;
        }

        if (keyCode == Keys.F2)
        {
            OpenEditor();
            return true;
        }

        if (TryDigitToIndex(keyCode, out int index))
        {
            if (modifiers == Keys.Control)
            {
                EnterTweakMode(index);
            }
            else if (modifiers == Keys.None)
            {
                PasteSlot(index);
            }

            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Maps both the main keyboard row and the numpad digits to a 0-based slot index, with "0" (or NumPad0) mapping to slot 10.</summary>
    private static bool TryDigitToIndex(Keys keyCode, out int index)
    {
        if (keyCode is >= Keys.D0 and <= Keys.D9)
        {
            int digit = keyCode - Keys.D0;
            index = digit == 0 ? 9 : digit - 1;
            return true;
        }

        if (keyCode is >= Keys.NumPad0 and <= Keys.NumPad9)
        {
            int digit = keyCode - Keys.NumPad0;
            index = digit == 0 ? 9 : digit - 1;
            return true;
        }

        index = -1;
        return false;
    }

    private void OpenEditor()
    {
        _isClosing = true;
        Hide();
        EditTemplatesRequested?.Invoke();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            const int WS_EX_TOOLWINDOW = 0x00000080;
            cp.ExStyle |= WS_EX_TOOLWINDOW; // keep it off Alt+Tab, consistent with ShowInTaskbar = false
            return cp;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _foregroundCheckTimer?.Stop();
            _foregroundCheckTimer?.Dispose();
            _foregroundCheckTimer = null;
        }

        base.Dispose(disposing);
    }
}
