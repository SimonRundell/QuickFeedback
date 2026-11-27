# QuickFeedback: Design Document

Working title: **QuickFeedback**
Target: Windows 10/11, C# WinForms, .NET 8, single-file self-contained .exe
Audience for this document: a Claude terminal agent that will build the application.

---

## 1. Purpose

A marking assistant. While marking student work in a browser (Microsoft Teams Assignments), Word or Excel, the same formative comments get typed again and again. QuickFeedback sits in the system tray. A global hotkey pops up a list of ten editable text templates. Pressing a number key (1 to 0) pastes that template, as plain text, at the caret position in whatever app the user was just working in.

Secondary need: sometimes a comment needs a quick tweak first (for example a mistake many students have made in the same way). The popup must therefore also let the user adjust the text for a single paste before it goes in, without altering the saved template unless they choose to.

## 2. Settled decisions

| Topic | Decision |
|---|---|
| Runtime | .NET 8, `net8.0-windows`, WinForms, self-contained single-file `win-x64` exe |
| Installation | None. One portable .exe, no installer, no registry writes, no admin rights |
| Popup behaviour | Popup **takes focus**, then restores focus to the previous window before pasting |
| Insert method | Plain-text **clipboard paste** (set clipboard, send Ctrl+V, restore old clipboard) |
| Storage | Per-user JSON file next to the exe, falling back to `%APPDATA%\QuickFeedback\` if the exe folder is not writable |
| Hotkey | `RegisterHotKey` (no keyboard hooks). Default `Ctrl+Alt+Space`, configurable |
| Licence | Creative Commons BY-NC-SA 4.0 International (see section 13) |

Do not add a keyboard hook (`SetWindowsHookEx`). Antivirus and college endpoint tools often flag them. `RegisterHotKey` needs no privileges and is enough here.

## 3. Key technical idea: no cursor tracking needed

The original idea was to record the cursor position with `WM_KILLFOCUS`, `WM_ACTIVATE`, `LostFocus` or `Deactivated`. Those are all messages about **our own** windows and cannot see where a caret sits inside another application. Reading carets in other apps is unreliable anyway (browsers draw their own carets and do not expose a Win32 caret, Excel cells have no caret until edit mode).

The simpler and far more robust approach:

1. When the hotkey fires, remember the **top-level foreground window handle** (`GetForegroundWindow`).
2. Show our popup.
3. When the user picks a template, hide the popup and call `SetForegroundWindow` on the remembered window. Windows restores keyboard focus to whichever child control or page element was focused in that window before we took over. The caret is therefore exactly where it was.
4. Send Ctrl+V.

Nothing else needs to be recorded. Never try to move the caret or click anywhere.

## 4. User flow

1. User starts the exe when they begin marking. It goes straight to the tray, no window shown. A balloon tip says it is running and shows the hotkey.
2. User is in Teams (browser), clicks in a feedback box, presses the hotkey.
3. Popup appears near the mouse pointer, clamped to the screen working area, topmost, focused. It lists slots 1 to 0 with a title and a one-line preview.
4. User chooses:
   - **Press 1 to 9 or 0**: paste that template immediately, popup closes.
   - **Press Ctrl + digit** (or click the small pencil button on a row): the template loads into a **tweak pad** (multi-line text box) inside the popup. User edits freely. **Ctrl+Enter** pastes the edited text. **Ctrl+S** saves the edited text back to that slot permanently, then still waits for Ctrl+Enter or Esc. **Esc** returns to the list. The tweak is one-shot unless saved.
   - **Esc**: close popup, return focus to the previous window, paste nothing.
   - **F2** or the "Edit templates" button: open the template editor (section 7.3).
5. After a paste the popup is gone and the app returns to the tray. Total time from hotkey to text: well under a second.

Number keys must work from both the main keyboard row and the numpad. Slot `0` is the tenth template.

## 5. Architecture

Suggested solution layout (agent may adjust names, keep the separation):

```
QuickFeedback/
  QuickFeedback.sln
  DESIGN.md
  README.md
  LICENSE.md
  .gitignore                 (must ignore *.local.json and bin/ obj/ publish/)
  src/QuickFeedback/
    QuickFeedback.csproj
    app.manifest             (asInvoker, PerMonitorV2 DPI, Windows 10/11 compatibility)
    Program.cs               (single instance mutex, ApplicationContext, no main form)
    TrayApplicationContext.cs(NotifyIcon, context menu, owns hidden message window)
    HotkeyWindow.cs          (NativeWindow subclass, RegisterHotKey, WM_HOTKEY event)
    PopupForm.cs             (list + tweak pad, key handling)
    EditorForm.cs            (edit all ten templates, change hotkey)
    PasteService.cs          (focus restore, clipboard handling, SendInput)
    ConfigService.cs         (locate, load, save config atomically)
    Models/AppConfig.cs
    Models/Template.cs
    Native/NativeMethods.cs  (all P/Invoke in one place)
    Resources/app.ico        (simple generated icon is fine)
