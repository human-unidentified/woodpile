# Woodpile

A fast Git client for Windows, built for large repositories and for work with many worktrees.

<p align="center"><img src="docs/images/woodpile-light-dark.png" alt="Woodpile main window in light and dark theme" width="900"></p>

Woodpile starts in well under a second, shows a history of 200 000 commits without a wait, and treats worktrees as first-class items — which helps when several AI agents work in one repository at the same time. It is a native application (C#, .NET 10, Avalonia, Native AOT): no Electron, no installer, one folder.

> **Status:** early (0.x). The author uses it every day, but expect rough edges. Windows is the supported platform. Release archives exist for Windows only. Linux and macOS build from the same code and are not tested. Use the Linux build at your own risk. For Linux, see [docs/linux](docs/linux/README.md).

## Install

1. Download `Woodpile-<version>-win-x64.zip` (or `win-arm64`) from the [Releases](https://github.com/human-unidentified/woodpile/releases) page.
2. Extract the archive to any folder and run `Woodpile.exe`.

Requirements: Windows 10 or 11, and [Git for Windows](https://git-scm.com/download/win) 2.32 or later in `PATH` (or set the path in **Settings → General**). Woodpile is developed and tested with Git 2.56.

The executable is not code-signed yet. Windows SmartScreen can show a warning on the first start: select **More info → Run anyway**. Each archive has a `.sha256` file; verify the download with `Get-FileHash <zip> -Algorithm SHA256`.

To keep settings next to the program (portable mode), create an empty file `portable.flag` in the folder with `Woodpile.exe`.

## Open a repository from the command line

Run `Woodpile.exe <folder>` to open a repository in a tab. Run `Woodpile.exe .` to open the repository of the current folder. The tabs of the last session open first. Then the named repository opens and becomes the active tab. A path inside a repository opens its top folder. If a tab has the repository already, that tab becomes active. A folder that is not a repository, a missing folder or a file shows the same status text as **Open repository**.

One settings folder has one Woodpile window. Start Woodpile again and the open window comes to the front; a folder on the command line opens there as a tab, and the new process ends. Two windows never write the same `settings.json`, so open tabs and options cannot overwrite each other. A portable copy has its own settings folder (its `data` folder), so it runs beside the installed copy. Helper starts are not affected: `status` and the editor starts for a history edit work while the window is open.

## What it does

| Area | Features |
|---|---|
| **History** | Commit graph, branch / remote / tag badges, unpushed markers, `Current branch` / `All branches`, filter by authors and author-date ranges, compare two commits, file history |
| **Search** | By message, author, hash and file path (`author:`, `msg:`, `sha:`, `file:`), with a cached path index; `Ctrl+F` searches the focused diff, the blame file or history |
| **Changes** | Files as a tree or a flat list; stage and unstage by folder, file, hunk or line; discard; commit and amend, with a warning before a commit of secrets, keys or large files; stash; submodule changes; select several files for a combined diff |
| **Diff** | Inline and side-by-side, virtualized for large files; combined diff for several files; syntax colors with a theme for the light and the dark look (**Settings → Appearance**); compact line height; marks on changed words; options to hide line ending or whitespace changes; arrows to the next and previous change; search with highlighted matches (`Ctrl+F`, `F3` / `Shift+F3`) |
| **Branches and remotes** | Create, checkout, rename, delete, merge; rebase onto a branch or remote branch; reset to a remote branch (soft, mixed or hard); fetch, pull, push; tags; compare a local or remote branch with `HEAD` (`Compare with HEAD`); `Create pull request` link |
| **Conflicts** | Banner with `Abort` / `Continue` for merge, rebase, cherry-pick and revert; per-file `Ours` / `Theirs` / open in editor |
| **Commits** | Cherry-pick and revert from the history menu |
| **Blame** | Author, date and age per group of lines; go to a line, find, blame the previous revision, back and forward |
| **Files** | `Browse files` window at any branch, tag or commit: file tree, Contents with syntax colors, search with previous and next match buttons, Blame, History of a file or folder, `Ctrl+P` file filter, safe open or save of commit files, experimental Last change column (Git 2.54+) |
| **External tools** | External diff tool and merge tool (WinMerge, KDiff3, Beyond Compare and others), set in **Settings → External tools** |
| **Worktrees** | Create, open in a tab, lock, prune, delete; agent and task labels; activity status |
| **History editing** | Reword, fixup and drop local commits, with an automatic backup ref and undo |
| **Interface** | Repository tabs with custom names, confirmation before closing tabs and windows, three layouts, light and dark theme, accent color, font settings, keyboard shortcuts in **Help → Keyboard shortcuts** |
| **Diagnostics** | Command log table with copy, log files with masked credentials, repository health checks, Git version check, About |

Not there yet: interactive rebase, clone, init, remote management (add, rename, remove), Git LFS UI.

## Keyboard

| Shortcut | Action |
|---|---|
| `Ctrl+T` / `Ctrl+W` | Open repository / close tab after confirmation |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Ctrl+Shift+G` / `Ctrl+Shift+H` | Show Changes / History |
| `Ctrl+F` | Search the focused diff, the blame file, or history |
| `Ctrl+Shift+B` | Switch or create a branch |
| `Ctrl+Shift+E` | Browse files of the repository in a new window |
| `Ctrl+Shift+A` | Blame the selected file |
| `Ctrl+D` | Open the selected file in the external diff tool (set it in **Settings → External tools**) |
| `Ctrl+Enter` | Commit changes from the commit message box |
| `Ctrl+Shift+F` / `Ctrl+Shift+L` / `Ctrl+Shift+P` | Fetch / Pull / Push |
| `Ctrl+Shift+U` | Update all local branches from their upstreams |
| `Ctrl+Shift+S` | Stage all unstaged changes |
| `Ctrl+Shift+M` | Go to the commit message box |
| `Space` | Stage or unstage the selected changes; select the focused history commit |
| `Delete` | Discard or delete the selected change |
| `Ctrl+A` / `Ctrl+C` | In file lists: select all files / copy their paths. In the diff: select all / copy the selection |
| `Up` / `Down` | Move through the sidebar, or select lines in a Changes diff (`Shift` extends the selection) |
| `Enter` | Open commit details in the Off layout, activate a sidebar item, or stage the selected lines in Changes |
| `F2` / `Delete` | Rename a local branch / delete a branch or tag in the sidebar |
| `Left` / `Right` / `Enter` | Close or open a folder in the sidebar, Changes or commit files |
| `Shift+F10` or `Menu` | Open the context menu (sidebar and history) |
| `Ctrl+1` / `2` / `3` | Layout: details at the bottom / on the right / off |
| `Ctrl+B` | Pin or auto-hide the sidebar |
| `F7` / `Shift+F7` | Next / previous change in the diff |
| `Enter` / `Shift+Enter`, `F3` / `Shift+F3` | Next / previous match in diff search |
| `F5` | Refresh the current repository |
| `Esc` | Clear selection or search, close blame or details, dismiss an overlay, or ask to stop a running git command (in a text field, Esc clears the selection instead of stopping the command) |

In the blame view:

| Shortcut | Action |
|---|---|
| `Ctrl+G` | Go to a line |
| `Ctrl+F` | Find in the file |
| `F3` / `Shift+F3` | Next / previous match |
| `Enter` / `Shift+Enter` | Next / previous match in the search box |
| `Ctrl+C` | Copy the current line |
| `Up` / `Down`, `PgUp` / `PgDn`, `Home` / `End` | Move through the file |
| `Alt+Up` / `Alt+Down` | Previous / next commit group |
| `Enter` | Open the current line's commit |
| `[` | Blame the previous revision of the current line |
| `Alt+Left` / `Alt+Right` | Back / forward |

In the command log, `Ctrl+C` copies the selected commands and `Ctrl+Shift+C` copies their full rows.

In the **Browse files** window:

| Shortcut | Action |
|---|---|
| `Ctrl+1` / `Ctrl+2` / `Ctrl+3` | Show Contents / History / Blame; in the main window these keys change the details layout |
| `Ctrl+P` | Focus the file filter |
| `Ctrl+F` | Find in Contents, Blame or the focused diff |
| `F3` / `Shift+F3` | Next / previous match in Contents, Blame or the focused diff |
| `Enter` / `Shift+Enter` | Next / previous match in a Contents, Blame or diff search box |
| `Up` / `Down`, `PgUp` / `PgDn`, `Home` / `End` | Move through the file tree, filter results or history list |
| `Left` / `Right` | Collapse or expand a folder, or go to its parent or first child |
| `Enter` | Expand or collapse a folder, or go to a file in the filter results |
| `Ctrl+C` | Copy the current line in Contents or Blame |
| `Menu` / `Shift+F10` | Open the file tree context menu |
| `Esc` | Clear the file filter and return to the tree, close search, or return from Blame to Contents |
| `F5` | Refresh files and history in this Browse window |
| `Ctrl+W` | Close the Browse window after confirmation |

The full list, in groups, is in **Help → Keyboard shortcuts**. Many keys also show in a menu item or in the tooltip of a button. On macOS use `Cmd` instead of `Ctrl`.

## Worktrees and AI agents

Each worktree appears in the sidebar with its branch, the number of changed files and the time of the last activity. A worktree can carry two labels: the **agent** that works in it and the **task**.

An agent can report what it does. The text appears in the Woodpile window at once:

```powershell
Woodpile.exe status "running tests"
```

The command does not open a window. It finds the worktree from the current folder, writes the text to `woodpile.json` in the Git folder of the worktree, and exits with code `0` (code `1` outside a repository, or when `woodpile.json` cannot be read).

Add this paragraph to the `AGENTS.md` or `CLAUDE.md` of your project:

> When you work inside a Woodpile worktree, report your current activity with `Woodpile.exe status "<short description>"` when you start a major step and when you finish it. If `Woodpile.exe` is not in `PATH`, use its full path.

## Where data is stored

| | Windows | Linux | macOS |
|---|---|---|---|
| Settings | `%APPDATA%\Woodpile\settings.json` | `~/.config/Woodpile` | `~/Library/Application Support/Woodpile` |
| Logs | `%LOCALAPPDATA%\Woodpile\logs` | `~/.local/state/Woodpile/logs` | `~/Library/Logs/Woodpile` |
| Cache | `%LOCALAPPDATA%\Woodpile\cache` | `~/.cache/Woodpile` | `~/Library/Caches/Woodpile` |

Apart from the Git operations that you start, Woodpile writes only this into your repositories:

- backup refs `refs/woodpile/backup/*` before a history edit and before a discard of tracked edits;
- a `woodpile-discard-*` copy of the file in the Git folder during a discard of a hunk or lines; it stays only when the discard does not finish, and the status bar then shows it;
- `woodpile.json` in the Git folder of a worktree, and the branch description in the Git config, for worktree labels;
- a `/.worktrees/` line in `.git/info/exclude` when you create a worktree in the default location;
- Git settings and a commit-graph when you accept a fix from the repository health checks.

Woodpile runs your installed `git` for every operation. It has no network code of its own and sends no telemetry.

## Build from source

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download), Git, and for the Native AOT build the Visual Studio Build Tools with the **Desktop development with C++** workload.

```powershell
dotnet build Woodpile.sln                   # warnings are errors
dotnet test Woodpile.sln
dotnet run --project src/Woodpile.App       # debug run
.\build.cmd                                 # Native AOT, win-x64, into .\output\win-x64
.\build.cmd win-arm64                       # needs the C++ ARM64 build tools
```

### Build on Linux

The Linux build is not tested. Use it at your own risk.

Native AOT cannot build for another OS. Run `./build-linux.sh` on Linux, or `build-linux.cmd` on Windows with WSL. The result is in `output/linux-x64`. Every pull request also builds a Linux package in CI.

Setup, runtime packages and known limits: [docs/linux](docs/linux/README.md).

```text
src/Woodpile.Platform/    Processes, settings, logging, OS shell (no git, no UI)
src/Woodpile.Git/         Git runner, parsers, models, operations, search (no UI)
src/Woodpile.App.ViewModels/ View models and command flows (no Avalonia)
src/Woodpile.App/         Avalonia application (Woodpile.exe)
tests/Woodpile.Tests/     xUnit tests
tests/Woodpile.WindowTests/ Tests of the main window, no screen needed
docs/                     Release process and notes
```

How Woodpile talks to Git: it starts `git` with an argument list (never a shell string), reads machine-readable output (`-z`, `--porcelain`, custom `--format`) as a stream, and logs every call. There is no `libgit2`.

## Contributing

Changes go through pull requests; see [docs/contributing.md](docs/contributing.md) for the workflow. [AGENTS.md](AGENTS.md) has the code conventions and the build rules (they apply to people too). Release steps are in [docs/release.md](docs/release.md), the version history is in [CHANGELOG.md](CHANGELOG.md).

## License

[MIT](LICENSE)

The licenses of the included libraries, syntax grammars and color themes are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
