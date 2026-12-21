# Changelog

## [Unreleased]

### Changed
- The command log is now a table with Time, Duration, Exit, Repository, Command and Folder columns. You can select several rows. `Ctrl+C` or `Copy command` copies the commands, and `Ctrl+Shift+C` or `Copy row` copies tab-separated rows. A failed command shows a red exit code and its error text.
- The command log hides the `-c core.quotepath=false -c color.ui=false` prefix in the Command column. Copy still gives the full command.
- Settings now uses a two-pane layout with page navigation, setting cards, links to the settings file and logs folder, and a repository context line; the selected page stays open for the session.
- Settings controls now use segmented choices, accent swatches with hex validation, numeric minute fields, font descriptions with Reset, and a live debounced Git status line with Browse.
- Dialogs share one frame: the title appears only in the window title bar, footers have a grey band with 28 px buttons, and forms use one shared layout.
- Confirmation dialogs now show a clear question, verb button labels, affected files, and keep Cancel as the default for dangerous actions; error dialogs show git output in a scrollable box with a `Copy` button, and moving untracked files to the Recycle Bin uses the normal primary button.
- The Pull dialog now shows the branch and the `N commits to pull` count on top, Remote and Branch side by side with a refresh button and the URL below, and a Fast-forward only / Merge / Rebase switch with a hint line and merge-only options.
- The Push dialog now shows the branch and the commit count on top, Remote and Remote branch side by side with the URL below, and a warning banner with a red `Force push` button that confirms before using `--force-with-lease`. The window title is `Push`.
- The remaining dialogs now use the shared frame and sizes: forms with footer validation, a commit subject counter, grouped keyboard shortcuts with keycaps, a compact font picker, and a worktree dialog with a New branch / Existing branch switch and an agent labels box.
- Dialog forms now put the label above each field, use 24 px margins, one 14 px text size, 32 px buttons with a hover state, and one shared check box layout with the box centered on its label. A text field is selected on open only when you rename. The red `Force push` button in the dark theme now has dark text.
- The Changes screen now has a line between the file lists and the diff, a header line and background for the diff, and a hint in an empty Staged or Unstaged list.
- The Create branch, New tag, Stash, Checkout remote, Fetch, Merge and New worktree dialogs now use the shared layout and check box. Create branch and New tag show no error before you type, and Create stays off until the name is valid.
- Question dialogs now show the question in 16 px semibold above a 14 px detail, with a larger icon, and use the shared check box.
- Settings now shows the Git check result under the path field with the path shortened in the middle, uses the short placeholder `Auto-detect from PATH`, shows the editor command in 12 px mono, and the links under the page list match the page names in size.
- Scroll bars no longer cover content: lists and panels keep a 12 px gutter on the right in the sidebar, commit header, Changes lists, command log, Settings and dialog lists.

### Added
- Help → About Woodpile shows the app version, Git version, and repository link, with a `Copy` button for a one-line version string.
- Woodpile now requires Git 2.32 or later and checks the Git version at startup, in Settings and in the `status` command; startup offers to choose another Git executable if the found one is too old.
- Check boxes, text fields, combo boxes, and dialog choices now show tooltips that explain the action and the Git option, including Amend and Errors only in the main window and the Settings fields.

### Added
- Tabs can be renamed from the tab context menu or `Settings → Repository → Tab name`; the custom name is saved per repository (shared by its worktrees), and the tab menu also has `Copy path`, `Show in Explorer`, `Close` and `Close other tabs`.
- Double-clicking or pressing Enter on a remote branch opens a Checkout dialog with a local branch name and a `Track remote branch` option; an existing local branch is checked out directly.

