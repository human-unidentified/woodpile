# UI guidelines

Read this page before you change the look of a dialog or a screen.
The values come from the approved dialog design and are used in the code.
Use the shared helpers and tokens. Do not copy a helper into a dialog.


## Principle: explicit and predictable

Woodpile should feel like a polished Windows 11 or macOS app. It should not feel like a tool that is powerful but hard to use.

- Prefer explicit and predictable behavior. Do not add complexity that the user did not ask for.
- A control does one thing. Its label or tooltip says what it does.
- Do not add a hidden mode, a gesture or an extra setting when a visible control does the job.
- Each setting has one source of truth. A quick toggle near a list changes the same setting as Settings.
- A click selects. A visible chevron, a double-click, Enter, or the Left and Right keys expand and collapse.
- Follow the platform conventions of Windows 11 and macOS. Fewer options that work well are better than many options.
- If you are not sure, copy the behavior of a mature app (SourceTree, Fork, JetBrains IDEs, VS Code). Name that app in the plan or the pull request.

## Design system

The look comes from `src/Woodpile.App/Themes/`. A view chooses a role. It does not set a number or a color.
`UiStyleGuardTests` checks this rule. The test reads the app sources and fails on a violation.

### Text roles

Put one role class on a `TextBlock`. Add a color class when needed. Do not set `FontSize` or `FontWeight`.

| Class | Size | Use |
|---|---|---|
| `display` | 24 semibold | Big number or title on an empty screen. |
| `heading` | 16 semibold | Question in Confirm and Error, page title. |
| `subtitle` | 14 semibold | Section title, commit subject. |
| `body` | 14 | Labels, fields, options, buttons. |
| `title` | 13 semibold | Row title in a list. |
| `item` | 13 | Row text in a list. |
| `caption` | 12 | Hints, URLs, footer message. |
| `meta` | 11 | Small details: date, author, file history line. |
| `badge` | 10 | Digits in a badge only. |
| `mono` | 12 | SHA, paths, command output. Use `mono meta` for 11. |

Color classes: `muted`, `accent`, `ok`, `warn`, `danger`, `onAccent`. Add `strong` for the text color with semibold weight. History uses `strong` on the text of the HEAD row (the commit that is checked out).

### Colors

All colors are tokens in `Themes/Tokens.axaml`, for the light and the dark theme. Use `{DynamicResource WpTextBrush}` and the other `Wp...Brush` keys.
The accent comes from the system or from Settings. Use `WoodpileAccentBrush` for fills, `WoodpileAccentTextBrush` for text and `WoodpileAccentForegroundBrush` for text on a fill. `AccentColors` makes them reach the contrast limits.
A row of a list uses `WpRowHoverBrush` under the pointer, not `WpHoverBrush`. The highlight is off by default: while `Settings > Appearance > Highlight rows under the pointer` is off, this brush is transparent (`RowHighlight`).

### Spacing and shapes

Spacing uses the 4/8 grid. Tokens: `Space2`, `Space4`, `Space8`, `Space12`, `Space16`, `Space24`.
In markup use `{StaticResource Space8}` for `Spacing`, `ColumnSpacing` and `RowSpacing`. In code use `UiTokens.Space(8)`.
`MainWindow.axaml` and the views that came out of it still have old numeric `Margin`, `Padding`, `CornerRadius` and `BorderThickness`. The allow list covers them. Do not add new ones. Use a token or a panel class.

### Control and panel styles

- Buttons: `flat`, `tb`, `tbig`, `it`, `outline`, `primary`, `danger`, `mini`, `icon`, `status`, `compact`, `link`, `diffTool`, `noticeLink`.
  A pressed button is darker than a hovered button (`WpPressedBrush`). `status` is gray on purpose, because the status bar is secondary.
  Keyboard focus draws the frame with the rounded corners of the button, not as a square outline. Check boxes and radio buttons frame their 20 px glyph with an even gap.
