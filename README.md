# Woodpile

A fast Git client for Windows, built for large repositories and for work with many worktrees.

<p align="center"><img src="docs/images/woodpile-light-dark.png" alt="Woodpile main window in light and dark theme" width="900"></p>

Woodpile starts in well under a second, shows a history of 200 000 commits without a wait, and treats worktrees as first-class items — which helps when several AI agents work in one repository at the same time. It is a native application (C#, .NET 10, Avalonia, Native AOT): no Electron, no installer, one folder.

> **Status:** early (0.x). The author uses it every day, but expect rough edges. Windows is the supported platform. Release archives exist for Windows only. Linux and macOS build from the same code and are not tested yet. For Linux, see [Build on Linux](#build-on-linux).

## Install

1. Download `Woodpile-<version>-win-x64.zip` (or `win-arm64`) from the [Releases](https://github.com/human-unidentified/woodpile/releases) page.
2. Extract the archive to any folder and run `Woodpile.exe`.

Requirements: Windows 10 or 11, and [Git for Windows](https://git-scm.com/download/win) 2.32 or later in `PATH` (or set the path in **Settings → General**). Woodpile is developed and tested with Git 2.56.

The executable is not code-signed yet. Windows SmartScreen can show a warning on the first start: select **More info → Run anyway**. Each archive has a `.sha256` file; verify the download with `Get-FileHash <zip> -Algorithm SHA256`.

To keep settings next to the program (portable mode), create an empty file `portable.flag` in the folder with `Woodpile.exe`.

## What it does

| Area | Features |
|---|---|
| **History** | Commit graph, branch / remote / tag badges, unpushed markers, `Current branch` / `All branches`, compare two commits, file history |
| **Search** | By message, author, hash and file path (`author:`, `msg:`, `sha:`, `file:`), with a cached path index |
| **Changes** | Stage and unstage by file, hunk or line; discard; commit and amend; stash; submodule changes; select several files for a combined diff |
| **Diff** | Inline and side-by-side, virtualized for large files; combined diff for several files |
| **Branches and remotes** | Create, checkout, rename, delete, merge; fetch, pull, push; tags |
| **Conflicts** | Banner with `Abort` / `Continue`; per-file `Ours` / `Theirs` / open in editor |
| **Worktrees** | Create, open in a tab, lock, prune, delete; agent and task labels; activity status |
| **History editing** | Reword, fixup and drop local commits, with an automatic backup ref and undo |
| **Interface** | Repository tabs with custom names, three layouts, light and dark theme, accent color, font settings, keyboard shortcuts |
| **Diagnostics** | Command log table with copy, log files with masked credentials, repository health checks, Git version check, About |

Not there yet: interactive rebase, blame, syntax highlighting in diff, Git LFS UI.

## Keyboard

| Shortcut | Action |
|---|---|
| `Ctrl+T` / `Ctrl+W` | Open repository / close tab |
| `Ctrl+Tab` | Next tab |
| `Ctrl+F` | Search history |
| `Ctrl+Shift+B` | Switch or create a branch |
| `Ctrl+Enter` | Commit |
| `Ctrl+1` / `2` / `3` | Layout: details at the bottom / on the right / off |
| `Ctrl+B` | Pin or auto-hide the sidebar |
| `F5` | Refresh |

The full list is in **Help → Keyboard shortcuts**. On macOS use `Cmd` instead of `Ctrl`.

## Worktrees and AI agents

Each worktree appears in the sidebar with its branch, the number of changed files and the time of the last activity. A worktree can carry two labels: the **agent** that works in it and the **task**.

An agent can report what it does. The text appears in the Woodpile window at once:

```powershell
Woodpile.exe status "running tests"
```

The command does not open a window. It finds the worktree from the current folder, writes the text to `woodpile.json` in the Git folder of the worktree, and exits with code `0` (code `1` outside a repository).

Add this paragraph to the `AGENTS.md` or `CLAUDE.md` of your project:

> When you work inside a Woodpile worktree, report your current activity with `Woodpile.exe status "<short description>"` when you start a major step and when you finish it. If `Woodpile.exe` is not in `PATH`, use its full path.

## Where data is stored

| | Windows | Linux | macOS |
|---|---|---|---|
| Settings | `%APPDATA%\Woodpile\settings.json` | `~/.config/Woodpile` | `~/Library/Application Support/Woodpile` |
| Logs | `%LOCALAPPDATA%\Woodpile\logs` | `~/.local/state/Woodpile/logs` | `~/Library/Logs/Woodpile` |
| Cache | `%LOCALAPPDATA%\Woodpile\cache` | `~/.cache/Woodpile` | `~/Library/Caches/Woodpile` |

Woodpile writes nothing into your repositories except: backup refs `refs/woodpile/backup/*` before a history edit, `woodpile.json` in the Git folder of a worktree, and a `/.worktrees/` line in `.git/info/exclude` when you create a worktree in the default location.

Woodpile runs your installed `git` for every operation. It has no network code of its own and sends no telemetry.

## Build from source

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download), Git, and for the Native AOT build the Visual Studio Build Tools with the **Desktop development with C++** workload.

```powershell
dotnet build Woodpile.sln                   # warnings are errors
dotnet test Woodpile.sln
dotnet run --project src/Woodpile.App       # debug run
.\build.cmd                                 # Native AOT, win-x64, into .\output
```

### Build on Linux

Native AOT cannot build for another OS. Run the build on Linux, or in WSL on Windows. Ubuntu 22.04 or later is expected.

1. Install the [.NET 10 SDK](https://learn.microsoft.com/dotnet/core/install/linux).
2. Run `sudo apt-get install -y clang zlib1g-dev`. The Microsoft [Native AOT prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/?tabs=linux-ubuntu#prerequisites) list `clang`. Install `zlib1g-dev` too if the linker reports a missing `-lz`.
3. Run `./build-linux.sh`. The result is in `output/linux-x64`. On Windows with WSL, run `build-linux.cmd`.

To run the app, the machine needs `git`, a desktop session (X11 or Wayland), and the Avalonia libraries. On Debian and Ubuntu, run `sudo apt install libx11-6 libice6 libsm6 libfontconfig1` (see the [Avalonia docs](https://docs.avaloniaui.net/docs/deployment/debian-ubuntu)). The .NET [runtime dependencies](https://learn.microsoft.com/dotnet/core/install/linux-ubuntu-decision#dependencies) are also needed.

Every pull request builds a Linux package in CI. To get it, open the **CI** run of the pull request on GitHub and download the `woodpile-linux-x64` artifact. Unzip it, run `tar -xzf woodpile-linux-x64.tar.gz`, and start `./Woodpile`. The author has not tested the Linux build yet.

```text
src/Woodpile.Core/        Git runner, parsers, models, operations, search (no UI)
src/Woodpile.App/         Avalonia application (Woodpile.exe)
tests/Woodpile.Core.Tests/ xUnit tests
docs/                     Release process and notes
```

How Woodpile talks to Git: it starts `git` with an argument list (never a shell string), reads machine-readable output (`-z`, `--porcelain`, custom `--format`) as a stream, and logs every call. There is no `libgit2`.

## Contributing

Changes go through pull requests; see [docs/contributing.md](docs/contributing.md) for the workflow. [AGENTS.md](AGENTS.md) has the code conventions and the build rules (they apply to people too). Release steps are in [docs/release.md](docs/release.md), the version history is in [CHANGELOG.md](CHANGELOG.md).

## License

[MIT](LICENSE)
