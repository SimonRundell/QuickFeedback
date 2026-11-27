using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickFeedback;

/// <summary>
/// Shared colours, fonts and small styling helpers used by <see cref="PopupForm"/> and
/// <see cref="EditorForm"/>, so both read as one consistent, deliberately designed surface
/// rather than default WinForms chrome. Kept in one place so a palette or spacing tweak only
/// needs to happen once.
/// </summary>
internal static class UiTheme
{
    public static readonly Color PageBackground = Color.FromArgb(0xF3, 0xF4, 0xF7);
    public static readonly Color CardBackground = Color.White;
    public static readonly Color Border = Color.FromArgb(0xDC, 0xE0, 0xE6);
    public static readonly Color Accent = Color.FromArgb(0x1D, 0x6F, 0xE0);
    public static readonly Color AccentHover = Color.FromArgb(0x15, 0x5A, 0xB8);
    public static readonly Color AccentTint = Color.FromArgb(0xEA, 0xF2, 0xFD);
    public static readonly Color TextPrimary = Color.FromArgb(0x1F, 0x26, 0x30);
    public static readonly Color TextSecondary = Color.FromArgb(0x6B, 0x73, 0x7D);
    public static readonly Color RowHover = Color.FromArgb(0xF3, 0xF7, 0xFD);

    private const string FontFamily = "Trebuchet MS";

    public static Font Font(float size, FontStyle style = FontStyle.Regular) => new(FontFamily, size, style);

    public enum ButtonKind
    {
        /// <summary>The one default action on a screen: filled with the accent colour.</summary>
        Primary,

        /// <summary>A secondary action: outlined, neutral.</summary>
        Secondary,

        /// <summary>A low-emphasis action, e.g. "Back" or "Cancel": text only, no fill or border.</summary>
        Text,
    }

    /// <summary>Builds a flat, rounded button in one of three visual weights, so actions on the same row are easy to tell apart at a glance.</summary>
    public static Button CreateButton(string text, ButtonKind kind, int height = 34)
    {
        var button = new Button
        {
            Text = text,
            Height = height,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Font = Font(9.5F, kind == ButtonKind.Primary ? FontStyle.Bold : FontStyle.Regular),
        };
        button.FlatAppearance.BorderSize = 0;

        switch (kind)
        {
            case ButtonKind.Primary:
                button.BackColor = Accent;
                button.ForeColor = Color.White;
                button.FlatAppearance.MouseOverBackColor = AccentHover;
                button.FlatAppearance.MouseDownBackColor = AccentHover;
                break;
            case ButtonKind.Secondary:
                button.BackColor = CardBackground;
                button.ForeColor = TextPrimary;
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = Border;
                button.FlatAppearance.MouseOverBackColor = RowHover;
                break;
            case ButtonKind.Text:
                button.BackColor = Color.Transparent;
                button.ForeColor = Accent;
                button.FlatAppearance.MouseOverBackColor = RowHover;
                break;
        }

        ApplyRoundedRegion(button, 6);
        return button;
    }

    /// <summary>Gives a control rounded corners by clipping it to a rounded-rectangle region, re-applied whenever it resizes.</summary>
    public static void ApplyRoundedRegion(Control control, int radius)
    {
        void Apply()
        {
            if (control.Width > 0 && control.Height > 0)
            {
                control.Region = new Region(RoundedRect(new Rectangle(0, 0, control.Width, control.Height), radius));
            }
        }

        control.Resize += (_, _) => Apply();
        Apply();
    }

    public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>
/// Wraps a borderless <see cref="TextBox"/> in a panel that paints its own 1px border, switching
/// from a quiet grey to the accent colour while the text box has focus. The default WinForms
/// <see cref="BorderStyle.Fixed3D"/> look is what makes a plain text box hard to notice; this
/// gives it a clear, deliberate edge instead.
/// </summary>
internal sealed class FieldFrame : Panel
{
    private Color _borderColor = UiTheme.Border;

    public FieldFrame()
    {
        BackColor = UiTheme.CardBackground;
        Padding = new Padding(1);
    }

    /// <summary>Wires up focus tracking so the frame highlights in the accent colour while <paramref name="inner"/> has focus.</summary>
    public TextBox Attach(TextBox inner)
    {
        inner.BorderStyle = BorderStyle.None;
        inner.Dock = DockStyle.Fill;
        inner.Font = UiTheme.Font(9.5F);
        inner.Margin = new Padding(8, 6, 8, 6);
        inner.Enter += (_, _) => SetBorder(UiTheme.Accent);
        inner.Leave += (_, _) => SetBorder(UiTheme.Border);

        var padded = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 6, 8, 6), BackColor = UiTheme.CardBackground };
        padded.Controls.Add(inner);
        Controls.Add(padded);
        return inner;
    }

    private void SetBorder(Color color)
    {
        _borderColor = color;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(_borderColor, 1);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}