```

Keep UI code thin. `PasteService` and `ConfigService` contain the logic and should have no UI dependencies other than clipboard access.

Use XML documentation comments (`/// <summary>`) on every public type and member. This stands in for the JSDoc/PHPDoc style used in the author's other projects. Add short inline comments on every P/Invoke explaining what it is for.

## 6. Technical specification

### 6.1 Single instance
Use a named `Mutex` (`Local\QuickFeedback.<username>`). If a second copy starts, signal the first (named `EventWaitHandle`) to show the popup, then exit.

### 6.2 Hotkey
- Hidden `NativeWindow` created with `CreateHandle`, message-only parent (`HWND_MESSAGE`) is fine.
- `RegisterHotKey(handle, id, modifiers | MOD_NOREPEAT, vk)`.
- On `WM_HOTKEY` raise an event on the UI thread.
- If registration fails (another app owns the combination), show a balloon tip and open the editor on the hotkey field. Never crash.
- Hotkey changes in the editor unregister the old one and register the new one immediately, reverting if the new one fails.

### 6.3 Capturing the target window
On hotkey:
```csharp
IntPtr target = NativeMethods.GetForegroundWindow();
if (target == IntPtr.Zero || target == popup.Handle) return;
```
Also record the process name for the target (via `GetWindowThreadProcessId` then `Process.GetProcessById(...).ProcessName`, wrapped in try/catch). It is used for the Excel rule in 6.6.

### 6.4 Showing the popup with focus
- `TopMost = true`, `ShowInTaskbar = false`, `StartPosition = Manual`, position near `Cursor.Position`, clamped to `Screen.FromPoint(...).WorkingArea`.
- Call `Show()`, `Activate()`.
- Because the hotkey counts as recent user input, Windows normally allows the foreground switch. As a fallback, if `GetForegroundWindow()` is not the popup after about 150 ms, use the `AttachThreadInput` trick (attach our thread to the current foreground thread, `SetForegroundWindow(popup)`, detach).

### 6.5 Paste sequence (the critical bit)
Run in this order. Put delays in config with the defaults shown.

1. Build the final text. Normalise line endings to `\r\n`.
2. Hide the popup (`Hide()`, not `Close()`).
3. Wait until the user has released modifier keys. Poll `GetAsyncKeyState` for Ctrl, Alt, Shift, Win up to 400 ms. If still held (for example Ctrl from Ctrl+Enter), send explicit key-up events for them so the target app does not see Ctrl+Shift+V or similar.
4. `SetForegroundWindow(target)`. If the window is minimised (`IsIconic`), `ShowWindow(target, SW_RESTORE)` first.
5. Poll until `GetForegroundWindow() == target`, up to 750 ms. If it never happens, show a tray balloon "Could not return to the previous window" and stop. Leave the text on the clipboard in this failure case so the user can paste by hand.
6. Sleep `pasteDelayMs` (default 80).
7. Back up the clipboard (see 6.7), set our plain text (see 6.7).
8. `SendInput`: Ctrl down, V down, V up, Ctrl up, as one batch of four `INPUT` structs.
9. After `restoreDelayMs` (default 500, use a `System.Windows.Forms.Timer` so nothing blocks) restore the original clipboard. Some apps read the clipboard lazily, so restoring too early causes the old content to be pasted instead.

