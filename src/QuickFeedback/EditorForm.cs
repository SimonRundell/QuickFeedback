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
    private readonly Button _openFolderButton = new();
    private readonly Button _saveButton = new();
    private readonly Button _cancelButton = new();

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
        Font = new Font("Trebuchet MS", 9F);
        Width = 640;
        Height = 620;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(560, 480);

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

        for (int i = 0; i < 10; i++)
        {
            Template template = _config.Templates[i];
            var page = new TabPage($"Slot {template.DigitLabel}");

            var titleLabel = new Label { Text = "Title", Top = 10, Left = 10, AutoSize = true };
            var titleBox = new TextBox { Top = 28, Left = 10, Width = 560, MaxLength = 40, Text = template.Title };

            var textLabel = new Label { Text = "Text", Top = 58, Left = 10, AutoSize = true };
            var textBox = new TextBox
            {
                Top = 76,
                Left = 10,
                Width = 560,
                Height = 280,
                Multiline = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                Text = template.Text,
            };

            page.Controls.Add(titleLabel);
            page.Controls.Add(titleBox);
            page.Controls.Add(textLabel);
            page.Controls.Add(textBox);

            _titleBoxes[i] = titleBox;
            _textBoxes[i] = textBox;
            _tabs.TabPages.Add(page);
        }

        Controls.Add(_tabs);
    }

    private void BuildFooter()
    {
        var footer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };

        var hotkeyLabel = new Label { Text = "Hotkey (click the box, then press the combination):", Top = 0, Left = 0, AutoSize = true };
        _hotkeyBox.Top = 20;
        _hotkeyBox.Left = 0;
        _hotkeyBox.Width = 220;
        _hotkeyBox.ReadOnly = true;
        _hotkeyBox.Text = HotkeyWindow.Describe(_pendingHotkey);
        _hotkeyBox.KeyDown += HotkeyBox_KeyDown;

        _restoreClipboardCheck.Text = "Restore clipboard after paste";
        _restoreClipboardCheck.Top = 56;
        _restoreClipboardCheck.Left = 0;
        _restoreClipboardCheck.AutoSize = true;
        _restoreClipboardCheck.Checked = _config.Settings.RestoreClipboard;

        _excelQuotingCheck.Text = "Quote multi-line text for a single Excel cell";
        _excelQuotingCheck.Top = 80;
        _excelQuotingCheck.Left = 0;
        _excelQuotingCheck.AutoSize = true;
        _excelQuotingCheck.Checked = _config.Settings.ExcelMultilineQuoting;

        _configPathLabel.Top = 110;
        _configPathLabel.Left = 0;
        _configPathLabel.Width = 600;
        _configPathLabel.AutoEllipsis = true;
        _configPathLabel.ForeColor = Color.Gray;
        _configPathLabel.Text = $"Config file: {_configService.ConfigPath}";

        _openFolderButton.Text = "Open config folder";
        _openFolderButton.Top = 134;
        _openFolderButton.Left = 0;
        _openFolderButton.Width = 160;
        _openFolderButton.Click += (_, _) => OpenConfigFolder();

        _cancelButton.Text = "Cancel";
        _cancelButton.Top = 134;
        _cancelButton.Left = 480;
        _cancelButton.Width = 90;
        _cancelButton.Click += (_, _) => Close();

        _saveButton.Text = "Save";
        _saveButton.Top = 134;
        _saveButton.Left = 380;
        _saveButton.Width = 90;
        _saveButton.Click += (_, _) => SaveAndClose();

        footer.Controls.Add(hotkeyLabel);
        footer.Controls.Add(_hotkeyBox);
        footer.Controls.Add(_restoreClipboardCheck);
        footer.Controls.Add(_excelQuotingCheck);
        footer.Controls.Add(_configPathLabel);
        footer.Controls.Add(_openFolderButton);
        footer.Controls.Add(_cancelButton);
        footer.Controls.Add(_saveButton);

        Controls.Add(footer);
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
