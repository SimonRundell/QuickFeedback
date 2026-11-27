using System.Text.Json.Serialization;

namespace QuickFeedback.Models;

/// <summary>
/// One of the ten feedback templates shown in the popup.
/// </summary>
public sealed class Template
{
    /// <summary>Slot number, 1 to 10. Slot 10 is triggered by the <c>0</c> key.</summary>
    public int Slot { get; set; }

    /// <summary>Short title shown in bold on the popup row (max 40 chars).</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Full template text, pasted as plain text when the slot is chosen.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>True when both title and text are empty, so the popup shows the slot as "(empty)".</summary>
    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Text);

    /// <summary>The key that selects this slot: digits 1-9 for slots 1-9, and "0" for slot 10.</summary>
    [JsonIgnore]
    public string DigitLabel => Slot == 10 ? "0" : Slot.ToString();
}