### 6.6 Excel special case
Pasting multi-line plain text into a selected Excel cell (not in edit mode) splits each line into a separate row. Pasting text wrapped in double quotes, with any inner double quotes doubled, puts the whole thing in a single cell with line breaks, which is the behaviour of copying a multi-line cell from Excel itself.

Rule: if the target process name is `EXCEL` and the text contains a line break and `excelMultilineQuoting` is true (default), wrap and escape the text as above. This is best effort: if the user is already in cell edit mode the quotes would appear literally. Document that in the README and make the setting easy to switch off. The author will verify this behaviour by hand.

### 6.7 Clipboard handling
- WinForms clipboard access needs an STA thread, which the UI thread already is.
- The clipboard can be briefly locked by other apps. Wrap every access in a retry loop (up to 10 attempts, 20 ms apart) catching `ExternalException`.
- Backup: copy the text format and, where cheap, other common formats (`UnicodeText`, `Html`, `Rtf`, `Bitmap`, `FileDrop`). If the original contained something that cannot be copied safely, skip restoring rather than corrupting it. A setting `restoreClipboard` (default true) lets the user turn restoring off.
- Set **only** `UnicodeText` plus these registered formats so Windows clipboard history and cloud sync ignore the entry (otherwise every comment piles up in Win+V history):
  - `ExcludeClipboardContentFromMonitorProcessing` (DWORD 1)
  - `CanIncludeInClipboardHistory` (DWORD 0)
  - `CanUploadToCloudClipboard` (DWORD 0)
- No RTF or HTML formats, so the paste is always plain text.

### 6.8 Known limits to document
- If the target app runs **elevated** (as administrator) and QuickFeedback does not, Windows blocks the synthetic Ctrl+V (UIPI). Not expected in college marking, but note it in the README.
- Some secure input fields refuse synthetic input.
- Unsigned exes launched from a network share may carry a "Mark of the Web". The README should explain how to Unblock the file in Properties if the college machine objects.

## 7. User interface

Font throughout: **Trebuchet MS** (UI text). Use **Courier New** only if a code-style preview is ever needed. Support PerMonitorV2 DPI scaling through the manifest and `Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)`. Keep the look clean and plain: light background, a single accent colour, clear focus rectangle.
App icon has been created in the folder alongside this document: QuickFeedback.ico 

### 7.1 Popup (list mode)
- Width about 520 px, height fits ten rows.
- Each row: a number badge (1 to 9, 0), the title in bold, a single-line grey preview truncated with an ellipsis, a small pencil button (tooltip "Edit before pasting, Ctrl+number").
- Empty slots appear greyed with "(empty)" and ignore the key press (small beep via `SystemSounds.Beep`).
- Footer hint line: `1-0 paste   Ctrl+1-0 tweak first   F2 edit templates   Esc cancel`.
- Mouse click on a row also pastes it. The popup closes if it loses focus (`Deactivate`), unless the tweak pad contains edited text, in which case it stays and does not discard anything.

### 7.2 Popup (tweak pad mode)
- Same form, list replaced by a multi-line `TextBox` (word wrap, vertical scroll, Trebuchet MS 10 pt) pre-filled with the template, caret at the end, all text not selected.
- Buttons: **Paste (Ctrl+Enter)**, **Save to slot N (Ctrl+S)**, **Back (Esc)**.
- Digits type normally here. Number-key shortcuts apply to list mode only.

### 7.3 Template editor
- Opened from the tray menu ("Edit templates"), F2 in the popup, or double-clicking the tray icon.
- Ten rows: slot number, a short **Title** text box (max 40 chars), and a multi-line **Text** box. Rows sit in a scrollable panel or a tab per slot, whichever reads better.
- A hotkey field: the user presses the desired combination while the field is focused; validate it contains at least one of Ctrl/Alt/Win and one non-modifier key.
- Checkboxes for `restoreClipboard` and `excelMultilineQuoting`.
- **Save** writes the config immediately and applies the hotkey. **Cancel** discards. Show the config file path in a read-only label at the bottom so the user knows where their data lives.
- "Open config folder" button (`Process.Start("explorer.exe", folder)`).

