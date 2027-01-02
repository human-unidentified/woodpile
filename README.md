# Woodpile

A fast Git client for Windows, built for large repositories and for work with many worktrees.

<p align="center"><img src="docs/images/woodpile-light-dark.png" alt="Woodpile main window in light and dark theme" width="900"></p>

Woodpile starts in well under a second, shows a history of 200 000 commits without a wait, and treats worktrees as first-class items — which helps when several AI agents work in one repository at the same time. It is a native application (C#, .NET 10, Avalonia, Native AOT): no Electron, no installer, one folder.

> **Status:** early (0.x). The author uses it every day, but expect rough edges. Windows is the supported platform. Release archives exist for Windows only. Linux and macOS build from the same code. The Linux build passed a smoke test on Ubuntu 26.04.1 LTS with Wayland at 166% scaling; macOS is not tested. Use the Linux build at your own risk. For Linux, see [docs/linux](docs/linux/README.md).

## Install

1. Download `Woodpile-<version>-win-x64.zip` (or `win-arm64`) from the [Releases](https://github.com/human-unidentified/woodpile/releases) page.
2. Extract the archive to any folder and run `Woodpile.exe`.

Requirements: Windows 10 or 11, and [Git for Windows](https://git-scm.com/download/win) 2.32 or later in `PATH` (or set the path in **Settings → General**). Woodpile is developed and tested with Git 2.56.

The executable is not code-signed yet. Windows SmartScreen can show a warning on the first start: select **More info → Run anyway**. Each archive has a `.sha256` file; verify the download with `Get-FileHash <zip> -Algorithm SHA256`.

To keep settings next to the program (portable mode), create an empty file `portable.flag` in the folder with `Woodpile.exe`.

## What it does

| Area | Features |
|---|---|
| **History** | Commit graph, branch / remote / tag badges, unpushed markers, `Current branch` / `All branches`, filter by authors and author-date ranges, compare two commits, file history |
| **Search** | By message, author, hash and file path (`author:`, `msg:`, `sha:`, `file:`), with a cached path index; `Ctrl+F` searches the focused diff, the blame file or history |
| **Changes** | Files as a tree or a flat list; stage and unstage by folder, file, hunk or line; discard; commit and amend, with a warning before a commit of secrets, keys or large files; stash; submodule changes; select several files for a combined diff |
| **Diff** | Inline and side-by-side, virtualized for large files; combined diff for several files; syntax colors, marks on changed words, whitespace options and search |
| **Branches and remotes** | Create, checkout, rename, delete, merge, rebase and reset; fetch, pull, push; tags; compare a branch with `HEAD`; `Create pull request` link |
| **Conflicts** | Banner with `Abort` / `Continue` for merge, rebase, cherry-pick and revert; per-file `Ours` / `Theirs` / open in editor |
| **Commits** | Cherry-pick and revert from the history menu |
| **Blame** | Author, date and age per group of lines; a list of the other files of the commit or of Changes; select and copy text, go to a line, find, blame the previous revision, back and forward |
| **Files** | `Browse files` window at any branch, tag or commit: file tree, Contents with text selection, search, Blame and History |
| **External tools** | External diff tool and merge tool (WinMerge, KDiff3, Beyond Compare and others), set in **Settings → External tools** |
| **Worktrees** | Create, open in a tab, lock, prune, delete; agent and task labels; activity status |
| **History editing** | Interactive rebase of several commits; reword, fixup and drop one commit, with an automatic backup ref and undo |
| **Interface** | Repository tabs with custom names, confirmation before closing tabs and windows, three layouts, light and dark theme, accent color, font settings, keyboard shortcuts in **Help → Keyboard shortcuts** |
| **Diagnostics** | Command log table with copy, log files with masked credentials, repository health checks, Git version check, About |

Not there yet: interactive rebase, clone, init, remote management (add, rename, remove), Git LFS UI.

## Worktrees and AI agents

Each worktree appears in the sidebar with its branch, the number of changed files and the time of the last activity. A worktree can carry two labels: the **agent** that works in it and the **task**.

An agent can report what it does. The text appears in the Woodpile window at once:

```powershell
Woodpile.exe status "running tests"
```

The command does not open a window. It finds the worktree from the current folder, writes the text to `woodpile.json` in the Git folder of the worktree, and exits with code `0` (code `1` outside a repository, or when `woodpile.json` cannot be read).

Add this paragraph to the `AGENTS.md` or `CLAUDE.md` of your project:

> When you work inside a Woodpile worktree, report your current activity with `Woodpile.exe status "<short description>"` when you start a major step and when you finish it. If `Woodpile.exe` is not in `PATH`, use its full path.

## Usage and data

You can [open a repository from the command line](docs/usage.md#open-a-repository-from-the-command-line); see also [where data is stored](docs/usage.md#where-data-is-stored). Woodpile runs your installed `git` for every operation. It has no network code of its own and sends no telemetry.

## Documentation

All documents are listed in [docs/README.md](docs/README.md).

- [Keyboard shortcuts](docs/keyboard.md)
- [Usage and data](docs/usage.md)
- [Woodpile on Linux](docs/linux/README.md)
- [Contributing](docs/contributing.md)
- [Release process](docs/release.md)

## Build from source

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download), Git, and for the Native AOT build the Visual Studio Build Tools with the **Desktop development with C++** workload.

```powershell
dotnet build Woodpile.sln                   # warnings are errors
dotnet test Woodpile.sln
dotnet run --project src/Woodpile.App       # debug run
.\build.cmd                                 # Native AOT, win-x64, into .\output\win-x64
.\build.cmd win-arm64                       # needs the C++ ARM64 build tools
```

## Contributing

Changes go through pull requests; see [docs/contributing.md](docs/contributing.md) for the workflow. [AGENTS.md](AGENTS.md) has the code conventions and the build rules (they apply to people too). The version history is in [CHANGELOG.md](CHANGELOG.md).

## License

[MIT](LICENSE)

The licenses of the included libraries, syntax grammars and color themes are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
