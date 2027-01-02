# Changelog

## [Unreleased]

### Changed
- You can now stop a pull while it waits for the remote. Pull runs in two steps: it fetches first and then merges or rebases.
- The menu of a commit and of a branch is shorter and grouped. `Reset … to here`, `Edit history` and `Remote` are submenus. The name of the branch or tag is no longer the first row, and `Backups…` stays only in `Actions`.
- All context menus use the same group order. An action that cannot run is grey and its tooltip says why, and destructive actions are red.
- A splitter shows a line when the pointer is on it and while you drag it, in all windows.
- A file in the commit window has a menu with `Open`, `Copy path`, `External diff` and `File history at this commit in Browse files`, and `Ctrl+D` opens `External diff`. The message has `Copy` and `Copy message`.
- The commit window has visible borders, a `Files` header with the file count and the tree button, the parents of the commit and `Show in History`. Drag the line below the header to change its height. The first file has the focus when the window opens.

### Added
- `Restore file…` in the menu of a stash brings back one file of it, also a new file. It does not apply or drop the stash and does not change the index. Before it replaces a file, it asks and keeps a backup.
- `Confirm Merge` and `Compare branches` warn about the files that a merge would leave with a conflict. This needs git 2.38 or later.
- `Rebase interactively…` in the menu of a commit, and `Actions`, `Interactive rebase…`, open a window that moves, squashes, rewords and deletes several commits at once. A backup keeps the old commits. The window says when some commits are already pushed, and then the next `Push` starts with `Force push` turned on.
- In the `Interactive rebase` window, `Take out` takes a commit out of a group or splits the group, and `Undo` takes back the last change of the list.
- In the `Interactive rebase` window, drag a commit between other commits to move it, onto a commit to squash them, or out of a group.
- Woodpile saves your unsaved work in a hidden snapshot every 5 minutes. `Actions`, `Snapshots…` lists the snapshots, saves one now and restores the files of one. A restore first saves the current files. `Settings`, `General` turns the automatic snapshots off and has the limits.
- Drag a repository tab to change the order, or use `Move left` and `Move right` in its menu. Woodpile keeps the order after a restart.
- Repository tabs that do not fit scroll with the mouse wheel and two arrow buttons.
- `Actions`, `Lost & found…` lists commits and stashes that no branch, tag or stash entry keeps, for example after a reset or a deleted branch. It restores a commit as a new branch and a stash as a stash entry. The window also has the backups and the snapshots.
- Marks on the scroll bar of a diff show where the removed and the added lines are.

### Fixed
- A branch that is checked out in another worktree no longer offers `Checkout` or `Delete…`, which git refuses. The menu says which worktree has it, and double click, `Enter` and the branch list open that worktree. A branch of a missing worktree asks you to prune first.
- The Pull window preselects the mode of the git settings `pull.rebase`, `branch.<name>.rebase` and `pull.ff`, unless you chose a mode before.
- A pull with rebase of a changed working tree without autostash stops before the fetch, as `git pull` does.
- In the `Interactive rebase` window, a group has the new message mark only when its text changed.
- In the `Interactive rebase` window, a long subject no longer touches the author.
- The question after a history edit is not red, and `Keep` replaces `Cancel`.
- `Pull` in the menu of the current branch follows `pull.rebase`, `branch.<name>.rebase` and `pull.ff`, as the Pull window does.
- In a submodule, `History` no longer marks its own checkout as another worktree.
- A commit without parents no longer shows an empty `Parents:` row, and the new branch window no longer says `Starts from From tag`.
- Search in Blame scrolls sideways to the found word on a long line.
- History of a submodule names it as a submodule, and `Browse files` opens it as a submodule.
- `Continue` and `Skip` of a rebase no longer report a failure when the step is done and a later commit has a conflict.
- A merged branch is no longer reported as not merged when git has `column.ui=always`.
- Continue and Skip after a conflict in a rebase or a cherry-pick no longer remove the lines of a commit message that start with `#`.
- Skip, or Continue with no changes left, on the first commit of a squash group in a rebase no longer puts the rest of the group into the older commit.
- `Discard` works when a link to a folder replaced a tracked file. The folder behind the link stays as it is. When a link to a folder is higher in the path, the message says to remove the link.

## [0.8.0] - 2027-01-02

Woodpile 0.8.0 opens a commit in its own window and finds your recent repositories faster.

- **Commit window.** Double-click a commit in History to see its message, files and diff in a separate window.
- **Recent repositories.** Press `Ctrl+Shift+O` to search up to 50 repositories and see their current branch.
- **Open repository.** Type or paste a folder and give the repository your own name.
- **Safer on Windows.** Discard, Reset hard and submodule updates no longer lose files in rare file name cases.
- **Fewer questions.** Turn off the questions before closing with `Do not ask again`.
- **Window sizes.** Dialogs that you resize open with the same size next time.
- **Linux.** Native Wayland support.

### Added
- `File`, `Recent repositories…` or `Ctrl+Shift+O` opens a window that searches the recent repositories, opens one and removes an entry. Each row shows the current branch of the repository. It offers to remove a repository whose folder was deleted.
- The list of recent repositories keeps 50 entries instead of 10, and closing a repository tab puts it first.
- `Open repository` is a dialog where you type or paste the folder, or choose it with `Browse…`, and can give the repository a name. `Ctrl+O` opens it, like `Ctrl+T`.
- Questions from git and ssh, such as `Sign in: …`, show the name that you gave the repository.
- A double click on a commit in History, `Enter`, or `Open in new window` in its menu shows the commit in its own window with the message, the files and the diff.

### Changed
- On Linux Wayland sessions Woodpile uses native Wayland and falls back to X11 when Wayland cannot start.
- Windows that you can resize, such as Compare branches and Settings, open with the size that you gave them last time.
- The arrow next to Pull is wider and easier to click.
- In `Settings`, a click on the name or the description of a check box setting turns it on or off.
- In a context menu, the item that does the same as a double click is bold.
- The `Off` layout no longer opens a details pane over History. A commit opens in its own window.
- `Rename tab...` is now `Rename repository…`. You can clear the name to get the folder name back, and the list of recent repositories shows the same name.
- The questions before closing Woodpile and before closing a repository tab have a `Do not ask again` check box, and `Settings`, `General`, can turn each question on again.

### Fixed
- On Windows, discard no longer deletes a neighbor file when a new file has a dot or a space at the end of its name, for example `a.txt.` next to `a.txt`. It refuses and changes nothing.
- On Windows, `Reset hard` no longer moves a neighbor file to the Recycle Bin when a file that it would overwrite has a dot or a space at the end of its name. It refuses and changes nothing.
- On Windows, git operations no longer delete local work in a submodule folder when `core.ignorecase` is `false` and the incoming file differs only in letter case.
- `Update all` can fast-forward a branch that puts a file in the place of a submodule with no local work. It skipped such a branch before.
- In Side by side, a message such as `No diff` or `Untracked folder` shows once instead of in both columns.
- With a large font in a narrow History pane, the labels of the branch switch end with an ellipsis instead of being cut.
- On the start screen, a very long repository name is trimmed and no longer pushes the path out of view.
- When git cannot start during `Remove worktree` or `Prune`, Woodpile deletes the backup that it made for that step if git can run again. The command log shows a git process that did not start.

## [0.7.0] - 2026-12-31

Woodpile 0.7.0 shows changed images, lets you select text in Blame and Contents, and protects submodules.

- **Images.** See the old and new picture side by side, or compare them with Swipe and Onion skin.
- **Text selection.** Select and copy text in Blame and in Browse files.
- **Blame from a diff.** Open Blame from commit details or Changes and move between the files.
- **Diff headers.** A diff of several files shows which file you are reading.
- **Submodules are safer.** Git can no longer delete your work in a submodule folder without a word.
- **Stash and update.** Stash drop and Update submodules keep more of your work.
- **Faster.** Large selections in Changes, long sidebar lists and pull with rebase are much faster.
- **Small windows.** Blame, diffs, pictures and History stay readable.

### Added
- Image files (PNG, JPEG, GIF, BMP, ICO, WebP) show as pictures in Changes, commit details, comparisons, file history and Browse files: the old and the new version side by side, with their size in pixels and in bytes. A selection of several files shows the pictures of up to 1 MB; an image over 20 MB or 40 megapixels is not previewed.
- Text selection in the Contents view of Browse files: drag, double and triple click, Shift+click and the keyboard, `Ctrl+A` and `Ctrl+C`, and a context menu with Copy, Copy line, Select all, Find and Blame this line.
- Text selection in the Blame view with the same mouse actions and keys, `Ctrl+A` and `Ctrl+C`, and Copy and Select all in its context menu. Long lines now scroll sideways; the author column and the line numbers stay in place.
- A changed image that is shown alone also has Swipe and Onion skin modes: a slider moves a line between the two versions or fades the new one over the old one. The chosen mode is saved.
- The diff headers of commit details and Changes have a `Blame` button. Blame shows the files of the commit or of Changes in a list next to the lines, so you can move between them without closing it. In Changes, Blame of a deleted file shows the version from HEAD.

### Changed
- The Stash diff and worktree diff windows use the diff settings of the main window: Inline or Side by side, the whitespace options, the compact line height and the diff font. You can change them in the window.
- In a diff of several files each file starts with a full-width bar with its name. A long path is cut at its start, and the tooltip shows it whole. The bar text is not selectable.
- While you scroll such a diff, the bar of the file at the top stays there until the bar of the next file pushes it out. Page Up and Page Down, the search and the arrow keys do not leave a line under it.
- In Contents, Home and End go to the start and end of the line; Ctrl+Home and Ctrl+End go to the start and end of the file.