- A single-line text box centers its text and placeholder vertically. A multiline text box (`AcceptsReturn`) keeps top alignment and its top and bottom padding.
- A main toolbar button is `ToolbarButton` with `Icon`, `Label` and, for a number on the icon, `Count` and `HasCount`. The arrow with the menu of a split button is a `tbig menuArrow` button right after it, as after Pull. Connect the two with `SplitButtonMenu.Attach`: both parts light up together and the menu starts at the left edge of the pair.
- The main toolbar stays on one row. Use `Space2` inside groups and `Space16` between them. Keep Commit, Pull, Push and Fetch on the left, followed by repository actions and a separate Discard group. Align tools on the right. When they do not fit, replace the tools with More and then move additional actions into it from right to left, keeping the first four buttons visible.
- The item that does the same as a double click is bold (`MenuItem.defaultAction`). Use `isDefault` of `MenuBuilder`. A disabled item is never bold, and a menu has at most one bold item.
- A diff with a title and the `Inline | Side by side` switch is `DiffPane` with `Title` and `Lines`.
- The buttons of a diff header are `DiffToolbar`. Its buttons are `mini icon diffTool`. The options menu holds the whitespace options and `Compact line height`. The class `on` shows that the diff leaves changes out.
- `HiddenChangesNotice` says that the ignore options hide changes. Its `noticeLink` button shows them.
- `LargeDiffNotice` says that a diff is too large to show. Its `noticeLink` button `Show anyway` reads all of it. Its state is `LargeDiffState`, one for each diff pane.
- `ImageDiffView` shows the old and the new version of an image side by side. Each one has a `Border.imageFrame` (`removed` or `added`) over the checker brush `WpCheckerBrush`. A picture is never larger than its pixel size. A changed picture that is shown alone has the switch `2-up` / `Swipe` / `Onion skin` under it, with a slider (`Slider.imageSlider`) for the last two. A picture that is shown alone keeps a readable height in a low pane, and the view scrolls. Do not use it for text formats such as SVG.
- A diff of several files starts each file with a file header bar (`DiffFileHeader`): `WpPaneBrush`, a `WpBorderBrush` line above and below, the path in the bold diff font at 12 px from the left, height twice the font size and at least 24 px, and 8 px above every bar but the first row. A path that does not fit is cut at its start. A diff of one selected file has no bar, because the pane header names the file; Compare branches and file history are exceptions and keep the bar. `DiffFileHeaderBar` is the same bar for the pictures of a list.
- The bar of the file at the top of a diff stays there until the next one pushes it out. It takes clicks, and a jump to a row puts the row below it.
- A sidebar section header is `SidebarSectionHeader` with `Title`, `Count` and `IsExpanded`. Do not copy its markup.
- Panels: `card`, `paneBar`, `paneBar commitHeader`, `paneHeader`, `banner`, `operation`, `statusBar`, `lineTop`, `lineBottom`, `lineLeft`, `lineRight`.
  `operation` is the yellow banner for a merge, rebase, cherry-pick or revert. Add `ok` when no conflict is left: the banner turns green (`WpOkBgBrush`, `WpOkBrush`). `warnDot` and `okDot` are the round status icons in its header.
