# UI checklist

This page lists the UI problems that Woodpile already had, and how to find them early.
Read it before you write a view, and go through the last section before you open the pull request.
For colors, sizes, roles and dialog rules, see [ui-guidelines.md](ui-guidelines.md).

## Layout and size

| Typical problem | What to do |
|---|---|
| A panel looks right on a large window and is cut on a small one. | Check the smallest window (`MinWidth` and `MinHeight` of the main window) and the smallest panel that the splitters allow. |
| Content is cut, and nothing shows that there is more. | Let one part scroll, with a visible scroll bar. Never use a hidden scroll bar on content that can overflow. The row of repository tabs is the exception: it shows scroll buttons instead of a bar. |
| The whole header scrolls, so buttons and key facts go out of view. | Fix the rows with facts and actions. Only the long text shrinks and scrolls. |
| A larger minimum size solves the problem on your screen. | Keep the minimum small. The window must fit a 1366 x 768 screen at 125 % and a 1080p screen at 175 %, with the task bar. |
| One panel takes all the height and pushes the status bar out. | Cap the minimum height of a panel by the free space. Check it with the conflict banner and the command log open. |
| A list cannot scroll to its last row. | Put the height limit on the list, not only on its grid row. An `Auto` row gives its child endless height, so the list thinks that all rows are visible. |
| An overlay covers a grid, and the minimum heights of the hidden rows push the bottom of the overlay out of the window. | Remove those minimum heights while the overlay is open. Compare with the window edge, not with the size that the grid reports. |
| Several small scroll areas are inside one scroll area. | Prefer one scroll bar for the whole panel. |
| Text or a button covers its neighbor. | Give each item its own grid column. The text column is `*` with trimming, the others are `Auto`. |
| A larger font breaks a fixed height. | Calculate heights from the `UiFont` tokens. Check font size 16. |

## Stability

| Typical problem | What to do |
|---|---|
| Controls move when the user selects another item. | Reserve the space. The height of a header depends on the panel size, not on the content. |
| The panel blinks: it becomes empty, then fills. | Keep the old content until the new content is ready, for at most 200 ms. During that time the old content accepts no action. 200 ms lets a diff show once, with its syntax colors, also in an empty panel. After the limit, plain text shows at once. In Changes, a second move of the selection clears the old diff at once. |
| A button blinks while the user types. | Do not turn it off and on for each check. Change it when the result is known. |
| A late result replaces newer data. | Give each load a generation number or a token. Check it after every `await`, also after `Task.Delay`. |
| A refresh finds the same rows, so the pane keeps old content after an edit on disk. | Compare the state of each shown file (size, time, index entry), also for a new file, a binary file and several files. Replace the content only when it is different. |
| A refresh loses the selection, the focus or the scroll position. | Store the row key before the reset and restore it after. Never restore over a newer choice of the user. |

## Selection, focus and keyboard

| Typical problem | What to do |
|---|---|
| The selection jumps back to an old row, and `Delete` acts on the wrong item. | Before an action, read the row that is selected now. Restore the focus only if the user did not move it. |
| Two lists look selected at the same time. | Decide which list has the selection and clear the others. |
| A row can be reached only with the mouse. | Up and Down stop on every row. Left and Right close and open folders. Enter runs the main action. |
| A hidden or cut control still gets the focus with `Tab`. | Turn it off or remove it from the tab order. |
| The focus is lost after a dialog or a sheet closes. | Return it to the control that had it. |
| The focus frame of a rounded control is a square outline that cuts the corners. | Give the control a focus adorner with the same corner radius as the control. |
| The focus frame is shifted or has uneven gaps around the glyph. | Center it on the visible shape so that the focus frame surrounds the control evenly on all sides; no asymmetric gap or shift. |
| Text sits high in a single-line text box. | Center the content vertically and keep vertical padding out of the field. |
| A screen reader says a class name. | Rows need `ToString()` or `AutomationProperties.Name`. An icon needs a name. "Expand" alone is not enough: say "Expand feature". |

## Text

| Typical problem | What to do |
|---|---|
| A long name, path or commit subject does not fit. | Set a line limit, an ellipsis and a tooltip with the full text. |
| A number is cut, so `12` looks like `1`. | Never cut a number. Shorten the name next to it instead. |
| Buttons do not fit, so they become tiny. | Use shorter labels. Do not scale controls down. Text is at least 11 px and a click target at least 24 px. |
| A message says something that is not true, for example "changes will be lost" on a clean tree. | Show a warning only when it applies. Users stop reading a warning that is always there. |
| A dialog names files that the action does not touch. | Build the text and the action from the same list. |

## Behavior

| Typical problem | What to do |
|---|---|
| A click opens a place that has no solution. | The click on a problem opens the fix for it. |
| A view changes its form without a user action, for example at more than 15 items. | Use a setting that the user can see. Do not switch the form by a hidden limit. |
| One small area has two sources of truth. | A quick button changes the same setting as the Settings window. |
| A dialog tells the user that the action is not available. | Turn the item off and say why in a tooltip. |
| The result of an action is not visible, for example where the stash went. | Say it in the status bar, also when a later step failed. |
| The same fact is on the screen three times. | Remove the copies. Space is short on a small window. |

## Speed

| Typical problem | What to do |
|---|---|
| A list is slow in a large repository. | Use virtual rows. Count the created rows with `GetRealizedContainers()`. Test with about 4000 branches and tags. |
| One click builds the whole list again. | Insert or remove a range with one event. |
| Typing in a filter blocks the window. | Build the rows in `Task.Run` from a snapshot. Apply them on the UI thread, under 50 ms. |

## Before the pull request

Use `tools/ui-shot.ps1` and look at every image yourself. Green CI does not find these problems.

1. Sizes: normal window, smallest window, smallest panel, font size 16.
2. Layouts: Bottom and Right, and the commit window, if the change touches the commit details. Also the narrow and the closed sidebar.
3. Data: short and long text, empty, one item, thousands of items, no parent, many parents.
4. States: loading, error, an operation with conflicts, a detached HEAD.
5. Change the selection quickly with the mouse and the keyboard. Nothing moves, blinks or jumps back.
6. Use the view with the keyboard only.
7. If you changed a shared style, check the other views that use it.
8. In the pull request, say what you did not check.

## Add to this page

When a UI bug gets past a review, add one row here in the same pull request as the fix.