### Fixed
- The diff of a selection of many files in Changes shows much faster: it uses a few git calls, not two for each file.
- Blame opens another file, or the same file again, at its first line, not at the scroll position of the previous one.
- In a narrow window Blame drops the date, then the author name, from its left column, so the code stays readable. The tooltip still shows them.
- The horizontal scroll bar of Blame and Contents no longer covers the last line.
- In a narrow History pane, `Current branch | All branches` shows as `Current | All` and is not cut off.
- With whitespace changes hidden, the left half of a side-by-side diff shows the old text in context lines.
- The Worktrees, Stash and Submodules sections of the sidebar open and refresh fast with many entries: they build only the rows near the view.
- History keeps your place when you scroll during the first load. It no longer jumps to HEAD at the end of the load.
- The graph column of History no longer narrows and widens again when you switch between Current branch and All branches in a long history with branches.
- Blame is off for a submodule in Changes, commit details and file history, where git cannot annotate it.
- When a discard stops because a file changed, the message also says to stop a program that still writes to the file.
- Stash drop puts an entry back when another tool added a stash just before the drop and git removed that one.
- Update all branches keeps a submodule with the `rebase` or `merge` update mode when its autostash would lose files.
- Update submodules keeps a submodule when the update would overwrite ignored files, files in a folder that is not a checked-out submodule, or files that an autostash loses. It updates the other submodules and names the kept ones.
- Update submodules and Update all branches keep a submodule with the `merge` update mode when the merge would lose changes of a file marked assume-unchanged, and check a merge or a rebase in a submodule for ignored files in renamed folders.
- Branch switch, checkout, pull, merge, rebase, cherry-pick, stash apply and history edits refuse when git would put a file in place of a submodule and delete changed, untracked or ignored files in its folder.
- Branch switch and checkout also refuse when the name of that file differs from the submodule folder only in letter case, on a system that ignores letter case.
- In a repository with no commits, the Discard button is off until you select files in the Changes view.
- Pull with rebase, rebase and history edits start much faster on a branch with many local commits or merges: the check for files that git would overwrite no longer starts several git processes for each commit.
- A status bar message no longer stays after you switch to another tab.
- A picture in a low pane, such as in file history or Swipe in commit details, is no longer tiny: it keeps a readable height, and the view scrolls.
- In a narrow diff pane the buttons move under the file name, so the name stays readable.
- "Refreshed" no longer shows on a tab that you select while another tab still refreshes.
- In Changes the button says "Delete" at once when you select an untracked file.
- A cancelled git command no longer shows as an error in the command log and the log file.
- A diff window with no differences shows its message once in Side by side.
- In the two-line rows of History, branch and worktree labels no longer hide the date and the SHA.
- At the minimum window size the conflict banner shows two files, so the commit details stay visible. With a large UI font the minimum window height grows, up to the height of the screen.
- The question to skip a step, and the question to abort after a stop, do not open together with the dialog of another command.
- A failed operation, such as a rejected push, shows the text of git once in the progress sheet.
- A git command that only asks a question no longer shows as an error in the command log and the log file.
- Browse files calls the history of a submodule a submodule history, not a file history.
- The questions of Use ours, Use theirs and Mark resolved do not open together with the dialog of another command.

## [0.6.0] - 2026-12-31

Woodpile 0.6.0 adds a command for all branches and more protection for your work.

- **Update all branches.** Ctrl+Shift+U moves every local branch to its upstream without switching branches.
- **Check before commit.** Woodpile warns about `.env` files, keys, tokens, passwords in code and large files.
- **Rewritten history.** Pull warns when the upstream history was rewritten and lists the commits that a rebase removes.
- **Discard is safer.** Discarded edits have a backup, and copies left after a crash show in the status bar.
- **Stash, reset and merge.** Woodpile refuses when git would lose your changes without a word.
- **Delete is safer.** A branch or tag that changed or is in use is not deleted.
- **Large diffs.** A diff over 4 MB shows only when you ask for it.
- **Compare branches.** One click previews a commit in the same window.
- **Pull button and Settings.** The Pull button and its menu work as one control. Layout and sidebar choices are in the View menu.

### Added
- Commit checks the staged changes and warns about `.env` files, private keys, certificates, common access tokens, passwords in code and files over 10 MB; you can cancel, commit anyway, or turn off the warning for one item in that repository.
- A copy that a discard of a hunk or lines left after a crash or a failure shows in the status bar of the repository. You can compare it with the file, restore it without writing over anything, or delete it.
- Discarding edits in tracked files keeps a backup in Actions > Backups that can be restored after confirmation.
- Update all branches (Ctrl+Shift+U, the Pull arrow or the Local branches menu) fetches and moves every local branch to its upstream without switching branches, skips branches with own commits, and asks before it resets a branch to a rebased upstream.
- Pull without rebase warns when the upstream of the current branch looks rewritten (after a force push), also when the pull itself fetches that push. It offers a rebase with a backup ref and lists the commits that the rebase removes.

### Changed
- A diff of more than 4 MB for one file is no longer read on its own: the view says that it is too large and offers "Show anyway". Stage and discard of hunks and lines are off until you show it.
- Settings > Appearance no longer has the Details panel and Sidebar rows. Use View > Layout (Ctrl+1/2/3) and View > Sidebar (Ctrl+B); the saved choice stays.
- The two parts of the Pull button light up together, and its menu opens at the left edge of the whole button.
- Compare branches previews the selected commit in the same window on a single click; double-click, Enter or the context menu opens it in History, and the commit menu can copy the SHA or return to the branch changes.

### Fixed
- On Linux and macOS, two updates of the worktree labels at the same time can no longer lose one of them.
- Restoring a history backup or undoing a history edit warns before the reset removes commits that are already on a remote.
- Stash, hard reset, restore of a history backup, merge, pull by merge, Abort and Skip are refused (Update all skips the branch) when they would lose or cannot keep the changes of a file marked assume-unchanged; the message names the files.
- Stash, and a pull, merge, rebase or history edit with autostash, are refused when a folder took the place of a tracked file (or a file the place of a folder) and git would lose the new files.
- Delete of a branch is refused when the branch is checked out, rebased or bisected under a name that differs only by case, in a repository that ignores case.
- Deleting a tag with "Also delete on remote" deletes the remote tag first and keeps the local tag when the remote delete fails.
- Force delete of a branch keeps the branch when another Git process adds a commit to it during the delete.
- A worktree whose path has a line break, possible on Linux and macOS, is listed with its full path (needs Git 2.36 or later).
- Pull with rebase asks before it removes commits without a word: commits that a force push removed from the upstream, and merge commits with changes of their own. It lists them, and Cancel changes nothing.
- Actions > Backups reads a long backup list with at most eight git processes at once, and closing the tab stops the load.
- Deleting a remote branch or a remote tag keeps it when it is not what you saw, for example after someone else pushed to it. Fetch first, then try again.
- A `file:` search that starts while the file list is still built keeps the selected commit when the full results arrive.
- Keyboard focus on buttons, check boxes and radio buttons follows their rounded corners instead of a square outline.
- The keyboard focus frame of a check box or radio button is centered on its glyph with an even gap.
- Text inside single-line text boxes is centered vertically; multiline text boxes stay top-aligned.
- Browse files keeps keyboard focus in the file tree when it refreshes after an outside change.
- While the Abort question is open or starting, no other dialog of the tab opens over it, and two quick clicks ask only once.
- A refused discard of a file that was replaced by a folder says so and names the file in the folder that would be lost.
- Delete worktree works with a submodule whose .git file points nowhere, refuses a folder that holds something else than the worktree with a clear text, and keeps a folder that came back while the question was open.
- A worktree that is removed and created again at the same path no longer shows the status of the old one.
- An error of Reset hard is shown when you close the tab or the window while the reset still runs.
- The Reset hard question no longer lists a submodule with local edits when git keeps them.
- The focus frame of a commit row in Compare branches no longer cuts its text.
- The commit hash in Actions > Backups lines up with the other columns.
- Actions > Backups no longer repeats the time of discarded edits in their description.

## [0.5.1] - 2026-12-30

Woodpile 0.5.1 focuses on fixes and clearer everyday behavior.

- **Browse files focus.** Refreshing with F5 keeps keyboard focus in the file tree.
- **Safer closing.** Tabs and windows ask before closing; closing or restarting after a crash asks only once.
- **Commands and text fields.** Escape and Enter in a field no longer stop or continue a running command; Escape clears the selection.
- **Terminals from hooks.** Terminals and editors opened from a commit hook no longer inherit an internal editor override.
- **Background watchers.** A file watcher callback error is written to the log instead of closing the app.
- **Sidebar and worktrees.** Sidebar rows show full tooltips and accessible names; overlapping worktree label updates no longer overwrite each other.
- **Diff search and comparison.** Search a diff with Ctrl+F, navigate matches with F3 or Shift+F3, and compare a branch with HEAD.
- **Find menu.** View > Find now searches the focused diff, the blame file or history, like Ctrl+F.
- **Branch name checks.** Rename, new worktree and checkout-remote dialogs check branch names and disable invalid actions.
- **Smaller fixes.** Browse files no longer highlights Refresh on open, and Blame hashes use seven characters.

### Added
- Navigate diff search results with F3 and Shift+F3.
- Search in a focused diff with Ctrl+F, with match highlights and keyboard navigation.
- Previous and next match buttons next to the match counter in the Contents search bar of Browse files.
- Compare a local or remote branch with the current branch in a window that lists the commits on both sides, the changed files and the file diff, and opens the chosen commit in History.

### Changed
- Closing a repository tab or main or Browse files window now asks for confirmation.
- Keyboard shortcut help now includes Browse files, sidebar, Blame and command log actions; Browse tooltips explain its mode and filter shortcuts.
- Find in the View menu now searches the focused diff, blame file or history.
- The main toolbar stays on one row and puts actions that do not fit in a More menu.
- Blame commit hashes now use seven characters like the rest of the app.
- Sidebar rows and section headers now have full tooltips and accessible names. Worktree, branch, tag, stash, submodule and working copy hints show full paths, counts, state and actions.
- Refreshing a repository with no submodules skips the slow `git submodule status` command, so opening and refreshing is faster on Windows.

