using System.Drawing;
using System.Windows.Forms;
using QuickFeedback.Models;

namespace QuickFeedback;

/// <summary>
/// Lets the user edit all ten templates, the global hotkey and the behaviour settings.
/// See DESIGN.md section 7.3.
/// </summary>
public sealed class EditorForm : Form
{
    private readonly ConfigService _configService;
    private readonly AppConfig _config;
    private readonly Func<HotkeyConfig, bool> _tryApplyHotkey;
    private readonly HotkeyConfig _originalHotkey;

    private readonly TabControl _tabs = new();
    private readonly TextBox[] _titleBoxes = new TextBox[10];
    private readonly TextBox[] _textBoxes = new TextBox[10];

    private readonly TextBox _hotkeyBox = new();
    private HotkeyConfig _pendingHotkey;

    private readonly CheckBox _restoreClipboardCheck = new();
    private readonly CheckBox _excelQuotingCheck = new();
    private readonly Label _configPathLabel = new();
    private readonly Button _openFolderButton = UiTheme.CreateButton("Open config folder", UiTheme.ButtonKind.Secondary);
    private readonly Button _saveButton = UiTheme.CreateButton("Save", UiTheme.ButtonKind.Primary);
    private readonly Button _cancelButton = UiTheme.CreateButton("Cancel", UiTheme.ButtonKind.Text);

    /// <summary>Raised after a successful save, so the caller can refresh anything showing the config.</summary>
    public event Action? ConfigSaved;

    /// <param name="configService">Used to save the config and to show the config file path.</param>
    /// <param name="config">The live config instance; only written to on Save.</param>
    /// <param name="tryApplyHotkey">
    /// Attempts to register the new hotkey. Implementations should unregister the old one,
    /// try the new one, and re-register the old one if the new one fails (DESIGN.md 6.2).
    /// Returns true only if the new hotkey is now active.
    /// </param>
    /// <param name="focusHotkeyField">When true, the hotkey field gets initial focus instead of the first title box (used when opened after a registration failure).</param>
    public EditorForm(ConfigService configService, AppConfig config, Func<HotkeyConfig, bool> tryApplyHotkey, bool focusHotkeyField = false)
    {
        _configService = configService;
        _config = config;
        _tryApplyHotkey = tryApplyHotkey;
        _originalHotkey = CloneHotkey(config.Hotkey);
        _pendingHotkey = CloneHotkey(config.Hotkey);

        Text = "QuickFeedback — Edit templates";
        AutoScaleMode = AutoScaleMode.None;
        Font = UiTheme.Font(9F);
        BackColor = UiTheme.PageBackground;
        Width = 680;
        Height = 700;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(600, 560);

        BuildTabs();
        BuildFooter();

        Load += (_, _) =>
        {
            if (focusHotkeyField)
            {
                _hotkeyBox.Focus();
            }
            else
            {
                _titleBoxes[0].Focus();
            }
        };
    }

    private static HotkeyConfig CloneHotkey(HotkeyConfig source) => new()
    {
        Ctrl = source.Ctrl,
        Alt = source.Alt,
        Shift = source.Shift,
        Win = source.Win,
        Key = source.Key,
    };

    private void BuildTabs()
    {
        _tabs.Dock = DockStyle.Top;
        _tabs.Height = 420;
        _tabs.Font = UiTheme.Font(9F);
        _tabs.Padding = new Point(14, 6);

        for (int i = 0; i < 10; i++)
        {
            Template template = _config.Templates[i];
            var page = new TabPage($"Slot {template.DigitLabel}") { BackColor = UiTheme.PageBackground };

            var titleLabel = new Label { Text = "Title", Top = 14, Left = 14, AutoSize = true, ForeColor = UiTheme.TextSecondary, Font = UiTheme.Font(8.5F) };
            var titleFrame = new FieldFrame { Top = 32, Left = 14, Width = 600, Height = 30 };
            var titleBox = titleFrame.Attach(new TextBox { MaxLength = 40, Text = template.Title });

            var textLabel = new Label { Text = "Text", Top = 72, Left = 14, AutoSize = true, ForeColor = UiTheme.TextSecondary, Font = UiTheme.Font(8.5F) };
            var textFrame = new FieldFrame { Top = 90, Left = 14, Width = 600, Height = 280 };
            var textBox = textFrame.Attach(new TextBox
            {
                Multiline = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                Text = template.Text,
            });

            page.Controls.Add(titleLabel);
            page.Controls.Add(titleFrame);
            page.Controls.Add(textLabel);
            page.Controls.Add(textFrame);

            _titleBoxes[i] = titleBox;
            _textBoxes[i] = textBox;
            _tabs.TabPages.Add(page);
        }

        Controls.Add(_tabs);
    }