### 7.4 Tray
- `NotifyIcon` with context menu: **Show templates**, **Edit templates**, **Open config folder**, **About / Licence**, **Exit**.
- Left click shows the popup. Double click opens the editor.
- Start minimised with a balloon tip. Never show a taskbar button.

## 8. Configuration and storage

### 8.1 File name and location
- File name: `QuickFeedback.<WindowsUserName>.local.json`
- First choice: the same folder as the running exe (`AppContext.BaseDirectory`, but note that for single-file apps `Environment.ProcessPath` directory is the reliable value, so use that).
- Writability test: try to create and delete a temp file in that folder at startup. If it fails, use `%APPDATA%\QuickFeedback\` (create it).
- If a file already exists in the fallback location but the exe folder is now writable, prefer the exe folder and offer nothing fancy: just load whichever exists, preferring the exe folder.
- Because the file name includes the Windows user name, several staff can share one exe on a network folder and each keep their own templates.

### 8.2 Saving
Atomic save: write to `<name>.tmp` then `File.Replace` (or `File.Move` with overwrite). Never leave a half-written config. Keep one `.bak` of the previous version.

### 8.3 Schema (version 1)
```json
{
  "version": 1,
  "hotkey": { "ctrl": true, "alt": true, "shift": false, "win": false, "key": "Space" },
  "settings": {
    "restoreClipboard": true,
    "restoreDelayMs": 500,
    "pasteDelayMs": 80,
    "excelMultilineQuoting": true
  },
  "templates": [
    { "slot": 1, "title": "Good start", "text": "..." }
  ]
}
```
Always exactly ten entries, slots 1 to 10 (slot 10 is key `0`). If the file is missing, create it from the defaults below. If the file is corrupt, rename it to `.corrupt.<timestamp>` and start from defaults, with a balloon tip saying so. Unknown fields must be preserved or ignored without error so future versions can add settings.

### 8.4 Default templates
Seed text, UK English, written to sound like a teacher rather than a form letter. The author will replace them.

1. **Good start**: "Good start. Your structure is clear and you have covered the main points. To move this up a grade, take each point further with a specific example from the scenario."
2. **Explain why**: "You have described what happens but not why. Add a sentence that explains the reason, using the correct technical term."
3. **Technical terms**: "Make sure you use the proper technical vocabulary here. Check the glossary in your unit workbook and swap any everyday words for the correct terms."
4. **Evidence needed**: "This needs evidence. Add a screenshot or a short code extract, and label it so it is clear what the reader should be looking at."
5. **Testing**: "Your testing needs to show expected and actual results side by side. Add a table with the test, the input, the expected result, the actual result and whether it passed."
6. **Spelling and grammar**: "Please proofread this before resubmitting. There are some spelling and punctuation slips that make a few sentences hard to follow."
7. **Meets the criteria**: "This meets the criteria. Well done. For a stretch target, compare your approach with an alternative and justify your choice."
8. **Not yet met**: "This criterion is not yet met. Re-read the task brief, then add the missing detail. Come and see me if you would like to talk it through."
9. **Reference sources**: "Please add references for the sources you used. Include the website name, the page title and the date you accessed it."
10. **Resubmit**: "Make the changes above and resubmit through the assignment by the new deadline. Message me on Teams if anything is unclear."

## 9. Build and publish

`QuickFeedback.csproj` essentials:
```xml
<PropertyGroup>
  <OutputType>WinExe</OutputType>
  <TargetFramework>net8.0-windows</TargetFramework>
  <UseWindowsForms>true</UseWindowsForms>
  <Nullable>enable</Nullable>
  <ImplicitUsings>enable</ImplicitUsings>
  <ApplicationManifest>app.manifest</ApplicationManifest>
  <ApplicationIcon>Resources\app.ico</ApplicationIcon>
  <AssemblyName>QuickFeedback</AssemblyName>
  <EnableWindowsTargeting>true</EnableWindowsTargeting>
  <GenerateDocumentationFile>true</GenerateDocumentationFile>