### Fixed
- Closing or restarting after a crash no longer asks for a second idle-close confirmation.
- Refreshing Browse files keeps keyboard focus in the file tree when its rows are replaced.
- A terminal or editor opened from a Woodpile that a commit hook started no longer inherits `GIT_EDITOR=:`, so commits in that terminal use the configured editor.
- `Browse files` no longer shows the Refresh button with a filled background when the window opens.
- A file watcher callback that throws now writes the error to the log instead of closing the app.
- Worktree labels and `Woodpile status` updates no longer overwrite each other when they run at the same time.
- Pressing Escape or Enter in a text field while a command runs no longer stops or continues it; Escape clears the field selection instead. Use the progress button or press Escape outside a field.
- Branch rename, new worktree and checkout-remote dialogs now check the branch name in git and disable the action for an invalid or existing name.

## [0.5.0] - 2026-12-28

Woodpile 0.5.0 helps you read the history of any file and take a copy without switching branches.

- **Browse files at any revision.** Open a file tree at a branch, tag or commit, with a breadcrumb.
- **Contents and Blame.** Read files with syntax colors, search inside a file, and show Blame at the selected commit.
- **History of a file or folder.** See the commits of a file, a folder or the repository root, and compare two versions.
- **Find a file fast.** Press `Ctrl+P` in `Browse files`, type part of a path, then press Enter or click a result.
- **Last change (experimental).** Folder contents show the last change column when Git 2.54 or later is installed.
- **Safe file actions.** Open a temporary copy, save a commit file with confirmation, or open the working file in your editor.
- **Copy path or commit SHA.** Copy the path of a file or the SHA of a commit from the file actions menu.
- **History filter.** Filter history by authors and author-date ranges together with text search.
- **Easier reading.** Use compact line height in diffs and resize the commit details to fit your work.
- **Clearer published commits.** Commit details now explain why Reword, Fixup and Drop are unavailable.
- **Safer file handling.** Deleting a worktree keeps files in uninitialized submodule folders, and merge operations protect ignored files from autostash and renamed folders.

### Added
- Browse files shows an experimental Last change column for folder contents with Git 2.54 or later.
- Browse files can switch between refs and commits and navigate with a breadcrumb.
- Browse files shows the contents of a selected file or folder, finds text in a file, and shows Blame at the selected commit.
- `Browse` on the main toolbar opens the files of the current branch or commit. The `Repository > Browse files` menu item and `Ctrl+Shift+E` stay.
- Syntax colors appear in `Browse files > Contents`, with the same settings and themes as diffs.
- `Browse files > History` lists the commits of a file, a folder or the repository root, shows the changes of one commit or compares two, keeps a First-parent switch, and suggests Optimize when git has no changed-path filter. A commit opened from Blame keeps its historical path and diff, and `Return to history` restores the previous selection and scroll position.
- Browse files opens at a commit or file from the commit menu, the file menu, the `File history` header and `Browse files > History`; an open window for the same ref is brought forward and selects the requested node and pane.
- File actions open a safe temporary copy of a commit file, save a commit file with confirmation before replacing an existing file, open the working file in the editor or folder, and copy the path or commit SHA. Confirmations protect executable scripts, existing files and folders. Temporary copies stay in the cache and old unchanged copies are cleaned up after 7 days.
- Drag the border above **Files** in the commit details to resize the commit header. Double-click it to go back to the automatic height.
- The diff options menu has **Compact line height**, which fits more lines on screen in every diff, including Changes. Hunk headers keep their height for the Stage and Discard buttons.
- History has a filter for authors and author-date ranges. It combines with text search, keeps the graph off for filtered rows, stays in the tab across refreshes and scope switches, and clears on request.
- `Browse files` has a file filter: `Ctrl+P` focuses it, typing lists matching file paths of the selected commit, and Enter or a click reveals the file in the tree and opens its Contents. Esc clears the filter and returns to the tree.

### Fixed
- Deleting a worktree now protects files in uninitialized submodule folders, even when forced.
- Merge, rebase, cherry-pick and revert now protect ignored files from merge and rebase autostash, pending sequencer steps and directory renames.
- Browse files no longer opens stale filter results or changes selection after a new search or ref refresh.
- `Prune missing` and `Prune missing worktrees` no longer lose the commits of a missing worktree on a detached HEAD. Woodpile asks first and keeps commits that no branch or tag has in `Actions > Backups`. The question also lists the submodules of missing worktrees that have commits on no remote branch or stashes, because a prune deletes their git folders.
- `Update submodules` now asks first when it would leave a commit that no branch or tag has. The question lists the submodules, also nested ones, with these commits. Before, such a commit was left with no word.
- The reason shown in commit details for a published commit now says that the commit is already pushed to a remote and that Reword, Fixup and Drop are unavailable. Before, it said only that the commit was already published to a remote.

## [0.4.0] - 2026-12-26

Woodpile 0.4.0 protects more of your files and opens repositories from the command line.

- **Open from the command line.** `Woodpile.exe <folder>` or `Woodpile.exe .` opens a repository in a tab.
- **One window.** A second start brings the open window to the front instead of starting another copy.
- **Safer with ignored files.** Checkout, merge, pull, rebase, stash apply and similar actions now stop before they overwrite a file such as `.env`.
- **Limits of this check.** It misses some cases: the later commits of a multi-commit cherry-pick or revert started outside Woodpile, changes that auto-stash puts back after a merge, and files moved into a renamed directory.
- **Pull connects twice**, so git or ssh can ask for a password twice. A commit that arrives between the two is not checked.
- **Safer backup restore.** Untracked files that it would overwrite go into a stash first.
- **Your Amend message stays** when you close the tab or the window.
- **Better Abort and `git am`.** On Windows, a failed Abort no longer reports success. A stopped `git am` can now continue, skip or abort.
- **Steadier window.** The sidebar keeps its place after filtering, branches show as soon as a tab opens, and a slow `git status` keeps your selection.
- **Long paths on Windows.** The error now tells you how to allow them.

### Added
- `Woodpile.exe <folder>` opens the named repository in a tab after the last session is restored, and `Woodpile.exe .` opens the repository of the current folder. A path inside a repository opens its top folder.

### Changed
- One settings folder now has one Woodpile window. A second start brings the open window to the front, opens the folder from the command line there, and ends, so two copies cannot overwrite the same `settings.json`. A portable copy still runs beside the installed copy, because it has its own settings folder.
- When a git command fails on Windows because a path is too long (`Filename too long`), the error now adds one hint after the text of git: Windows limits a path to 260 characters, and `git config core.longpaths true` allows longer paths in that repository. Woodpile does not change the git config.

### Fixed
- When `git status` is slow, the selection and the focus in Changes are no longer lost after `Space`. A status that ends while a newer refresh still runs is now shown, not dropped.
- The `Git status takes ...` notice is now a `Git status is slow` button in the status bar, with `Optimize`, `Don't suggest again` and `Close`. It no longer moves the lists down under the pointer.
- On Windows, `Abort` of a merge, cherry-pick, revert or rebase no longer reports success when the operation is still there, so a later commit cannot record a half-aborted merge by surprise. A refresh of the window no longer blocks git from deleting the files of the operation.
- A commit message typed while `Amend` is on is no longer lost when the tab or the window closes. It comes back when `Amend` is turned on again for the same commit, and a normal commit does not start with it. After a new commit, or when the box holds newer text, it moves to the recent messages.
- Restore backup and Undo history edit now list the untracked files that the reset would overwrite, and put them into a stash first, also when `Stash local changes first` is off. Before, the question said only that uncommitted changes would be lost.
- A stopped `git am` is now shown as applying patches, not as a rebase, so Continue, Skip and Abort run the `git am` commands. Before, all three failed. They also refuse to overwrite an ignored file.
- Woodpile now refuses an operation that would overwrite an ignored file, for example `.env`, and the error names the files in the way. This covers checkout, merge, pull, rebase, reword, fixup, drop, cherry-pick, revert, stash apply and pop, abort, and Continue and Skip. Before, git replaced such a file without a word. Three cases are still not checked: the later commits of a cherry-pick or revert of several commits that was started outside Woodpile, the local changes that git puts back after a merge when `merge.autostash` or `pull.autostash` is on, and new files that a merge or rebase moves into a renamed directory. Pull now connects to the remote twice, first for the check, so git or ssh can ask for a password twice. A commit that arrives on the remote between the two connections is not checked.
- Opening a tab now shows the sidebar branches with the first history rows. Before, the branches arrived about a second later and pushed the sections below them down.
- A failed save of worktree labels no longer disappears from the status bar at once when its tab is not active. The error waits in its tab and shows when the tab is opened again.
- The command log now also lists a git command that reads a stream, for example the history, when it is stopped before its end. It shows as cancelled.
- A double click on the close button of a tab no longer asks twice and shows the same discard error twice. The second close does nothing while the first one runs.
- The Discard question for a changed tracked binary file no longer says that the diff shows the new content. The diff shows only the size, and after F5 the question has no stale note about the change.
- The Discard question now notes a change of a new binary, oversized or line-ending-only file after a refresh. Before, a refresh could accept the new state without a note, also when the pane never showed the content.
- The Discard question counts only the new files that still exist when it counts the files for the Recycle Bin. Before, a file deleted after the listing was still in the count.
- The Bottom layout now adjusts the panel heights to keep one full history row visible when space permits.
- Clearing the sidebar filter now shows the place from before the filter again, instead of the top of the sidebar. If a row was selected while the filter was active, that row stays visible.
- The loading text of a tab (for example `Loading the file list...`) no longer stays in the status bar after a switch to another tab or after closing the tab. A command result that the loading text covered comes back, and a newer message stays.
- `Show changes` of a stash shows the diff of the stash that was clicked, also after another program adds or drops a stash. Before, it could show the diff of a different stash.
- A repository entry set to `null` in `settings.json` no longer stops the app at start. The repository opens with the default settings, and the other open repositories stay open.
- An error in `Browse files` or `Blame` now shows an error dialog. Before, it opened the crash dialog.
- A Woodpile that a commit hook started no longer uses the author of that commit for new commits in other repositories. An author that the user sets in the shell stays.
- The diff now marks a changed word also when only part of a joined character changed, for example the second half of a flag emoji or the skin tone of a hand emoji. Before, such a change got no mark.
- Switching the layout with `Ctrl+1`, `Ctrl+2` and `Ctrl+3` no longer shrinks the files panel to its minimum width and saves that width. The first visible history row also stays in place.
- On Linux and macOS, Discard now moves a new file with a backslash in its name (for example `a\b`) to the Trash as that file. Before, it sent the path `a/b` instead.
- `Mark resolved` now checks, like `Ours` and `Theirs`, that the merge, rebase, cherry-pick or revert still has the same state that the user saw. If another program aborted it or changed its state meanwhile, nothing is staged and Woodpile says that the operation changed. Before, it staged the file in whatever operation was current.
- Staging or discarding selected lines of a file with a tab or a newline in its name now works. The patch quotes such a path as git does; before, the name with a newline broke the patch header. A rename or copy diff that a row selects only by its old path now resolves to that diff instead of showing "(no diff)": the choice falls back to the old path when no diff matches by the new path.
- Quick steps through files or commits now show the diff text after the first step's limit. Before, each step from an empty diff pane restarted the 200 ms limit, so the text could stay hidden until the steps stopped.