    private void BuildFooter()
    {
        // Anchor is used here instead of Dock=Fill deliberately: with Dock=Fill, every row of this
        // panel except the last failed to paint (confirmed via logged Bounds/Visible — the layout
        // was correct, nothing painted). Reproduced with plain unstyled controls, independent of
        // row index or add order; only reliably fixed by sizing this panel via Anchor + manual
        // Location/Size instead of Dock, so don't change this back to Dock=Fill without re-testing.
        var footer = new TableLayoutPanel
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(16, 14, 16, 14),
            BackColor = UiTheme.PageBackground,
        };

        void Reposition()
        {
            footer.Location = new Point(0, _tabs.Bottom);
            footer.Size = new Size(ClientSize.Width, Math.Max(ClientSize.Height - _tabs.Bottom, 0));
        }
        Reposition();
        Resize += (_, _) => Reposition();
        Load += (_, _) => Reposition();

        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

        var hotkeyRow = BuildHotkeyRow();
        hotkeyRow.Dock = DockStyle.Fill;
        footer.Controls.Add(hotkeyRow, 0, 0);

        var check1 = BuildCheckRow(_restoreClipboardCheck, "Restore clipboard after paste", _config.Settings.RestoreClipboard);
        check1.Dock = DockStyle.Fill;
        footer.Controls.Add(check1, 0, 1);

        var check2 = BuildCheckRow(_excelQuotingCheck, "Quote multi-line text for a single Excel cell", _config.Settings.ExcelMultilineQuoting);
        check2.Dock = DockStyle.Fill;
        footer.Controls.Add(check2, 0, 2);

        var pathLabel = BuildConfigPathRow();
        pathLabel.Dock = DockStyle.Fill;
        footer.Controls.Add(pathLabel, 0, 3);

        var buttonRow = BuildButtonRow();
        buttonRow.Dock = DockStyle.Fill;
        footer.Controls.Add(buttonRow, 0, 5);

