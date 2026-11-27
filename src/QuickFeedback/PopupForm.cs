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
    private readonly Button _tweakPasteButton = UiTheme.CreateButton("Paste", UiTheme.ButtonKind.Primary);
    private readonly Button _tweakSaveButton = UiTheme.CreateButton("Save to slot", UiTheme.ButtonKind.Secondary);
    private readonly Button _tweakBackButton = UiTheme.CreateButton("Back", UiTheme.ButtonKind.Text);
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
        BackColor = UiTheme.Border; // shows as a thin 1px frame around the whole popup
        Font = UiTheme.Font(9F);
        Width = PopupWidth;
        Padding = new Padding(1);

        BuildListPanel();
        BuildTweakPanel();

        Controls.Add(_listPanel);
        Controls.Add(_tweakPanel);

        Deactivate += OnDeactivate;
    }

    private const int RowGap = 3;
    private const int RowMargin = 8;

    private void BuildListPanel()
    {
        _listPanel.Dock = DockStyle.Top;
        _listPanel.AutoSize = false;
        _listPanel.Width = PopupWidth;
        _listPanel.BackColor = UiTheme.PageBackground;
        _listPanel.Padding = new Padding(RowMargin, RowMargin, RowMargin, 4);

        for (int i = 0; i < 10; i++)
        {
            RowControls row = BuildRow(i);
            row.Row.Top = i * (RowHeight + RowGap);
            _listPanel.Controls.Add(row.Row);
            _rows.Add(row);
        }

        int listHeight = 10 * (RowHeight + RowGap) - RowGap + RowMargin + FooterHeight;
        _listPanel.Height = listHeight;

        _footerLabel.Text = "1-0 paste   ·   Ctrl+1-0 tweak first   ·   F2 edit templates   ·   Esc cancel";
        _footerLabel.ForeColor = UiTheme.TextSecondary;
        _footerLabel.Font = UiTheme.Font(8F);
        _footerLabel.Top = 10 * (RowHeight + RowGap) - RowGap + 6;
        _footerLabel.Left = RowMargin;
        _footerLabel.AutoSize = true;
        _listPanel.Controls.Add(_footerLabel);
    }

    private RowControls BuildRow(int index)
    {
        var row = new Panel
        {
            Width = PopupWidth - RowMargin * 2,
            Height = RowHeight,
            Left = RowMargin,
            Tag = index,
            Cursor = Cursors.Hand,
            BackColor = UiTheme.CardBackground,
        };
        UiTheme.ApplyRoundedRegion(row, 8);

        var badge = new Label
        {
            Width = 28,
            Height = 28,
            Top = (RowHeight - 28) / 2,
            Left = 10,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = UiTheme.Font(10.5F, FontStyle.Bold),
            BackColor = UiTheme.Accent,
            ForeColor = Color.White,
        };
        UiTheme.ApplyRoundedRegion(badge, 14);

        var title = new Label
        {
            Top = 6,
            Left = 48,
            Width = PopupWidth - RowMargin * 2 - 48 - 40,
            Height = 18,
            Font = UiTheme.Font(9.5F, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoEllipsis = true,
        };

        var preview = new Label
        {
            Top = 24,
            Left = 48,
            Width = PopupWidth - RowMargin * 2 - 48 - 40,
            Height = 18,
            Font = UiTheme.Font(9F),
            ForeColor = UiTheme.TextSecondary,
            AutoEllipsis = true,
        };

        var pencil = new Button
        {
            Width = 28,
            Height = 28,
            Top = (RowHeight - 28) / 2,
            Left = row.Width - 38,
            Text = "✏",
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            ForeColor = UiTheme.TextSecondary,
            Tag = index,
        };
        pencil.FlatAppearance.BorderSize = 0;
        pencil.FlatAppearance.MouseOverBackColor = UiTheme.RowHover;
        UiTheme.ApplyRoundedRegion(pencil, 14);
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

        EventHandler onEnter = (_, _) => row.BackColor = UiTheme.RowHover;
        EventHandler onLeave = (_, _) => row.BackColor = UiTheme.CardBackground;
        row.MouseEnter += onEnter;
        row.MouseLeave += onLeave;
        badge.MouseEnter += onEnter;
        badge.MouseLeave += onLeave;
        title.MouseEnter += onEnter;
        title.MouseLeave += onLeave;
        preview.MouseEnter += onEnter;
        preview.MouseLeave += onLeave;

        return rowControls;
    }

    private static string DigitForIndex(int index) => index == 9 ? "0" : (index + 1).ToString();

    private readonly FieldFrame _tweakFrame = new();

    private void BuildTweakPanel()
    {
        _tweakPanel.Dock = DockStyle.Top;
        _tweakPanel.Visible = false;
        _tweakPanel.Width = PopupWidth;
        _tweakPanel.Height = 10 * RowHeight + FooterHeight;
        _tweakPanel.BackColor = UiTheme.PageBackground;
        _tweakPanel.Padding = new Padding(RowMargin);

        _tweakSlotLabel.AutoSize = true;
        _tweakSlotLabel.Top = 4;
        _tweakSlotLabel.Left = RowMargin;
        _tweakSlotLabel.Font = UiTheme.Font(9F, FontStyle.Bold);
        _tweakSlotLabel.ForeColor = UiTheme.TextPrimary;

        _tweakBox.Multiline = true;
        _tweakBox.WordWrap = true;
        _tweakBox.ScrollBars = ScrollBars.Vertical;
        _tweakFrame.Attach(_tweakBox);
        _tweakFrame.Top = 26;
        _tweakFrame.Left = RowMargin;
        _tweakFrame.Width = PopupWidth - RowMargin * 2 - 2;
        _tweakFrame.Height = 10 * RowHeight - 44;
        _tweakBox.KeyDown += TweakBox_KeyDown;

        var tip = new ToolTip();
        tip.SetToolTip(_tweakBackButton, "Esc");
        tip.SetToolTip(_tweakSaveButton, "Ctrl+S — updates the saved template");
        tip.SetToolTip(_tweakPasteButton, "Ctrl+Enter");

        int buttonsTop = _tweakFrame.Top + _tweakFrame.Height + 10;
        _tweakBackButton.Top = buttonsTop;
        _tweakBackButton.Left = RowMargin;
        _tweakBackButton.Width = 80;

        _tweakSaveButton.Top = buttonsTop;
        _tweakSaveButton.Width = 140;
        _tweakSaveButton.Left = PopupWidth - RowMargin * 2 - _tweakSaveButton.Width - 130 - 10;

        _tweakPasteButton.Top = buttonsTop;
        _tweakPasteButton.Width = 130;
        _tweakPasteButton.Left = PopupWidth - RowMargin * 2 - _tweakPasteButton.Width + RowMargin;

        _tweakBackButton.Click += (_, _) => ExitTweakMode();
        _tweakSaveButton.Click += (_, _) => SaveTweak();
        _tweakPasteButton.Click += (_, _) => PasteTweak();

        _tweakPanel.Controls.Add(_tweakSlotLabel);
        _tweakPanel.Controls.Add(_tweakFrame);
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
                row.Title.ForeColor = UiTheme.TextSecondary;
                row.Preview.Text = string.Empty;
                row.Pencil.Enabled = false;
            }
            else
            {
                row.Title.Text = template.Title;
                row.Title.ForeColor = UiTheme.TextPrimary;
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