## [0.3.0] - 2026-12-25

Woodpile 0.3.0 makes diffs easier to read and protects your work better.

- **Syntax colors in the diff**, with separate themes for the light and the dark look.
- **Your limit for large files.** Files up to 10 MB get colors. You can set 1 to 50 MB, or turn the colors off.
- **Changed words stand out** inside a line.
- **Diff options.** Hide line ending changes or all whitespace changes.
- **Jump between changes** with the arrow buttons, `F7` and `Shift+F7`.
- **Changes stays current.** The diff follows the edits that you make in other programs.
- **Safer Discard.** It warns when a file changed after you looked at it.
- **Safer Reset hard.** New files that it would overwrite go to the Recycle Bin first.
- **Safer Delete worktree.** Commits on no branch stay as a backup, and you get a warning about submodules.
- **Safer Abort and partial staging.** They change only what you see.
- **Calmer lists.** Rows no longer light up under the pointer. You can turn this on in Settings.
- **Check your setup.** `GIT_DIR` and `GIT_WORK_TREE` no longer choose the repository.

### Added
- The diff shows syntax colors for files up to 10 MB. A small file opens with its colors. A large file opens as plain text first, and its colors follow.
- The stash diff, `Compare with …`, the worktree diff against base and the blame `Show change` window show syntax colors. A diff of several files there now names each file.
- `Settings > Appearance` has a syntax theme for the light look and one for the dark look. Pale colors are adjusted so that the text stays readable.
- `Settings > Appearance` can turn syntax colors off, and sets the largest file that gets colors: from 1 to 50 MB, 10 MB by default.
- `THIRD-PARTY-NOTICES.txt` with the licenses of the included libraries, grammars and themes is next to the app.
- The diff marks the words that changed inside a changed line with a stronger background.
- A diff options button in Changes, History and file history can hide line ending changes or all whitespace changes. Staging and discarding lines and hunks is off while an option is on.
- Arrow buttons in the diff header go to the next and the previous change, also with `F7` and `Shift+F7`. In a diff of several files they go across files.

### Changed
- The buttons for selected lines in Changes have shorter names, for example `Stage lines (2)`. The diff header keeps its height while you click and select lines.
- Rows are no longer highlighted under the pointer by default. You can turn the highlight on in `Settings > Appearance`. A choice that you saved before stays.

### Fixed
- The diff in `Changes` is always the diff of the selected file, also for a staged copy and for a change between a file and a symbolic link. Before, `Stage hunk` or `Unstage hunk` could change another file or only remove the selected one.
- To unstage a deleted executable file or symbolic link keeps its type. Before, it came back as a normal file.
- To stage a new executable file that git only marked to add (`git add -N`) keeps the executable bit.
- To unstage a new symbolic link works. Before, git refused with `wrong type`.
- For a symbolic link, `Stage`, `Unstage` and `Discard` of selected lines are off, because they could write a wrong link target.
- In `Changes`, the diff always follows an edit in another program, also for a new file, a binary file, a submodule, a conflict and several selected files. Before, it could show old content, and `Discard` could lose edits that you never saw. The `Discard` question now says when a file changed after its diff was shown. `F5` always reads the shown files again.
- An open dialog takes all colors of the new theme. Before, a part of `Settings` kept the old colors after a theme change, and its text was hard to read.
- The diff shows the right name for a binary, empty or mode-only file in a folder whose name ends with ` b`.
- A git setting that is not set no longer shows as an error in the command log and in the log file.
- A value of a wrong type in `settings.json` now resets only that setting. Before, the whole file counted as broken, and the open repositories and all choices were lost.
- In the diff, the `+` and `-` signs no longer touch the text, and long line numbers no longer run together.
- The empty Changes view shows `Amend last commit…` as a button, not as a text line. `Terminal` is now next to `Open in Explorer`. The Amend button is off in a repository without commits, and after it the focus is in the message box.
- At start, Woodpile drops a repository folder that it finds deleted, so the status bar shows no error for it. A folder that it cannot read, or on a drive or share that is not connected, usually stays. An empty mount folder on Linux, or another disk under the same drive letter, still looks deleted.
- `Abort`, `Skip` and `Continue` run only on the operation that the window showed when you chose them. Before, `Abort` could end another merge or rebase that you started in a terminal while the question was open.
- Two quick clicks on `Push`, `Pull`, `Merge`, `Branch`, `Worktree`, `Discard` or `Tag` open one dialog, not two. A dialog that is still loading does not open after you go to another tab or close its tab.
- The `Amend` box is off in a repository without commits, and its tooltip says why. Before, you could check it and got `Amend message`, but there was no commit to amend.
- A command that still waits for another git command, for example `Stage`, does not run after you close its tab or the window. The question before the close says so. A command that already runs goes on to its end.
- The question that moves only new files, or a nested repository, to the Recycle Bin has `Cancel` as the default button. `Enter` no longer deletes the files.
- The question before a recent commit message replaces your text has `Cancel` as the default button. `Enter` no longer replaces the text.
- `Reset hard` names the untracked and ignored files that it would overwrite, and moves them to the Recycle Bin first. Before, it overwrote them without a word, and no backup had them.
- `Delete worktree` keeps the commits of a detached HEAD that no branch or tag has. The question says so, and `Actions > Backups…` can restore them as a branch. Before, nothing pointed to them any more.
- `Delete worktree` names the submodules that it deletes, with their commits that are on no remote branch and their stashes, and asks for `Delete anyway`. It also says that ignored files are deleted, and it counts new files that `status.showUntrackedFiles=no` hides. Before, it said `This worktree has no local changes` and deleted them.
- `Use ours` and `Use theirs` change a file only when it is still in conflict in the operation that the window showed. Before, they could delete a file when you aborted the merge in a terminal while the question was open.
- `Discard all` no longer stops halfway when you stop it or close its tab or the window. It stops only before its first change, and then nothing is discarded. Before, the new files could be in the Recycle Bin while the edits in the other files stayed.
- A `Discard` that fails or stops says what is done and what is not. `Discard all` says it also when its tab or the window closes.
- `Discard` keeps an edit that another program saves while it moves the new files to the Recycle Bin, and it names the file. Before, that edit was lost.
- `Discard hunk` and `Discard selected lines` no longer lose the other edits in the file when git fails to write it. Woodpile puts the file back, or it names a copy.
- `Stage`, `Unstage` and `Discard` of hunks and lines change the chosen place also with `diff.context=0` in the git config or `GIT_DIFF_OPTS` in the environment. Before, they could change other lines and report success. A diff now always shows three lines around a change, also when `diff.context` has another value.
- While a diff option hides whitespace or line ending changes, the question before `Discard` of files, a folder or all changes says that the hidden changes are discarded too.
- A Woodpile that a git alias or a hook started works in the repository that you open. Before, variables such as `GIT_DIR` could make it use the index and `HEAD` of the other repository, also in its terminal and external tools. `GIT_DIR` and `GIT_WORK_TREE` no longer choose the repository for Woodpile.

## [0.2.1] - 2026-12-24

Woodpile 0.2.1 is a small update.

- **The right tab after a safe start.** After `Open without tabs`, the next start selects the tab that you used last.

Everything else works as in 0.2.0.

The Linux build is not tested by hand.

### Fixed
- After `Open without tabs`, the next start selects the tab that was active before, not the first tab.

## [0.2.0] - 2026-12-24

Woodpile 0.2.0 is much faster in large repositories and protects your work better.

- **Fast in large repositories.** A click on a commit shows its changes at once, also with 300,000 commits. The history scrolls smoothly.
- **Safer Discard.** New files go to the Recycle Bin, so you can get them back.
- **More backups.** You can restore a deleted branch or a dropped stash from `Actions > Backups…`.
- **Your commit message stays** after a restart.
- **Passwords and SSH keys.** Woodpile asks for them in its own window when git needs them.
- **Files and branches as trees.** Stage or discard a whole folder, or switch back to a flat list.
- **The view stays still.** The history keeps its place after a commit, a fetch, a search or a tab switch.
- **Clear file status.** Colored icons show what changed in each file.
- **Calmer lists.** You can turn off the row highlight under the pointer in `Settings > Appearance`.

The Linux build is not tested by hand.