- A notice that can appear at any time, for example the slow `git status` notice, is a status bar button with a flyout. It covers and moves nothing.
- A `TextBlock` with `resolved` is muted and struck through. The operation banner uses it for a file that is resolved.
- Text boxes: `compact`, `mono`, `message`, `error`.
- `TextBlock.statusBranch` limits the width of the branch name in the status bar, so the message and the buttons stay visible.
- Tree rows: `Border.treeRow` is one row of a sidebar tree (small left padding, minimum height 28). Add `folder` for a folder row, which shows the list selection. A leaf that is a button uses `it treeRow`. `TreeChevron` opens and closes a folder in every tree list and fills the row height. Its row is an `IExpandableRow`. Do not copy its markup.
- Changed-file trees: `Grid.fileTreeRow` is a folder row or a file row of the tree (minimum height 24). `Panel.chevronSpace` keeps the place of the chevron in a file row. `TextBlock.count` is the file count at the right of a folder row. In Changes each row also has a `CheckBox.row`, after the place of the chevron, so a tree row is as high as a row of the flat list. `Border.listHeaderButton` holds a button at the right of a list title. `Grid.commitRow` is one commit row of the branch comparison dialog (minimum height 24). Add `twoLine` when the row has two lines of text, so the focus frame does not cut them.
- In a branch tree, the solid highlight follows the list selection only. A branch at the selected commit gets a dot (`Panel.commitMark` with `Ellipse.commitMark`). Do not fill a row that is not selected.
- `Border.fileStatus` is the status icon of a file. The class of the status (`added`, `modified`, `deleted`, `renamed`, `untracked`, `conflict`) sets the color and the sign.
- On/off button with only an icon: `ToggleButton.icon`. A frame and a fill show that it is on. It has a tooltip that says what a click does, and a name for screen readers.

If no role fits, add it to `Themes/Styles.axaml` and to this page first. Then use it.
Add new styles at the end of their section. If two styles of the same level set one property, the style declared later wins.

### Exceptions

Some values are data, not design: the font the user picks, the hex field, a brush to measure text.
Add such a line to `tests/Woodpile.Tests/App/UiStyleAllowList.txt`:

```
path | rule | exact trimmed source line (or * for the whole file) | reason
```

The test fails when a line has no reason or when the code no longer needs the line.
Do not add a line to hide a new violation. Fix the view.

### Rules for every screen

- Do not pass meaning by color alone. Add a letter, a sign, an icon or a word.
- The diff marks lines with `+` and `-` in every mode.
- Changed words inside a changed line have a stronger background (`WpAddWordBgBrush`, `WpDelWordBgBrush`). A line pair with little in common gets none.
- Diff search matches use the translucent `WpDiffFindBrush` behind the text, without replacing syntax colors or selection. `WpDiffFindCurrentBrush` outlines the current match.
- Text has at least 4.5:1 contrast in both themes on the background, pane, card and selection. Accent fills and control borders have at least 3:1. Check all accent presets and the system accent. `AccentContrastTests` does this.
- Text is at least 11 px. 10 px is only for digits in a badge.
- A click target is at least 24 px high.
- A window or banner has one main button. It names the action. `Close`, `OK` and `Cancel` are never the main button. One exception: Settings shows every change at once as a preview, and its main button is `OK`. `OK` saves the changes. `Cancel`, `Esc` and the window close button undo them.
- Arrows and shapes, such as an up arrow, a right arrow or a dot, do not replace icons. Use `StrokeIcon` or words.
- A button without text has `ToolTip.Tip` and `AutomationProperties.Name`.
- A sidebar row has a tooltip on the whole row and an `AutomationProperties.Name` with its full name and state, not only on a trimmed text. A decorative state icon is hidden from the automation tree when the row already says the state.
- A worktree row shows activity with color and words. The indicator keeps `WpWarnBrush` for idle and `WpOkBrush` for active, and the row text, tooltip and accessible name say `active` or `idle` when the time is known. Do not add a spinner, a check mark or animation.
- A placeholder shows an example value, not the label. A tooltip adds new information.
- Do not show raw exception text. Say what failed and what to do. Write details to the log file (`UiErrors.Failed`).
- Do not write `(s)`. Use the right plural form.
- The current branch is always at the left of the status bar.
- The status bar shows no normal state (`0`, `off`, `idle`). The `warn` color means the user must act.

### Disable, do not refuse

