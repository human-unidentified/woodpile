# UI guidelines

Read this page before you change the look of a dialog or a screen.
The values come from the approved dialog design and are used in the code.
Use the shared helpers and tokens. Do not copy a helper into a dialog.

## Dialogs

| Topic | Rule |
|---|---|
| Font sizes | Body text is 14 (`UiFont14`): labels, fields, options, buttons. Caption is 12 (`UiFont12`): hints, URLs, footer message. Heading is 16 semibold (`UiFont16`): only the question in Confirm and Error. Mono is 12 (`UiFont12`, `Mono`): only SHA, paths, command output and the editor command. Do not use `UiFont11` or `UiFont13` in dialogs. |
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
| Dangerous action | `Cancel` is the default button and has the focus. See `AGENTS.md`, section Safety. |

## Screens and panels

- A 1 px `WpBorderBrush` line separates two columns and closes the edge of a panel. A panel does not end without a line.
- The header of a pane has the same height and the same bottom line as the header of the pane next to it, so the lines are at one level.
- An empty list shows a gray hint line, not a blank area. The hint says what to do, for example `No staged files. Select files below and press Space or Stage all.`
- The status or error of a field is under the field, in the width of the field. A long value is shortened and the tooltip shows it in full.
- A tooltip opens at the element, not under the pointer, and does not cover the element.
- The scroll bar does not lie on content. A scroll area that shows a vertical scroll bar has the padding `WpScrollBarGutter` (12 px on the right). Use `ScrollGutter` in code. Do not write the number in markup.
- The author column of the blame view shows the short SHA, the author and the relative date in the diff font. Repeated lines of one commit stay empty, and a 1 px `WpBorderBrush` line separates groups. Text shows the age. The 4 px strip at the left edge (`WpBlameAge0Brush` to `WpBlameAge4Brush`, newest to oldest) is only an extra hint. A dashed strip and the word `Uncommitted` mark lines that are not committed yet.
- A text box for a commit message uses the classes `compact message` and the diff font. The class `message` sets the `WpInputBrush` background. Put a `ColumnGuideLine` in the same grid cell to draw the guide line with `WpGuideBrush`.

## Check a change

1. Run the app on the demo repository (see `docs/contributing.md`, section UI check).
2. Take a screenshot of each changed view in the light and the dark theme.
3. Compare it with the rules above. Fix the differences before you open the pull request.
