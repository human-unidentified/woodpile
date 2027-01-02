# Usage

## Open a repository from the command line

Run `Woodpile.exe <folder>` to open a repository in a tab. Run `Woodpile.exe .` to open the repository of the current folder. The tabs of the last session open first. Then the named repository opens and becomes the active tab. A path inside a repository opens its top folder. If a tab has the repository already, that tab becomes active. A folder that is not a repository, a missing folder or a file shows the same status text as **Open repository**.

One settings folder has one Woodpile window. Start Woodpile again and the open window comes to the front; a folder on the command line opens there as a tab, and the new process ends. Two windows never write the same `settings.json`, so open tabs and options cannot overwrite each other. A portable copy has its own settings folder (its `data` folder), so it runs beside the installed copy. Helper starts are not affected: `status` and the editor starts for a history edit work while the window is open.

## Repository tabs

Each open repository has a tab. To change the order, drag a tab with the mouse, or use **Move left** and **Move right** in its menu. `Esc` cancels a drag. `Shift+F10` opens the menu of the focused tab. Woodpile keeps the order after a restart. When the tabs do not fit, use the mouse wheel or the arrow buttons at the ends of the row.

## Commit window

A double click on a commit in History opens the commit in its own window. `Enter` and `Open in new window` in the commit menu do the same. The window shows the message, the files and the diff. It only reads, and `Ctrl+W` closes it.

Drag the line below the header to change its height, and double-click it to fit the message again. A parent button and `Show in History` select that commit in the main window.

The menu of a file has `Open`, `Copy path`, `External diff` and `File history at this commit in Browse files`. The message has `Copy` and `Copy message`.

The Off layout shows History only. To compare two commits, use the Bottom or the Right layout.

## Where data is stored

| | Windows | Linux | macOS |
|---|---|---|---|
| Settings | `%APPDATA%\Woodpile\settings.json` | `~/.config/Woodpile` | `~/Library/Application Support/Woodpile` |
| Logs | `%LOCALAPPDATA%\Woodpile\logs` | `~/.local/state/Woodpile/logs` | `~/Library/Logs/Woodpile` |
| Cache | `%LOCALAPPDATA%\Woodpile\cache` | `~/.cache/Woodpile` | `~/Library/Caches/Woodpile` |

Apart from the Git operations that you start, Woodpile writes only this into your repositories:

- backup refs `refs/woodpile/backup/*` before a history edit and before a discard of tracked edits;
- snapshot refs `refs/woodpile/snapshots/*` with your unsaved work, see [Snapshots of unsaved work](#snapshots-of-unsaved-work);
- a `woodpile-discard-*` copy of the file in the Git folder during a discard of a hunk or lines; it stays only when the discard does not finish, and the status bar then shows it;
- `woodpile.json` in the Git folder of a worktree, and the branch description in the Git config, for worktree labels;
- a `/.worktrees/` line in `.git/info/exclude` when you create a worktree in the default location;
- Git settings and a commit-graph when you accept a fix from the repository health checks.

Woodpile runs your installed `git` for every operation. It has no network code of its own and sends no telemetry.

## Snapshots of unsaved work

Woodpile saves the unsaved work of each open repository every 5 minutes. A snapshot is a hidden commit under `refs/woodpile/snapshots/`. It has the staged, unstaged and new files. Your files, the index and the branch do not change.

- `Actions`, `Snapshots…` lists the snapshots. There you save one now, restore one or delete it.
- A restore writes only the files that had unsaved work. It saves their current content in a new snapshot first. It deletes no file and does not change the index.
- A snapshot does not have ignored files, files inside submodules, files over 10 MB, files that another program locks, files in a linked folder and files with a name that Windows cannot use, for example `nul`. The list shows the number of skipped files, and the tooltip names them.
- If a file has both staged and unstaged changes, the snapshot has only the content on disk.
- Woodpile makes no automatic snapshot when the unsaved files are larger than 500 MB together.
- After an automatic snapshot, Woodpile deletes snapshots older than 7 days and keeps the last 20 automatic ones of each branch. The newest snapshot always stays.

`Settings`, `General` has the interval, the limits and the largest file size. An interval of `0` turns the automatic snapshots off.

## One file from a stash

In the menu of a stash, `Restore file…` lists the files of the stash. Choose one to write it into the working copy. The stash stays in the list, and the index does not change. If the file is on disk, Woodpile asks first and keeps a backup in `Actions`, `Backups…`. A file that the stash deleted cannot be restored.

## Lost commits and stashes

`Actions`, `Lost & found…` shows what you can bring back: lost commits, lost stashes, backups and snapshots. The search only reads the repository.

- `Lost commits` has commits that no branch, tag, stash or backup keeps, for example after a reset, an amend or a deleted branch. If several lost commits follow each other, the list has only the last one. `Restore as branch…` creates a new branch there and does not switch to it.
- `Lost stashes` has dropped stashes. `Restore as stash…` puts one back in the stash list and does not change your files.
- The lists show the newest 200 entries. They do not show deleted snapshots.
- Git deletes lost commits in a later cleanup (`git gc`). Woodpile never starts this cleanup from the window.

## Close questions

Woodpile asks before it closes the window or a repository tab. Select `Do not ask again` in the question or clear `Ask before closing Woodpile` or `Ask before closing tabs` in `Settings`, `General`, to stop the question. Closing while a command still runs always asks.
