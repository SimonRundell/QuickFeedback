namespace QuickFeedback.Models;

/// <summary>
/// The global hotkey combination used to summon the popup.
/// </summary>
public sealed class HotkeyConfig
{
    /// <summary>Whether Ctrl must be held.</summary>
    public bool Ctrl { get; set; } = true;

    /// <summary>Whether Alt must be held.</summary>
    public bool Alt { get; set; } = true;

    /// <summary>Whether Shift must be held.</summary>
    public bool Shift { get; set; }

    /// <summary>Whether the Windows key must be held.</summary>
    public bool Win { get; set; }

    /// <summary>The non-modifier key, stored as the name of a <see cref="System.Windows.Forms.Keys"/> value (e.g. "Space").</summary>
    public string Key { get; set; } = "Space";
}

/// <summary>
/// Tunable behaviour that is not safe to hard-code, per DESIGN.md section 6.5-6.7.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Whether the clipboard is restored to its previous contents after a paste.</summary>
    public bool RestoreClipboard { get; set; } = true;

    /// <summary>Milliseconds to wait after a paste before restoring the original clipboard.</summary>
    public int RestoreDelayMs { get; set; } = 500;

    /// <summary>Milliseconds to wait after regaining foreground focus before setting the clipboard and sending Ctrl+V.</summary>
    public int PasteDelayMs { get; set; } = 80;

    /// <summary>When true, multi-line text pasted into Excel is wrapped and quoted so it lands in a single cell.</summary>
    public bool ExcelMultilineQuoting { get; set; } = true;
}

/// <summary>
/// Root of the per-user configuration file. See DESIGN.md section 8.3 for the on-disk schema.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Schema version, for forward compatibility.</summary>
    public int Version { get; set; } = 1;

    /// <summary>The global hotkey.</summary>
    public HotkeyConfig Hotkey { get; set; } = new();

    /// <summary>Behaviour settings.</summary>
    public AppSettings Settings { get; set; } = new();

    /// <summary>Always exactly ten templates, slots 1 to 10.</summary>
    public List<Template> Templates { get; set; } = new();

    /// <summary>
    /// Builds the default configuration: the default hotkey and the ten seed templates from DESIGN.md section 8.4.
    /// </summary>
    public static AppConfig CreateDefault()
    {
        var config = new AppConfig();
        string[] titles =
        {
            "Good start",
            "Explain why",
            "Technical terms",
            "Evidence needed",
            "Testing",
            "Spelling and grammar",
            "Meets the criteria",
            "Not yet met",
            "Reference sources",
            "Resubmit",
        };
        string[] texts =
        {
            "Good start. Your structure is clear and you have covered the main points. To move this up a grade, take each point further with a specific example from the scenario.",
            "You have described what happens but not why. Add a sentence that explains the reason, using the correct technical term.",
            "Make sure you use the proper technical vocabulary here. Check the glossary in your unit workbook and swap any everyday words for the correct terms.",
            "This needs evidence. Add a screenshot or a short code extract, and label it so it is clear what the reader should be looking at.",
            "Your testing needs to show expected and actual results side by side. Add a table with the test, the input, the expected result, the actual result and whether it passed.",
            "Please proofread this before resubmitting. There are some spelling and punctuation slips that make a few sentences hard to follow.",
            "This meets the criteria. Well done. For a stretch target, compare your approach with an alternative and justify your choice.",
            "This criterion is not yet met. Re-read the task brief, then add the missing detail. Come and see me if you would like to talk it through.",
            "Please add references for the sources you used. Include the website name, the page title and the date you accessed it.",
            "Make the changes above and resubmit through the assignment by the new deadline. Message me on Teams if anything is unclear.",
        };

        for (int i = 0; i < 10; i++)
        {
            config.Templates.Add(new Template
            {
                Slot = i + 1,
                Title = titles[i],
                Text = texts[i],
            });
        }

        return config;
    }
}