### Changed
- Files in Changes and in commit details show their status as a colored icon, not a letter. The tooltip of the icon names the status. An untracked file and a conflict have their own icons.
- A disabled Commit button says why in its tooltip.
- In the `Browse files` window, a click on a folder only selects it. The chevron, a double-click, `Enter`, and `Left` and `Right` open and close it.
- In the sidebar, only the selected branch has a solid highlight. Other branches at the selected commit show a small dot.
- The bar with the current branch and the repository path below the toolbar is gone. The status bar now shows the current branch at the left, with the push and pull counts. A click opens the branch picker. A detached HEAD shows the short commit id. The repository path is in the tooltip of its tab, and `Copy path` is in the tab menu.
- A long path is cut on the left, so the folder or file name stays visible. The tooltip of a file in Changes and of the diff title shows the full path. The repository path is no longer repeated next to `Changes` and `History`.
- The folders of the sidebar stay open or closed for each repository, also after a restart. A click on a folder only selects it. The chevron, a double-click, `Enter`, and `Left` and `Right` open and close it. Folders under a remote and tag folders start closed. Local branches always show as folders, and `Settings > Appearance > Show branches as tree` turns this off. A branch that another worktree uses shows a folder icon with a tooltip, without the word `worktree`, so the name has more room.
- A click on `commit-graph: …` or `fsmonitor: …` in the status bar opens a small panel, not Settings. It shows the git commands that `Optimize` runs, and has `Optimize` and `Learn more`.
- After an unexpected error, Woodpile offers `Restart Woodpile`. The restart waits for running git commands and keeps the open tabs and the message of a new commit. From the second error on, `Continue` is not there. When the error comes again right after the restart, `Open without tabs` starts Woodpile with a list of your repositories.
- While no Woodpile window has the focus, the open tab still shows changes and new commits, but less often: the pause between two refreshes is 5 to 60 seconds, longer in a slow repository. Other tabs and a minimized window wait. Woodpile refreshes at once when you come back. In the background of a focused window, a slow `git status` of another worktree also runs less often, at most once a minute.
- `Discard` on a selection of tracked and untracked files now also moves the untracked files to the Recycle Bin or Trash, and the question lists them. Before, it kept them.

### Added
- `Settings > Appearance > Highlight rows under the pointer` turns off the highlight that follows the pointer in the history, the sidebar and the lists. It is on by default. The selected row, buttons, menus and dialogs do not change.
- Changes shows staged and unstaged files as a tree. The check box of a folder, `Space`, `Delete` and the folder menu stage, unstage or discard all files of the folder in that list. The button above the staged files switches between the tree and the flat list.
- Commit details and commit comparison show files as a tree. A folder shows the diff of all its files, and its menu has `Copy folder path`, `Expand all` and `Collapse all`. The button above the files and `Settings > Appearance > Show changed files as tree` turn this off. The flat list now cuts a long path on the left, so the file name stays visible.
- A button beside the sidebar filter switches local branches between folders and a flat list. It changes the same setting as `Settings > Appearance > Show branches as tree`. A right click or the menu key on a sidebar folder offers `Expand all` and `Collapse all`.
- A force delete of a branch and `Drop stash` now keep a backup. `Actions > Backups…` lists it as `Branch deleted` or `Stash dropped`, and `Restore` brings it back.
- Woodpile asks for a user name, a password or the passphrase of an SSH key when git or ssh needs it, and it shows the fingerprint of an unknown SSH host. Before, such a fetch, pull or push failed, or waited forever with the OpenSSH of Windows. Git Credential Manager and your own askpass program (`core.askPass`, `GIT_ASKPASS` or `SSH_ASKPASS`) still come first. Woodpile does not save the answers.
- The `Backups…` window has a `Delete old backups…` button. It lists the backups older than 30 days and deletes them only after you confirm. The button is off when there are none.

### Fixed
- A screen reader reads the `Commit`, `Pull` and `Push` buttons and the `Worktrees` button of the narrow sidebar by their names, not as the number on them.
- The history of a repository with SHA-256 object names says `SHA-256 repositories are not supported.` Before, it asked you to try again.
- A closed repository no longer keeps its search index of file names in memory.
- An error in a timer no longer stops the timer without a message, for example the update of the command log. It shows the same dialog as other unexpected errors.
- The log file no longer loses lines when two Woodpile windows write to it at the same moment.
- A branch or tag name that starts with `-` is no longer read as a git option. Before, a rename of a branch to `-f` renamed the current branch over it, and the old commits of that branch had no name left.
- A change in an ignored folder no longer runs `git status`, for example during a build into `bin` and `obj`. This follows all ignore rules of git: `.gitignore`, `.git/info/exclude` and `core.excludesFile`. It also works for other worktrees and for submodules.
- A broken `woodpile.json` with worktree labels is no longer overwritten with empty labels. `Woodpile status` then fails with code `1`, and `Edit labels…` shows the error. `Edit labels…` also keeps a status that changed while the dialog was open.
- Woodpile no longer closes with an error when files change at the moment a repository opens.
- Closing Woodpile while it still opens the tabs of the last session no longer loses the other tabs. The active tab is also restored correctly.
- The selected commit stays selected when the history reloads twice in a row.
- A tab that is closed during a refresh no longer keeps running `git status` in the background.
- `Optimize` compares `git status` fairly before it decides about fsmonitor. Before, it timed the first run, which also starts the monitor, and could turn a useful fsmonitor off again.
- During a `git bisect` the banner says `Bisecting` and how to finish it. `Abort merge` and `Continue merge` no longer show when git has no merge to abort, also for the conflicts of a stash.
- Changes shows a message when another program locks the selected file. In a selection of several files, the other files still show.
- The folder template of new worktrees replaces `{repo}` with the repository folder, as its tooltip says.
- A commit, pull or other command that succeeded no longer shows as failed when only the refresh after it fails. Pull and merge refresh the tab once, not twice.
- A click on a commit in a large repository shows its files and diff without a freeze. Before, each click read every row of the history: about a quarter of a second for 300,000 commits.
- With fsmonitor on, Woodpile no longer runs `git status` all the time in an idle repository.
- Fast scrolling of the history no longer stutters, for example when you hold `Page Down`. The list uses the rows that leave the screen again. Before, it built each new row from zero.
- Holding an arrow key in the history no longer blocks the window. Commits that you only pass start no git process.
- A commit from another program always appears in the history. Before, it could stay missing until F5 when Woodpile ran its own command at the same moment.
- Reword, Fixup and Drop are off when Woodpile cannot check whether the commit is already on a remote.
- In a repository with many remote branches and no commit-graph, Amend, Reset and the menu of a commit no longer wait for seconds for the check if the commit is already on a remote. An unreadable remote branch no longer makes a commit look unpublished.
- Reword, Fixup, Drop, Amend, and `Continue`, `Skip` and `Abort` of a merge or rebase check the repository again before they run. A push, commit or merge that you made in a terminal a moment ago is no longer missed. The dialogs of Pull, Push, Merge, Rebase and Reset always name the current branch.
- The history of the current branch loads when its remote branch was deleted. Before, it showed an error after a merged branch was pruned.
- A failed auto-fetch shows `Auto-fetch failed` in the status bar, and its tooltip says why. A click opens `Fetch`. After a sign-in error, auto-fetch waits until you fetch all remotes without an error, so a wrong password is not sent again and again. In a repository with one remote, a pull also ends the wait. Before, the failure was not visible.
- Pull and Push find the remote in a partial clone. Before, they said that no remote is configured.
- The Pull dialog starts with the upstream of the current branch. When the remote has no such branch and no branch with the same name, you choose one. Before, the dialog took the first branch of the list, and one click could merge an unrelated branch.
- The search index of file names no longer downloads old file contents in a partial clone. In newly indexed commits, a search for the old name of a renamed file also finds the commit that renamed it.
- The history no longer jumps or goes empty when it reloads: on a click on a tag or branch of another branch, a commit, fetch or tag, and on `All branches`. The rows that you see stay in place, and the details do not blink.
- A switch to another tab and back keeps the selected commit.
- A click on a branch, a tag or a parent commit puts the commit in the middle of the history when it is out of view. Before, it was at the edge of the list.
- `Esc` in the history search brings back the commits that you saw before the search. When you selected a commit in the results, the history shows it with the commits around it. A refresh during a search no longer replaces the results with the full history for a moment.
- A tab remembers the scroll position of its history and its sidebar, also when new commits arrive while another tab is open. Before, the tab came back at another place.
- The sidebar keeps its place when a branch or tag appears above the visible rows, and when a section opens at the end of the list.
- After `Space` or a click on a check box in Changes, the next file gets the focus at once. Before, the focus went to the first file or was lost.
- `Discard` no longer destroys a new file that is where a tracked folder was, or new files in a folder where a tracked file was. It moves selected new files to the Recycle Bin first. When a file that was not selected is in the way, it changes nothing and names that file.
- `Unstage` of a renamed file unstages both the new and the old path.
- `Discard` of a folder or of several files no longer removes a nested git repository. The dialog names it. `Discard` of a file added with `git add -N` moves it to the Recycle Bin and does not empty it.
- `Discard all` moves new files to the Recycle Bin and says how many. Before, it deleted them for good. It stops and names the file when an untracked or ignored file is in the way, and it also restores the old path of a file moved with `git add -N`.
- `Discard` and `Discard all` no longer delete the files behind a junction that is where a tracked file was. They keep the work inside a submodule, also with `submodule.recurse`. They stop when a file changed while the question was open, or when a deleted file is on disk again.
- `Discard hunk` and `Discard selected lines` are off for a file added with `git add -N`. Before, they could delete the file for good.
- A stage of a file that still has conflict markers asks first.
- When you cancel a dialog of the changes list, the focus returns to the selected row.
- Discard is disabled with a reason when the selection has a conflicted file.
- With `i18n.commitEncoding` set, the commit of a new merge, a merging pull or `Continue` of a merge stays readable when a branch name, the remote URL or the prepared message is not ASCII. The message can still be damaged when it has a list of commits, and by squash, rebase, cherry-pick and revert. With the default `commit.cleanup`, `Continue` of a merge also removes the `# Conflicts:` lines, as `git merge --continue` does.
- `Restore` of a history backup is off while a merge, rebase, cherry-pick, revert or `git am` is not finished, with a tooltip that says why. Before, the reset left the repository in the middle of the operation.
- Restoring a backup no longer overwrites an ignored file that the backup tracks, for example `.env`. The dialog lists these files, and Woodpile puts them into a stash first, also when `Stash local changes first` is off. Other ignored files stay where they are. When a stash cannot keep what is in the way, for example a folder with ignored files where the backup has a file, a junction or a nested repository, `Restore` is off and the dialog says what to move.
- In a low window, the file lists in Changes stay visible and the Commit button stays inside the window, also during a merge. The message box gets shorter first. The left column scrolls only when this is not enough.
- In a narrow window, the buttons of the diff move under the file name, so the name stays readable.
- A refresh in Changes keeps all selected files and the scroll position. Before, the list showed one selected file, but an action could still change all the files of the old selection.
- A switch to another tab and back keeps the selected files in Changes. Before, no file looked selected, but a click on one check box could also stage the old selection. With the same file names in two tabs, the selection of one tab could move to the other.
- The sidebar lists scroll to their last row. The sections scroll together with one scroll bar, and the title, the filter and Working copy stay at the top.
- A git command that reads input no longer waits forever. Woodpile now gives every git process an empty input.
- Stage, unstage and discard of lines or hunks no longer damage a file that is not UTF-8. These actions are now off for such a file, with a tooltip. Stage or discard the whole file.
- The commit details no longer cut off the parents or the author line under a long subject. The header has a fixed height, the subject takes two lines and then an ellipsis, only the message body scrolls, and a right click offers `Copy message`. `Fixup with previous` in the header is now `Fixup`.
- The commit details no longer blink or jump when you select another commit. The parents show at once, and the old files and diff stay for up to 150 ms until the new ones arrive.
- Restoring a backup no longer drops your uncommitted changes. The dialog has `Stash local changes first`, on by default, and the status bar names the stash. With a clean tree the dialog no longer warns about lost changes.
- Cancel on the progress sheet no longer kills git while it writes files. Fetch and push stop at once. A commit, rebase, reset or stash finishes first, and the next steps do not start. Before, Cancel could leave `.git/index.lock` or a half-done rebase. Esc asks the same question.
- Closing the window or a tab no longer kills git. Woodpile asks first. It stops fetch and push, and waits until a commit or rebase finishes, then closes. `Delete worktree` is off while its tab runs an operation.
- The commit message box keeps its text after Woodpile closes. Each worktree has its own draft. Before, the text was lost.
- Auto-fetch uses the same queue as your commands. It skips a run when the repository is busy and stops when you start a command. Before, a pull, push or rebase could fail with "cannot lock ref".
- A cherry-pick or revert that stops on conflicts no longer shows "Cherry-pick failed". The conflict banner shows, as for a merge. The progress sheet now shows the git output of both commands.
- Amend and Reword no longer damage a commit message that is not UTF-8. An unchanged message of this kind is reused by git. Where git would damage a message, the app names the commit and says why. In that case Commit and Amend are off, and Reword can't save. Fixup and Drop show the reason after a click and change nothing.
- Reword of an older commit no longer damages the new message when `i18n.commitEncoding` is set.
- Discard of a hunk or of selected lines no longer removes a change that you did not confirm. If the file changed while the question was open, nothing changes and the status bar says so. Stage and unstage of hunks and lines check the file in the same way.
- `Discard all` restores only the files that changed when it asked. Delete of an untracked folder deletes only the files that the question counted.
- The banner of a merge or rebase always shows how many conflicts are left. A long branch name is cut instead, and its tooltip shows the full text.
- `Abort` of a merge, cherry-pick or revert says that all edits in the conflicted files are lost, also in files that are not marked as resolved.
- `Abort rebase` and `Skip commit` now say that all uncommitted changes in tracked files are lost.
- A refresh no longer moves the selection of a partly staged file from the unstaged list to the staged list.
- The status text after a history edit now points to `Actions > Backups…`.
- The Pull dialog shows the branches of the selected remote. Before, it kept the branches of the first remote. The merge or rebase mode of the repository in Settings now wins over the last choice in the dialog.
- When one part of a refresh fails, for example `git status`, the branches, worktrees and submodules still refresh. The status bar says that a part could not refresh. A command that fails also refreshes the tab, so a change that it made before the error shows.
- When git cannot read the repository, Pull, Push, Backups, Reset and the branch and tag actions show the error. Before, a failed read looked like "no remotes", "no backups" or "not pushed". A search that git stops says "Found N, search stopped".
- The history no longer reads all commits again when a refresh finds only other branches or tags that changed, for example after an auto-fetch in a large repository. Only the labels of the rows change.
- With a remote name that has a slash, for example `team/origin`, `Delete remote branch`, `Push`, `Fast-forward`, `Track remote branch`, `Create pull request` and `Checkout as local branch` use the right remote and branch. Before, Woodpile split the name at the first slash, so a delete could go to another remote.
- A command that adds or removes no commits in the history, for example `Lock worktree`, a stash or a new branch, no longer reads the whole history again. Only the labels of the rows change. A checkout, a new branch or a worktree action that fails or is cancelled also refreshes the tab, so a change that it made before the error shows.
- Stage, unstage and discard refresh only the changed files, so the next `Space` in Changes does not wait for the branches, worktrees and submodules. The state of a submodule still updates after you stage it.
- When the upstream of the current branch does not exist on the remote, for example after a delete, `Push to origin/x` below the commit message and `Pull origin/x` in the branch menu are off, with a tooltip that says why. Before, a commit with the check box on created the deleted branch on the remote again, and the pull always failed.