### Fixed
- Dialogs no longer appear as separate Alt+Tab or taskbar entries and have no minimize or maximize button; large dialogs still resize by their edge.
- While the progress sheet is open, the workspace has one even dim overlay instead of grey plates on sidebar rows, the branch bar and filter box; the sheet takes focus and `Tab` stays inside it.
- The progress sheet is 60% of the window width, between 560 and 1100 px, so error text is easier to read.
- Disabled toolbar and sidebar buttons look pale without a grey fill or border, for example during a command and on the start screen.
- The tab spinner now turns in place instead of circling around its top-left corner and leaving the tab.
- Tooltips on buttons, list rows, tabs and text open below the control instead of at the pointer, so they do not cover what you click.
- When a command in the progress sheet ends while `Cancel` has focus, focus moves to `Close` instead of getting lost.
- Tooltips are click-through, so a click on a tooltip reaches the control underneath instead of being lost.
- History row text now fades only when it does not fit its column; text that fits is shown without a fade in the description, author, and ref label cells.
- Button labels are centered in all buttons, including dialog action buttons and wide buttons.
- Branch and tag dialogs now check names with Git before closing, reject names with spaces or `..` and names that already exist, show a footer error, and keep Create disabled so no raw Git error reaches the progress sheet.
- Settings no longer silently replaces invalid auto-fetch minutes, active threshold, or accent values; invalid fields show a red border and a footer error, and the last valid value stays in use.
- Tag creation from the toolbar always targets `HEAD` and the dialog names the target; reset asks before moving a pushed branch, lists files lost by a hard reset, and notes a locked worktree when deleting it; failed commands such as Push show a `failed` title; lock, unlock and worktree removal close the progress sheet on success; comparison and stash previews drop raw `---`/`+++` headers; the history scrollbar no longer covers the SHA column; the dark-theme search box keeps its theme background on focus; and Discard is disabled with `Nothing to discard` when there are no changes.
- Commit files and Changes support multiple selection with `Ctrl+A`, `Ctrl+C`, multi-file diffs under per-file headers (up to 50 files and 20,000 lines), and context-menu actions for the whole selection; hunk and single-file controls stay hidden for multi-file diffs.
- Opening a tab with many branches rebuilds the sidebar once after refs and status arrive, bound file and sidebar lists are filled in one assignment, worktree details load up to four at a time, and command log entries are batched every 100 ms.
- History rows fade long text at the right edge instead of cutting it sharply; ref labels cap their width at 220 px with a full-name tooltip and take at most half of the description cell, leaving at least 120 px for the commit subject.
- Branches with a local upstream branch load history instead of failing on a bad revision; history rewrites keep their backup ref when a rebase fails or is cancelled; web and pull-request URLs strip credentials, and unknown hosts open the repository page; the watcher refreshes submodules on `.gitmodules` and submodule `HEAD` changes; worktree tabs share one auto-fetch per common Git directory and skip busy tabs.
- The command log panel is capped at 40% of the window height and keeps its header controls visible; the Bottom layout caps the lower details panel at 45% of the available height; dialogs update their title and font size when the UI font changes, and remaining hard-coded dialog font sizes use UI font resources.
- New worktrees use the worktree folder creation time as activity when it is newer than the last commit; stash rows show the message with `stash@{N}` on the right and a full tooltip; deleting an unmerged branch shows one `Force delete` confirmation; the tag menu has a header; filtering resets sidebar scroll; `Esc` clears the sidebar filter; and ref labels prefer `HEAD`, upstream, `main`/`master` and tags before other branches.
- Sidebar tree groups collapse and expand on a single click and with Left/Right/Enter/Space; a collapsed group shows a check mark when it contains the current branch, and filtering expands all groups.
- A command that changes refs reloads history once: the watcher skips the duplicate reload when refs did not change or a reload just ran.
- The commit details header uses separate author/date, hash and `Copy SHA` columns with an 8 px gap, so the button no longer overlaps the hash.
- Mixed discard confirms only tracked files and says that untracked files are kept; file history no longer shows raw `---`/`+++` headers; the start screen hides empty toolbar badges; the commit menu disables `Checkout detached` and `Cherry-pick` on `HEAD`; the Fetch dialog uses `Overwrite local tags (--force)`; the Repository settings path trims from the start with a tooltip; and the menu shows the search and branch shortcuts.
- Error output in the progress sheet wraps instead of being cut off on the right, and the output is shown with `Show output` checked when a command fails.
- Partially staged files count once in the Commit badge and changed-file count, the Amend button reads `Amend` or `Amend message`, and binary files show `Binary file, N bytes` centered in the diff panel.
- Stage, unstage and discard keep the selected file open, so you can apply several hunks in a row without clicking the file again.
- Hunk stage and discard buttons are drawn in each hunk header, so every hunk is reachable even when the file has many hunks.
- A failed stage, unstage or discard refreshes the file list, so check boxes match the new staged state.
- The progress sheet handles carriage-return progress updates without growing past its line limit, keeps the log scrolled to the end, and returns focus to the workspace when it closes.
- Empty diff lines use the same height as other lines, so line numbers are no longer clipped.
- Sidebar lists no longer leave empty gaps, branch, remote and tag rows line up with the navigation rows, tab titles stay clear of the close button with a fixed progress indicator slot, and the progress sheet title and detail share one baseline.
- Check boxes and radio buttons now have an 8 px gap between the box and the label, and clicking the label toggles the control; in the Push dialog, clicking the local branch name toggles `Push?`.
- Restoring a maximized window returns it to its previous position and size, including after the app starts maximized.
- Renamed files show both paths as `old → new` in file lists and show a rename diff instead of a whole-file addition; an unchanged rename shows `Renamed from <old>. No content changes.` without hunk buttons.
- The Changes screen keeps the commit message box and `Commit` button visible with long file lists, and the staged and unstaged lists scroll independently.
- Menu items and other async UI handlers now show an error dialog instead of the general crash dialog when an action fails.
- The progress sheet no longer stays open and blocked after an unexpected failure while creating a worktree or running a command.
- Deleting a worktree from its own tab now removes it and closes the tab instead of cancelling the operation.
- The history/details splitter now moves in both Bottom and Right layouts and saves its position after each drag; the Right layout no longer clips the details panel on the right.
- Branch, remote branch and tag lists support keyboard navigation: arrows move the selection, `F2` renames the selected branch, `Enter` checks it out and `Delete` deletes it with confirmation.
- Commit context menu has an `Edit history` submenu with `Reword…`, `Fixup into previous` and `Drop…`, and the backup list is labelled `Backups…`.
- History rewrites keep uncommitted changes: rebase uses `--autostash` and no longer creates a stash before the operation dialog.
- Layout options in the View menu show `Ctrl+1`, `Ctrl+2` and `Ctrl+3` instead of `Ctrl+Cancel`, `Ctrl+Backspace` and `Ctrl+Tab`.
- Status bar controls are clickable: layout, sidebar mode and theme open a choice list, and fsmonitor and commit-graph open the Repository settings tab.