        Controls.Add(footer);
    }

    private Control BuildHotkeyRow()
    {
        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 14) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var label = new Label
        {
            Text = "Hotkey — click the box, then press the combination:",
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.Font(8.5F),
            Margin = new Padding(0, 0, 0, 6),
        };

        var frame = new FieldFrame { Width = 200, Height = 32, Margin = new Padding(0) };
        _hotkeyBox.ReadOnly = true;
        _hotkeyBox.TextAlign = HorizontalAlignment.Center;
        _hotkeyBox.Text = HotkeyWindow.Describe(_pendingHotkey);
        _hotkeyBox.KeyDown += HotkeyBox_KeyDown;
        frame.Attach(_hotkeyBox);

        panel.Controls.Add(label, 0, 0);
        panel.SetColumnSpan(label, 1);
        panel.Controls.Add(frame, 0, 1);

        return panel;
    }

    private static Control BuildCheckRow(CheckBox checkBox, string text, bool initialValue)
    {
        checkBox.Text = text;
        checkBox.AutoSize = true;
        checkBox.Checked = initialValue;
        checkBox.ForeColor = UiTheme.TextPrimary;
        checkBox.Margin = new Padding(0, 0, 0, 8);
        return checkBox;
    }

    private Control BuildConfigPathRow()
    {
        _configPathLabel.AutoEllipsis = true;
        _configPathLabel.AutoSize = true;
        _configPathLabel.MaximumSize = new Size(620, 0);
        _configPathLabel.ForeColor = UiTheme.TextSecondary;
        _configPathLabel.Font = UiTheme.Font(8F);
        _configPathLabel.Text = $"Config file: {_configService.ConfigPath}";
        _configPathLabel.Margin = new Padding(0, 4, 0, 0);
        return _configPathLabel;
    }

    private Control BuildButtonRow()
    {
        var row = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 10, 0, 0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _openFolderButton.Width = 160;
        _openFolderButton.Click += (_, _) => OpenConfigFolder();

        _cancelButton.Width = 90;
        _cancelButton.Margin = new Padding(0, 0, 8, 0);
        _cancelButton.Click += (_, _) => Close();

        _saveButton.Width = 100;
        _saveButton.Click += (_, _) => SaveAndClose();

        row.Controls.Add(_openFolderButton, 0, 0);
        row.Controls.Add(new Panel { Width = 1 }, 1, 0);
        row.Controls.Add(_cancelButton, 2, 0);
        row.Controls.Add(_saveButton, 3, 0);

        return row;
    }

    /// <summary>Captures a key combination typed into the hotkey box and validates it per DESIGN.md section 7.3.</summary>
    private void HotkeyBox_KeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        Keys keyCode = e.KeyCode;
        if (keyCode is Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.LWin or Keys.RWin)
        {
            // A bare modifier press is not a complete combination yet; wait for the non-modifier key.
            return;
        }

        var candidate = new HotkeyConfig
        {
            Ctrl = e.Control,
            Alt = e.Alt,
            Shift = e.Shift,
            Win = (ModifierKeys & Keys.LWin) != 0 || (ModifierKeys & Keys.RWin) != 0,
            Key = keyCode.ToString(),
        };

        if (!candidate.Ctrl && !candidate.Alt && !candidate.Win)
        {
            MessageBox.Show(this, "The hotkey needs at least one of Ctrl, Alt or Win.", "Invalid hotkey", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _pendingHotkey = candidate;
        _hotkeyBox.Text = HotkeyWindow.Describe(candidate);
    }

    private void OpenConfigFolder()
    {
        string? folder = Path.GetDirectoryName(_configService.ConfigPath);
        if (!string.IsNullOrEmpty(folder))
        {
            System.Diagnostics.Process.Start("explorer.exe", folder);
        }
    }

    private void SaveAndClose()
    {
        for (int i = 0; i < 10; i++)
        {
            if (_titleBoxes[i].Text.Length > 40)
            {
                MessageBox.Show(this, $"Slot {_config.Templates[i].DigitLabel}: title must be 40 characters or fewer.", "Title too long", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        bool hotkeyChanged = !HotkeysEqual(_pendingHotkey, _originalHotkey);
        if (hotkeyChanged && !_tryApplyHotkey(_pendingHotkey))
        {
            MessageBox.Show(
                this,
                $"Could not register {HotkeyWindow.Describe(_pendingHotkey)}. Another application may already be using it. The previous hotkey is still active.",
                "Hotkey not applied",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            _pendingHotkey = CloneHotkey(_originalHotkey);
            _hotkeyBox.Text = HotkeyWindow.Describe(_pendingHotkey);
            return;
        }

        _config.Hotkey.Ctrl = _pendingHotkey.Ctrl;
        _config.Hotkey.Alt = _pendingHotkey.Alt;
        _config.Hotkey.Shift = _pendingHotkey.Shift;
        _config.Hotkey.Win = _pendingHotkey.Win;
        _config.Hotkey.Key = _pendingHotkey.Key;

        _config.Settings.RestoreClipboard = _restoreClipboardCheck.Checked;
        _config.Settings.ExcelMultilineQuoting = _excelQuotingCheck.Checked;

        for (int i = 0; i < 10; i++)
        {
            _config.Templates[i].Title = _titleBoxes[i].Text;
            _config.Templates[i].Text = _textBoxes[i].Text;
        }

        _configService.Save(_config);
        ConfigSaved?.Invoke();
        Close();
    }

    private static bool HotkeysEqual(HotkeyConfig a, HotkeyConfig b) =>
        a.Ctrl == b.Ctrl && a.Alt == b.Alt && a.Shift == b.Shift && a.Win == b.Win &&
        string.Equals(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
}