## [0.1.4] - 2026-12-22

The conflict banner is redesigned. It names the branches, counts the conflicts left and has actions for each file.
Blame, the Browse files window and keys for Fetch, Pull, Push and Stage all are new.
Settings has OK and Cancel. Menu items that cannot run now are off, with a tooltip that says why.
Unstage, pull with rebase and History edits no longer risk your work.
The Linux build is not tested. Use it at your own risk.

### Added
- Keys for Fetch (`Ctrl+Shift+F`), Pull (`Ctrl+Shift+L`), Push (`Ctrl+Shift+P`), Stage all (`Ctrl+Shift+S`) and the commit message box (`Ctrl+Shift+M`). They work when the matching button is enabled. On macOS use `Cmd`.
- `Repository → Browse files` (`Ctrl+Shift+E`) opens a window with the file tree of the current branch. It opens a folder on one click. The window closes when its tab closes. The size, place and tree width of the window are saved.
- Remote branch menus can open the Pull dialog with the selected remote and branch.
- Remote branch menus can rebase the current branch onto the selected remote branch.
- Remote branch menus can reset the current branch to the selected remote branch (soft, mixed or hard) and open a pull request page for it.
- `Merge into current…` in History merges the commit whose menu you opened into the current branch.
- Reuse one of the ten most recent commit messages saved for each repository from the commit Options menu.
- Diff views let you select lines with a click, `Shift`+click, `Ctrl`+click, a drag or the keyboard, and copy them with `Ctrl+C`. On the Changes screen, selected `+` and `-` lines can be staged, unstaged or discarded; the old `Hunks | Lines` switch and line list are gone.
- Diff views in History, file history and the diff preview window select text by character with a drag, a double click (word), a triple click (line) or `Shift`+click. `Ctrl+C` or the `Copy` menu item copies the code without line numbers and `+`/`-` signs. `Ctrl+A` selects all and `Esc` clears. In side by side mode a selection covers one side. The Changes screen keeps line selection.
- The commit subject and description in the details pane can be selected and copied with `Ctrl+C` or the context menu.
- When a merge stops on conflicts or after a squash merge, the commit message box shows the message that git prepared (`MERGE_MSG` or `SQUASH_MSG`) if the box is empty. `Continue` commits a merge with the text of the box, so you can edit the message first.
- The `Confirm Merge` window shows which branch merges into the current branch. The option `Create a new commit even if fast-forward is possible` (`--no-ff`) is off by default. A second option squashes the changes (`--squash`): git stages them and you write the commit message.
- `Settings → External tools` sets an external diff tool and a merge tool: WinMerge, KDiff3, Beyond Compare, P4Merge, Visual Studio Code, Meld, or a custom program with its own arguments (`$LOCAL`, `$REMOTE`, `$BASE`, `$MERGED`). `Ctrl+D` and the `External diff` menu item open the selected file in the diff tool, in Changes, in the files of a commit and in a comparison of two commits. A `Merge tool` button on a conflict row opens the file in the merge tool. When the tool exits with code 0 and no conflict markers remain, Woodpile marks the file resolved. The tools run in the background and Woodpile stays usable.
- A `Changes / History` switch in the header of the workspace, the menu items `View → Changes` and `View → History`, and the shortcuts `Ctrl+Shift+G` (Changes) and `Ctrl+Shift+H` (History) switch between the working copy changes and the history. The switch also closes blame and file history.
- A click on a branch, remote branch or tag in the sidebar opens History and selects the commit of that name. If the commit is not in the current branch, History switches to `All branches`. The click does not check out the branch.
- The commit area has a new layout: a `Commit as Name <email>` line, an `Options` menu with `Bypass commit hooks` and `Sign off`, a full-width message box, and a bottom row with `Amend`, `Push to <upstream>`, the subject counter and the `Commit` button. A warning shows when the git user name or email is not set.
- A `Push to <upstream>` check box next to `Amend` pushes the branch after a successful commit. It is off by default, Woodpile remembers it, and a failed push keeps the commit.
- Double-click a file in Changes or in the commit files list to open it in the editor from Settings.
- `Settings → Appearance → Commit message guide` turns the guide line on or off and sets its column (20 to 200).
- The commit message box uses the diff font and shows a vertical guide line after 72 characters. The subject counter uses the same number.
- Blame shows who changed each line of a file: short SHA, author and relative date per group of lines, an age strip, and the commit message in a tooltip. Open it with `Ctrl+Shift+A` or the `Blame` item in the Changes, commit file and file history views. `[` opens the previous revision of a line, `Alt+Left` and `Alt+Right` go back and forward, `Ctrl+G` goes to a line and `Ctrl+F` searches the file.
- Woodpile builds for Linux. Run `build-linux.sh` on Linux to get `output/linux-x64`. The CI build also uploads a `woodpile-linux-x64.tar.gz` artifact. The guide is in `docs/linux/README.md`. The Linux build is not tested. Use it at your own risk.