- If the app knows from memory that an action cannot run, turn the menu item or button off. Memory means the view model, the sidebar data or the selected row. Add a tooltip that says why. Use `ToolTip.SetShowOnDisabled` on a menu item.
- Do not open a message window after the click for such a case.
- Never add a git call or a network call to open a menu or to an enabled-state binding.
- A check that needs git or the network can run after the click. Then a message window is fine.
- Put the rule in a small static class in `Woodpile.App.ViewModels`, such as `DisabledActionRules` or `PullRequestBranchRule`, and test it. Keep the old check in the handler as a safety net, but without a window when the item is off.

### Context menus

- All items of a menu are always there. An item that cannot run now is off and has a tooltip with the reason. Do not hide it.
- Put a separator between groups. The frequent actions are on the first level, and rare variants are in a submenu.
- A dangerous item is the last item of its group and uses `WpDangerBrush`.
- `…` means that a window or a question opens first. Use the one character, not three dots.
- When HEAD is detached, write `HEAD` where the branch name goes.

### Resizable windows and forms

- A splitter in a pane saves its size only after a drag. A small window clamps the saved size on screen and does not overwrite it. A list title below a splitter has the class `belowSplitter`.
- A splitter between two areas needs a line beside it, for example `Border.lineRight` on the list. Give the other side a minimum size. The shared `GridSplitter` style draws a line on hover, so set `ResizeDirection`.
- A path, command, URL or pattern field fills the row (`EditorWidth.Fill`). A fixed width is only for numbers, hex values and font size.
- A settings row uses `FormRow`. The editor is always in the same row as the label. The label column is 240 wide, and 180 wide when the page is narrower than 600. A label has at most 2 lines. In a row with a check box, a click on the label toggles it (`FormRow` does this). Do not move the editor under the label.
- A multiline field has no `Height`. Give it `MinHeight` and a `*` row in a resizable window.
- A resizable window sets `MinWidth` and `MinHeight`. At the minimum size, labels use at most 2 lines, no row is cut and the buttons are visible. The minimum height of the main window grows with the UI font, up to the working area of the screen.
- Text with `TextTrimming` has a tooltip with the full text. A path is cut on the left (`PrefixCharacterEllipsis`).

### Top-level windows

A top-level window is a window with its own entry on the task bar, such as `Browse files`. It is not a dialog.

- It has no owner and no footer. It is not a `DialogBase`. It sets `MinWidth` and `MinHeight`.
- Its title does not end with `— Woodpile`. `tools/ui-shot.ps1 -Main` finds the main window by that ending.
- It uses `WindowFonts.Attach` for the UI font and `WindowPlacement.EnsureVisible` for the place on the screen.
- It does not save settings itself. It gives its size and place to `MainWindowViewModel`, the only owner of the settings file.
- When it closes, it unsubscribes from the events of its tab, cancels its git calls and frees its caches.

## Dialogs

| Topic | Rule |
|---|---|
| Text | Use the roles from the Design system section: `body` for labels, fields, options and buttons, `caption` for hints, URLs and the footer message, `heading` only for the question in Confirm and Error, `mono` for SHA, paths, command output and the editor command. Do not use `meta` or `item` in dialogs. |
| Spacing (4/8 grid) | Body padding 24. Label to field 8. Field to field 16. Fields to options 24. Option to option 12. Option label to its hint 2. Footer padding 24 on the sides and 16 on top and bottom. Gap between buttons 8. |
| Labels | A label is above its field. It has the `WpTextBrush` color and normal weight. There is no label column. Options start at the same left edge as fields. Use `Form()`, `AddRow` and `Labeled`. |
| Fields | A field has the default Fluent height (32) and full width. Two short fields can share a row: 160 px and the rest, with a 16 px gap. |
| Options | Use `Option(...)` and `Options(...)` from `DialogBase`. The check box is 20 px, has an accent fill and is centered on the first line of its label. The hint is 12 px, `WpMutedBrush`, under the label. |
| Dangerous option | The label keeps the `WpTextBrush` color. When the option is on, a warning banner (`WpWarnBgBrush`, radius 4, padding 12) shows under the options. The main button becomes `danger` and names the action. |
| Context line | The first line of the body. The text is `WpMutedBrush`. The object name is `WpTextBrush` and semibold, in the normal font. Mono is only for a path. Counters such as `1 commit` go here, not in the footer. Use `SetContext`. |
| Footer | Buttons are on the right: height 32, minimum width 96, side padding 16, font 14. On the left is only a validation message (12 px, `WpDangerBrush`) or one secondary button, for example `Copy`. |
| Buttons | `primary` uses the accent. `danger` uses `WpDangerBrush` with `WpDangerForegroundBrush`. On hover the opacity is 0.9. On press it is 0.8. |
| Validation | Before the first edit there is no error, and the main button is off. After an edit the field has a red border and the footer shows the message. |
| Focus on open | The first empty text field. If there is none, the default button. Select the text only when the dialog asks you to replace it, for example a rename. Use `SetInitialFocus`. |
| Dangerous action | `Cancel` is the default button and has the focus. This also applies to a move to the Recycle Bin. See `AGENTS.md`, section Safety. |