## [0.1.2] - 2026-12-20

### Added
- Changes workspace with staging and discarding by file, hunk or line, commit and amend, stashes, tags and submodule changes.
- Expanded history tools: text and file-path search, file history, commit comparison, and reword/fixup/drop with automatic backups.
- Improved diff views: inline and side-by-side modes, merge-commit and conflict diffs, and preserved file history across renames.
- More flexible interface: light/dark themes and accent color, font settings, sidebar modes, layouts, keyboard shortcuts, command log and repository health checks.

### Fixed
- Safer and more reliable Git operations, including dangerous-action confirmations, force-push checks, stash verification, history ordering and scope, and numerous worktree, sidebar and dialog fixes.

## [0.1.1] - 2026-12-18

### Added
- Working Copy screen with staged/unstaged lists, working tree diffs, discard for files and hunks, hunk and line-level staging, commit/amend with subject counter, and submodule change details/update.
- Branch management and remote workflows: create/checkout/rename/delete/merge, SourceTree-style fetch/pull/push dialogs, conflict banner with `Abort`/`Continue` and per-file resolution actions, and branch/commit context menus.
- Worktrees: sidebar list with dirty counts, branch usage badges and history markers; open worktrees as grouped tabs; creation dialog with `.worktrees` exclude entry, submodule initialization and VS Code launch; agent/task labels in `woodpile.json` with branch descriptions; activity status; delete/lock/unlock/prune; merge/diff/open in Explorer, VS Code and terminal.
- CLI mode `Woodpile.exe status "<text>"` for agents working in worktrees, plus README instructions for `CLAUDE.md`/`AGENTS.md`.
- Critical error logging to `logs/critical.log` for unhandled exceptions.
- File-system watcher updates for working tree and ref changes; window placement, per-layout panel sizes, sidebar expander/scroll state, and nested settings persistence.

### Fixed
- Worktree paths are normalized so Explorer opens the correct folder and deleting a worktree closes its tab safely.
- Progress dialog sizing and commit context menu pointer placement.
- Sidebar section counters count only real refs, and panel sizes are preserved independently per layout mode.

## [0.0.1] - 2026-12-17

Initial release.

### Added
- Repository tabs, recent repositories and persisted settings (including portable mode).
- Streaming history list with commit graph, branch/remote/tag badges, unpushed markers and relative dates.
- Commit details with body, clickable parents, file list and read-only virtualized diff view.
- Branch create/checkout/rename/delete, merge, fetch/pull/push and conflict banner with resolution actions.
- Remote toolbar button, three layouts, draggable splitters/columns, sidebar sections/filter/tree/modes and System/Light/Dark theme.
- Command progress log dialogs with cancel and error dialogs.
- GitHub CI and tag-based release workflow: Native AOT win-x64 and win-arm64, portable zip with SHA-256 checksum.