### Changed
- The banner for a merge, rebase, cherry-pick or revert has a new look. The title names the branches, for example `Merging feature/x into main`, and shows `2 of 3 conflicts left`. A green banner shows `All conflicts resolved`. `Continue` is the main button and is off with the tooltip `Resolve 2 conflicts first` while conflicts remain. `Abort` is a light button. A rebase also has `Skip commit`. Each file has `Open in editor`, `Merge tool`, `Take` (with `Ours` and `Theirs` and the branch names) and `Mark resolved`. A file that you resolved stays in the list as `resolved` with `Undo`. The list shows 5 files and then scrolls. Before, `Ours`, `Theirs` and `Resolve` were separate buttons and the banner showed only a count.
- The progress sheet for Fetch, Pull, Push and other git actions shows each git command as `$ git ...` before its output. A failed command ends with `Exit code N`. Passwords in URLs show as `***`. Before, the sheet showed only the output, so a Fetch with no new commits showed only `Completed successfully.`.
- Every command key shows in a menu item or in the tooltip of its button, for example `Shortcut: Ctrl+Shift+L` on `Pull`. The `Actions` menu has `Stage all` and `Go to commit message`, and the `File` menu has `Next tab` and `Previous tab`. `Keyboard shortcuts` groups the keys into Tabs, Repository, Changes, History, View, Diff and Browse files window. Before, `Fetch`, `Pull` and `Push` were in Tabs.
- Settings has `Cancel` and `OK` buttons. Changes show in the app at once, but the app saves them only when you press `OK`. `Cancel`, `Esc` and the close button undo them. `OK` is off while a field has an error, for example a wrong git path. Before, every change was saved at once and a wrong git path was saved. `Reset` for the interface font and the diff font asks for confirmation first.
- The size in `Choose UI Font` and `Choose Diff Font` is a number field with arrows, next to the slider. The size block sits closer to the weight list.
- History shows the text of the HEAD commit row (author, date and SHA, and the subject in the list layout) in bold.
- The numeric fields in Settings use `−` and `+` buttons on the left and right of the number, with the value centered.
- The commit area layout, commit message font and subject counter, and the `Changes` header.
- Dialogs, Settings and the command log follow the Windows 11 design system.

### Fixed
- `Unstage` and `Unstage all` show the git error when a repository with commits cannot restore the index. Before, Woodpile then removed the files from the index, and the next commit could delete them.
- `Pull` with rebase saves a backup of the current branch first. You can restore it in `History edits`. Woodpile deletes the backup when the pull does not rewrite local commits. Before, a pull with rebase had no backup.
- `Reword`, `Fixup` and `Drop` work when the git setting `rebase.abbreviateCommands` is `true`. Before, they failed with an unclear error.
- Opening `History edits` or a repository no longer deletes backups older than 30 days. Before, opening the window could delete the old backup that you wanted to restore.
- In the Bottom layout, `Reword...`, `Fixup with previous` and `Drop...` stay visible under the commit header. Before, a low details panel cut them off and the header scroll bar was hidden.
- In the Right layout, the commit description has normal weight and only the `HEAD` row is bold. Before, every description was bold, so `HEAD` did not stand out.
- `Delete` on the current branch, `Discard` on staged files and `Edit history` during a merge or rebase are off in the menus, with a tooltip that says why. `Reword`, `Fixup` and `Drop` buttons are off during a merge or rebase. Before, the first two opened a message window or did nothing, and the last opened a message window after the click.
- `Create pull request` is off for the base branch, in the local and the remote branch menu. A tooltip says why. Before, the item opened a message window.
- Settings keeps the saved git path without an error when the git check takes longer than 10 seconds. Before, a slow check showed an error and turned `OK` off.
- The app saves repository settings when `settings.json` has `null` for the recent commit messages. Before, it crashed.
- Settings shows `File not found: <path>` when the git path does not exist. A folder path finds git inside the folder. Before, Settings showed a green check with git from PATH. The app still falls back to git from PATH and writes a warning to the log.
- Choosing a recent commit message asks `Replace the current message?` when the message box has a different text.
- `Unstage selected lines` and `Unstage hunk` on a renamed file keep the rename. Before, they moved the file back to the old path in the index.
- Staging, unstaging or discarding selected lines in several hunks runs one `git apply`. If one hunk fails, nothing changes.
- `Discard selected lines` and `Stage selected lines` no longer use lines that you selected before you changed the tab, file or diff.
- The `Create` and `Checkout` buttons in the branch, tag and checkout dialogs no longer blink while you type or hold a key.
- `Pull into current` in the remote branch menu is disabled on a detached HEAD. Fetch, push and delete of a remote branch work when the remote name starts with `-`. Pull shows an error when the remote name starts with `-`.
- Settings is taller, so the `External tools` page shows without a scroll bar at the default and minimum size.
- A diff font that cannot be loaded no longer replaces your choice in the settings file. The font picker loads the font list in the background and shows `Loading fonts…` until it is ready.
- `Create branch...` in History starts the new branch at the commit whose menu you opened.
- Changing the diff font no longer fails when a system lists a font that cannot be loaded. The font picker skips that font, and the diff uses a working monospace fallback.
- A commit-graph without changed-path filters now shows `commit-graph: no path filters` in the status bar. `Optimize` writes the filters, and the blame hint `Optimize the repository to speed up blame` shows in such a repository. `Optimize` does not change refs, the index or files.
- `Abort` works after a squash merge that stopped on conflicts. Before, git refused because no merge was in progress.
- `Ours` and `Theirs` on a conflict file ask for confirmation first, because they replace your edits in the file. When one side deleted the file, the choice deletes it or keeps it as before. Before, it failed with a git error. The `Abort` button and its question name the operation: merge, rebase, cherry-pick or revert.
- `Merge` and `Pull` show git's message when git refuses to start, for example when a local edit of the same file would be overwritten. Before, the progress sheet closed with no message.
- An empty cherry-pick after you resolve conflicts with `Ours` shows a clear message, and the operation banner has a `Skip` button that drops the cherry-pick, as for a revert.
- In Settings, the navigation column grows with the interface font, so `Open settings file` is not cut at font size 16.
- With the command log open, the main window grows so that the history and the details keep their minimum height. The log is at least 96 pixels and at most 40 percent of the window high.
- The column titles of the History list line up with the text of the cells.
- The `Optimize the repository to speed up blame` hint shows only when the blame of the file is still running after 3 seconds. A small file no longer shows it.
- The empty start screen shows longer repository paths and scrolls when the window is small, and the progress sheet output grows with the window height. The sheet title shows the full command in a tooltip.
- The `Keyboard shortcuts` and `Backups` dialogs grow with the window. Shortcuts use one column in a narrow window, and a backup row cuts a long subject with `...` and shows the full row in a tooltip. The file list in the `Discard` confirmation cuts the start of a long path, not the file name, and shows the full path in a tooltip. The `Checkout remote branch` and confirmation dialogs can be made wider.
- The font picker dialog can be resized, and its font and weight lists show more rows in a larger window.
- The message fields in the `Edit commit message`, `New tag` and `Worktree labels` dialogs and the output in the error dialog grow when you resize the dialog.
- The `Push`, `Pull` and `New worktree` dialogs are 600 pixels wide and cannot be resized, and a message in the dialog footer wraps to two lines and shows the full text in a tooltip.
- Settings fields for paths and commands grow with the window. The field is always in the same row as its label. The label column is 240 pixels wide, or 180 pixels on a narrow page, and a label wraps to at most 2 lines. The window has a larger minimum size, and General fits in it.
- A revert that becomes empty after you resolve conflicts with `Ours` now shows a clear message, and the operation banner has a `Skip` button that drops the revert.
- `Pull` with the merge option no longer fails on a diverged branch when git config has no `pull.rebase` setting.
- An unstaged submodule change now shows the commits that the submodule moved to.
- The diff shows the correct path for a file whose name git writes in quotes, for example a name with non-ASCII characters.
- The diff shows a `+` or `-` marker in front of each added or removed line in inline and side-by-side mode, so the change does not depend on the line color.
- Accent colors keep their contrast: accent text is at least 4.5:1 in both themes (for example `#0078D4` is darkened in the light theme), accent fills are at least 3:1 against the dark background, and the green `ok` text is readable on selected rows.
- Small texts in the repository tab list (change count, worktree activity) and in the file history list use the 11 px caption size instead of 10 px. Only counters on badges stay at 10 px.
- Text arrows and shapes (`↑`, `↓`, `→`, `●`, `■`, `▾`) are replaced with icons or words: the ahead and behind count of a branch, the unpushed commit mark, the worktree activity line, the `Options` button and the compare header.
- Icon-only buttons (sidebar rail, pin, close tab, new tab) and the unpushed commit mark show a tooltip and have an accessible name.
- Error messages in the status line and the diff and history headers say what failed and what to do. The technical details go to the log file. Internal words such as "loading cache", "slow fallback" and the arrow in the speed report are replaced with plain text.
- Dialogs that only inform (About, Shortcuts, Settings, Backups, errors) have an outline `Close` button, not an accent one. The `OK` buttons now name the action (`Fetch`, `Go`, `Rename`, `Track`, `Use font`), and `Continue` is the accent button in the merge and rebase banner.
- The status bar shows only what needs attention. `Layout`, `Sidebar` and `Theme` moved out of it (they are in the `View` menu), `fsmonitor` and `commit-graph` show only when they are off, `0 to pull` is hidden, and an idle worktree is gray, not yellow.
- Field hints show an example value instead of repeating the label. Toolbar tooltips explain the action, `conflict(s)` and `file(s)` use the right plural form, and `wt` reads `worktree`.
- A pressed button is darker than a hovered one, and the commit header in the details pane has no scroll bar next to the `Copy SHA` button.
- Contrast, text roles, input tooltips, accessible button names, scroll bars and dialog sizing are improved across the app.
- A numeric field in Settings shows a focus frame, like a text box, when you reach it with `Tab`.