## Screens and panels

- A 1 px `WpBorderBrush` line separates two columns and closes the edge of a panel. A panel does not end without a line.
- The header of a pane has the same height and the same bottom line as the header of the pane next to it, so the lines are at one level.
- An empty list shows a gray hint line, not a blank area. The hint says what to do, for example `No staged files. Select files below and press Space or Stage all.`
- The status or error of a field is under the field, in the width of the field. A long value is shortened and the tooltip shows it in full.
- A tooltip opens at the element, not under the pointer, and does not cover the element.
- In a low window the Changes view gets the class `compact`: smaller headers and paddings and a two-line message box. The left column scrolls when this is not enough. The row with the Commit button never scrolls.
- The scroll bar does not lie on content. A scroll area that shows a vertical scroll bar has the padding `WpScrollBarGutter` (12 px on the right). Use `ScrollGutter` in code. Do not write the number in markup.
- The author column of the blame view shows the short SHA, the author and the relative date in the diff font. Repeated lines of one commit stay empty, and a 1 px `WpBorderBrush` line separates groups. Text shows the age. The 4 px strip at the left edge (`WpBlameAge0Brush` to `WpBlameAge4Brush`, newest to oldest) is only an extra hint. A dashed strip and the word `Uncommitted` mark lines that are not committed yet.
- Blame opened from commit details or Changes has a flat file list on the left. A page narrower than 720 px hides the list, and the arrows in its header still change the file. A file without blame stays in the list, and the page says why.
- A text box for a commit message uses the classes `compact message` and the diff font. The class `message` sets the `WpInputBrush` background. Put a `ColumnGuideLine` in the same grid cell to draw the guide line with `WpGuideBrush`.
- In Browse files > History the commit list is above the diff, with a draggable splitter between them. Each area scrolls on its own and the splitter position is not saved. The `First-parent` check box has its tooltip on the row container. The Optimize hint sits above the list with an `Optimize` button. A folder shows the subfolder and rename notices in the status area, also when the list is empty.

## Check a change

1. Run the app on the demo repository (see `docs/contributing.md`, section UI check).
2. Check the changed views yourself in the light theme with `tools/ui-shot.ps1`. Do not attach screenshots to the pull request and do not commit them, except the README image, which must always combine the light and dark themes. Check the dark theme only when the user explicitly requests it; the README image is the exception. If your tool has subagents, a cheaper subagent may review the images.
3. Always check two sizes. The first is the normal size. The second is the minimum size: the smallest window and the smallest panel that the splitters allow. Use short and long text at both sizes.
4. Nothing may be cut without an ellipsis or a visible scroll bar.
5. Compare the screens with the rules above. Fix the differences before you open the pull request.
6. Go through the last section of [ui-checklist.md](ui-checklist.md).