</PropertyGroup>
```

Publish command (put it in a `publish.bat` at the repo root and in the README):
```
dotnet publish src/QuickFeedback/QuickFeedback.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```
Do **not** enable trimming (`PublishTrimmed`). WinForms is not trim-safe. Expect an exe of roughly 70 to 150 MB, which is accepted.

The output must be one `QuickFeedback.exe` that runs from any folder, including a USB stick or network share, with nothing else alongside it. It must not write anywhere except its own config file(s).

## 10. Testing

The author supervises all testing. The agent performs **smoke testing only**:

- Solution builds with no warnings treated as errors, and the publish command produces one exe.
- Exe starts, shows a tray icon, shows no window, and a second launch does not create a second tray icon.
- Config file is created on first run with the ten defaults, and the path shown in the editor is correct.
- Hotkey opens the popup. Esc closes it without pasting.
- One end-to-end paste into Notepad (the only target the agent can reasonably script) puts the right text in and restores the previous clipboard.

If the agent is not running on Windows, say so, build with `EnableWindowsTargeting`, and mark the runtime smoke tests as pending for the author.

Then hand over this manual checklist in the README for the author to run:

1. Teams assignment feedback box in Edge and Chrome.
2. Word document body, and inside a comment bubble.
3. Excel: a cell in edit mode, a cell not in edit mode, with a multi-line template.
4. Tweak pad: edit text, Ctrl+Enter pastes edited text, saved template unchanged. Ctrl+S then updates the template.
5. Clipboard is restored after paste, and Win+V history shows no template text.
6. Config survives restart and is per Windows user.
7. Run from a read-only folder and confirm the `%APPDATA%` fallback.

Do not write a large automated end-to-end test suite. A small unit test project for `ConfigService` (round trip, corrupt file, missing file, fallback path) is welcome only if it stays small. Suggest further automation in the README rather than building it.

## 11. Out of scope for version 1

Mention these in the README as ideas, do not build them:
- Placeholders such as `{student}` or `{date}`
- More than ten templates or multiple template sets
- Rich text or images
- Start with Windows
- Import and export of template sets (copying the JSON file already does this)

## 12. Order of work for the agent

1. Ask the author up to five questions if anything here is unclear or contradictory. Otherwise proceed.
2. Scaffold the solution, manifest, icon, config models and `ConfigService`.
3. Tray context, single instance, hotkey window.
4. `PasteService` with the sequence in 6.5, tested against Notepad.
5. Popup (list mode, then tweak pad).
6. Editor form.
7. README, LICENSE.md, publish script, smoke tests, then hand over the manual checklist.

Keep code commented in XML doc style. Avoid inline magic numbers: put the delays and limits named in this document into constants or config.

## 13. Licence and documentation

Release under **Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International (CC BY-NC-SA 4.0)**.

The README and an in-app About dialog must include a short precis of the terms, in plain English:

- **Attribution (BY):** you may use and adapt the work as long as you credit the author and indicate any changes.
- **NonCommercial (NC):** you may not use it for commercial purposes.
- **ShareAlike (SA):** if you adapt it, you must release your version under the same licence.

Link to the full terms: https://creativecommons.org/licenses/by-nc-sa/4.0/ (legal code at https://creativecommons.org/licenses/by-nc-sa/4.0/legalcode).

Author line in README and About: Simon Rundell, Programme Leader, Faculty of Cybersecurity and Information Technologies, Exeter College. Do not mention any private company.

The README should also cover: what the tool does, how to run it, the default hotkey, the two paste modes, where the config file lives, the known limits from 6.8, the Excel note from 6.6, and the manual test checklist.

Prose style in all documentation: plain, direct sentences of mixed length, no em-dashes, no marketing language.
