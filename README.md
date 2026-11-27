# QuickFeedback

A marking assistant for Windows. QuickFeedback sits in the system tray. A global hotkey pops
up a list of ten editable text templates. Pressing a number key pastes that template, as
plain text, at the caret position in whatever app you were just working in (a Teams
assignment feedback box, a Word comment, an Excel cell, anything).

## Running it

QuickFeedback is one portable file, `QuickFeedback.exe`. There is no installer and it needs
no admin rights. Copy it anywhere, including a USB stick or a network share, and run it.
It goes straight to the tray with no window, and shows a balloon tip confirming it is running
and reminding you of the hotkey.

If Windows shows a security warning because the exe came from a network share or a download,
right-click it, choose **Properties**, and tick **Unblock** near the bottom of the General tab.

## Using it

1. Click into the feedback box you are marking in (browser, Word, Excel, anywhere).
2. Press the hotkey. Default: **Ctrl+Alt+Space**.
3. The popup lists your ten templates. Each row shows a number (1-9, then 0 for the tenth),
   a title, and a one-line preview.

You then have two ways to use a template:

- **Press its number (1-9 or 0):** pastes it immediately. Works from the main keyboard row
  or the numpad.
- **Press Ctrl + its number, or click the pencil icon on the row:** opens a tweak pad with
  that template's text, so you can adjust it for this one paste. **Ctrl+Enter** pastes the
  edited text. **Ctrl+S** saves the edit back to the slot permanently (and still waits for
  you to press Ctrl+Enter or Esc afterwards). **Esc** goes back to the list without pasting.
  An unsaved edit in the tweak pad is never discarded just because the popup loses focus.

Press **Esc** at the list to close the popup without pasting anything; focus returns to
whatever you were working in. Press **F2**, or use the tray menu, to edit all ten templates
and the hotkey.

## Tray menu

Right-click the tray icon for **Show templates**, **Edit templates**, **Open config folder**,
**About / Licence**, and **Exit**. Left-click the icon to show the popup; double-click to open
the editor.

## Where your templates are stored

QuickFeedback saves one file per Windows user: `QuickFeedback.<your-username>.local.json`.
It tries to save this next to the exe first (so templates travel with the exe on a shared
network folder, one file per marker). If that folder is not writable, it falls back to
`%APPDATA%\QuickFeedback\`. The editor shows the exact path at the bottom of the window, and
has an **Open config folder** button.

The file is plain JSON. Copying it is how you back up or move your templates; there is no
separate import/export feature.

## The Excel note

Pasting multi-line text into an Excel cell that is *not* in edit mode normally splits each
line into its own row. QuickFeedback detects when the target app is Excel and the template
has more than one line, and wraps the text in double quotes (doubling any quotes already in
it) so it lands in a single cell with line breaks inside it, matching how Excel itself copies
a multi-line cell. This is best effort: if you are already in cell edit mode when you paste,
you will see the literal quote characters instead. Turn this off in the editor
(**Quote multi-line text for a single Excel cell**) if you would rather it never happened.

## Known limits

- If the app you are pasting into is running **elevated** (as administrator) and
  QuickFeedback is not, Windows blocks the synthetic paste (this is UIPI, a Windows security
  feature, not a bug). Not expected during normal marking.
- Some secure input fields (password boxes, some secure browser forms) refuse synthetic
  keyboard input altogether.
- If focus cannot be restored to your previous window within a second or so, QuickFeedback
  leaves the template text on the clipboard and tells you, so you can paste it yourself with
  Ctrl+V.

## Building it

Requires the .NET 8 SDK (or newer, with Windows targeting).

```
dotnet build QuickFeedback.sln
```

To produce the single-file release exe:

```
publish.bat
```

which runs:

```
dotnet publish src\QuickFeedback\QuickFeedback.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

The output exe is roughly 70-150 MB because it bundles the full .NET runtime. That is
expected for a single portable file with no installer.

## Testing

The agent that built this performed smoke testing only (build succeeds, exe starts and shows
a tray icon, config file is created with defaults, hotkey opens the popup, Esc cancels
without pasting, one scripted paste into Notepad). Everything else needs a human, because it
depends on real applications and real keyboard focus. Please run through this checklist
yourself before relying on it for marking:

1. Teams assignment feedback box, in both Edge and Chrome.
2. Word: the document body, and inside a comment bubble.
3. Excel: a cell in edit mode, a cell not in edit mode, pasting a multi-line template into
   each.
4. Tweak pad: edit some text, Ctrl+Enter pastes the edited text, and check the saved template
   is unchanged afterwards. Then Ctrl+S and confirm the template slot is updated.
5. Paste something, then open Win+V (Clipboard History) and confirm the template text is not
   listed there, and that your previous clipboard contents came back after the paste.
6. Close and reopen QuickFeedback and confirm your templates are still there. If more than
   one person uses the same exe on a shared folder, confirm each person gets their own file.
7. Run the exe from a read-only folder (or deny write access to its folder) and confirm it
   falls back to `%APPDATA%\QuickFeedback\`.

A small unit test project for `ConfigService` would be a reasonable, low-cost addition if you
want one later (round trip, corrupt file, missing file, fallback path). Nothing beyond that
is suggested: a large automated end-to-end suite is not worth it for a tool this size.

## Ideas not built in version 1

These were deliberately left out, but could be worth adding later:

- Placeholders such as `{student}` or `{date}` inside templates.
- More than ten templates, or multiple named sets of templates.
- Rich text or images in a template.
- Starting automatically with Windows.
- A dedicated import/export feature (copying the JSON config file already does this).

## Licence

Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International (CC BY-NC-SA 4.0).
See [LICENSE.md](LICENSE.md) for a plain-English summary and a link to the full terms.

Author: Simon Rundell, Programme Leader, Faculty of Cybersecurity and Information Technologies,
Exeter College.