## [0.1.3] - 2026-12-21

Dialogs and Settings are redesigned in the Windows 11 style.
The command log is now a table with copy actions.
The progress sheet is fixed, and dialogs no longer appear in Alt+Tab.
Tabs with many branches open faster.

### Added
- Tabs can be renamed from the tab context menu or `Settings → Repository → Tab name`; the custom name is saved per repository (shared by its worktrees), and the tab menu also has `Copy path`, `Show in Explorer`, `Close` and `Close other tabs`.
- Commit files and Changes support multiple selection with `Ctrl+A`, `Ctrl+C`, multi-file diffs under per-file headers (up to 50 files and 20,000 lines), and context-menu actions for the whole selection; hunk and single-file controls stay hidden for multi-file diffs.
- Help → About Woodpile shows the app version, Git version, and repository link, with a `Copy` button for a one-line version string.
- Woodpile now requires Git 2.32 or later and checks the Git version at startup, in Settings and in the `status` command; startup offers to choose another Git executable if the found one is too old.
- Double-clicking or pressing Enter on a remote branch opens a Checkout dialog with a local branch name and a `Track remote branch` option; an existing local branch is checked out directly.
- Check boxes, text fields, combo boxes, and dialog choices show tooltips that explain the action and the Git option, including Amend and Errors only in the main window and the Settings fields.
- Branch, remote branch and tag lists support keyboard navigation: arrows move the selection, `F2` renames the selected branch, `Enter` checks it out and `Delete` deletes it with confirmation.
- Status bar controls are clickable: layout, sidebar mode and theme open a choice list, and fsmonitor and commit-graph open the Repository settings tab.

### Changed
- The command log is now a table with Time, Duration, Exit, Repository, Command and Folder columns. You can select several rows. `Ctrl+C` or `Copy command` copies the commands, and `Ctrl+Shift+C` or `Copy row` copies tab-separated rows. A failed command shows a red exit code and its error text. The Command column hides the `-c core.quotepath=false -c color.ui=false` prefix, and copy still gives the full command.
- Settings uses a two-pane layout with page navigation, setting cards, and links to the settings file and logs folder. Controls include segmented choices, accent swatches with hex validation, numeric minute fields, font descriptions with Reset, and a live Git check under the path field with Browse.
- All dialogs share one frame: the title appears only in the window title bar, forms put the label above each field, footers have a grey band with 32 px buttons, and check boxes share one layout. Forms validate in the footer and show no error before you type. A text field is selected on open only when you rename.
- Question dialogs show the question in 16 px semibold above a 14 px detail, with a larger icon and verb button labels. Confirmations list the affected files and keep Cancel as the default for dangerous actions. Error dialogs show git output in a scrollable box with a `Copy` button.
- The Pull dialog shows the branch and the `N commits to pull` count on top, Remote and Branch side by side with a refresh button and the URL below, and a Fast-forward only / Merge / Rebase switch with a hint line.
- The Push dialog shows the branch and the commit count on top, Remote and Remote branch side by side with the URL below, and a warning banner with a red `Force push` button that confirms before using `--force-with-lease`.
- The Create branch, New tag, Stash, Checkout remote, Fetch, Merge and New worktree dialogs use the shared layout. Create stays off until the name is valid. The worktree dialog has a New branch / Existing branch switch and an agent labels box.
- The Changes screen has a line between the file lists and the diff, a header line and background for the diff, and a hint in an empty Staged or Unstaged list.
- Scroll bars no longer cover content: lists and panels keep a 12 px gutter on the right in the sidebar, commit header, Changes lists, command log, Settings and dialog lists.

### Fixed
- Dialogs no longer appear as separate Alt+Tab or taskbar entries and have no minimize or maximize button; large dialogs still resize by their edge.
- While the progress sheet is open, the workspace has one even dim overlay instead of grey plates on sidebar rows, the branch bar and filter box; the sheet takes focus and `Tab` stays inside it.
- The progress sheet is 60% of the window width, between 560 and 1100 px, so error text is easier to read.
- When a command in the progress sheet ends while `Cancel` has focus, focus moves to `Close` instead of getting lost.
- Error output in the progress sheet wraps instead of being cut off on the right, and the output is shown with `Show output` checked when a command fails.
- The progress sheet handles carriage-return progress updates without growing past its line limit, keeps the log scrolled to the end, and returns focus to the workspace when it closes.
- The progress sheet no longer stays open and blocked after an unexpected failure while creating a worktree or running a command.
- Disabled toolbar and sidebar buttons look pale without a grey fill or border, for example during a command and on the start screen.
- The tab spinner now turns in place instead of circling around its top-left corner and leaving the tab.
- Tooltips open below the control instead of at the pointer and are click-through, so they do not cover what you click.
- History row text fades only when it does not fit its column; ref labels cap their width at 220 px with a full-name tooltip and leave at least 120 px for the commit subject.
- Button labels are centered in all buttons, including dialog action buttons and wide buttons.
- Branch and tag dialogs check names with Git before closing, reject names with spaces or `..` and names that already exist, and show a footer error, so no raw Git error reaches the progress sheet.
- Settings no longer silently replaces invalid auto-fetch minutes, active threshold, or accent values; invalid fields show a red border and a footer error, and the last valid value stays in use.
- Tag creation from the toolbar always targets `HEAD` and the dialog names the target; reset asks before moving a pushed branch, lists files lost by a hard reset, and notes a locked worktree when deleting it; failed commands such as Push show a `failed` title; lock, unlock and worktree removal close the progress sheet on success; comparison and stash previews drop raw `---`/`+++` headers; the history scrollbar no longer covers the SHA column; the dark-theme search box keeps its theme background on focus; and Discard is disabled with `Nothing to discard` when there are no changes.
- Opening a tab with many branches rebuilds the sidebar once after refs and status arrive, worktree details load up to four at a time, and command log entries are batched every 100 ms.
- Branches with a local upstream branch load history instead of failing on a bad revision; history rewrites keep their backup ref when a rebase fails or is cancelled; web and pull-request URLs strip credentials, and unknown hosts open the repository page; the watcher refreshes submodules on `.gitmodules` and submodule `HEAD` changes; worktree tabs share one auto-fetch per common Git directory and skip busy tabs.
- The command log panel is capped at 40% of the window height and keeps its header controls visible; the Bottom layout caps the lower details panel at 45% of the available height; dialogs update their title and font size when the UI font changes.
- New worktrees use the worktree folder creation time as activity when it is newer than the last commit; stash rows show the message with `stash@{N}` on the right and a full tooltip; deleting an unmerged branch shows one `Force delete` confirmation; the tag menu has a header; filtering resets sidebar scroll; `Esc` clears the sidebar filter; and ref labels prefer `HEAD`, upstream, `main`/`master` and tags before other branches.
- Sidebar tree groups collapse and expand on a single click and with Left/Right/Enter/Space; a collapsed group shows a check mark when it contains the current branch, and filtering expands all groups.
- A command that changes refs reloads history once: the watcher skips the duplicate reload when refs did not change or a reload just ran.
- The commit details header uses separate author/date, hash and `Copy SHA` columns with an 8 px gap, so the button no longer overlaps the hash.
- Mixed discard confirms only tracked files and says that untracked files are kept; file history no longer shows raw `---`/`+++` headers; the start screen hides empty toolbar badges; the commit menu disables `Checkout detached` and `Cherry-pick` on `HEAD`; the Fetch dialog uses `Overwrite local tags (--force)`; the Repository settings path trims from the start with a tooltip; and the menu shows the search and branch shortcuts.
- Partially staged files count once in the Commit badge and changed-file count, the Amend button reads `Amend` or `Amend message`, and binary files show `Binary file, N bytes` centered in the diff panel.
- Stage, unstage and discard keep the selected file open, so you can apply several hunks in a row without clicking the file again.
- Hunk stage and discard buttons are drawn in each hunk header, so every hunk is reachable even when the file has many hunks.
- A failed stage, unstage or discard refreshes the file list, so check boxes match the new staged state.
- Empty diff lines use the same height as other lines, so line numbers are no longer clipped.
- Sidebar lists no longer leave empty gaps, branch, remote and tag rows line up with the navigation rows, and tab titles stay clear of the close button with a fixed progress indicator slot.
- Clicking the label of a check box or radio button toggles the control; in the Push dialog, clicking the local branch name toggles `Push?`.
- Restoring a maximized window returns it to its previous position and size, including after the app starts maximized.
- Renamed files show both paths as `old → new` in file lists and show a rename diff instead of a whole-file addition; an unchanged rename shows `Renamed from <old>. No content changes.` without hunk buttons.
- The Changes screen keeps the commit message box and `Commit` button visible with long file lists, and the staged and unstaged lists scroll independently.
- Menu items and other async UI handlers show an error dialog instead of the general crash dialog when an action fails.
- Deleting a worktree from its own tab now removes it and closes the tab instead of cancelling the operation.
- The history/details splitter moves in both Bottom and Right layouts and saves its position after each drag; the Right layout no longer clips the details panel on the right.
- Commit context menu has an `Edit history` submenu with `Reword…`, `Fixup into previous` and `Drop…`, and the backup list is labelled `Backups…`.
- History rewrites keep uncommitted changes: rebase uses `--autostash` and no longer creates a stash before the operation dialog.
- Layout options in the View menu show `Ctrl+1`, `Ctrl+2` and `Ctrl+3` instead of `Ctrl+Cancel`, `Ctrl+Backspace` and `Ctrl+Tab`.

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
