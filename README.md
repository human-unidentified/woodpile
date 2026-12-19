# Woodpile

Fast, lightweight Git GUI client written in C# (.NET 10, Avalonia 12, Native AOT) — a replacement for SourceTree.
Windows first; Linux and macOS build from the same codebase.

## Overview

Woodpile is designed for speed and simplicity without Electron or heavy wrapper libraries:

- **Native AOT**: compiles to a standalone native binary with fast startup and low memory usage.
- **Direct Git CLI integration**: invokes `git` directly via `ProcessStartInfo.ArgumentList` with streaming stdout parsing (no shell string concatenation, no `libgit2`).
- **Clean architecture**: UI-independent `Woodpile.Core` library separated from the Avalonia desktop frontend (`Woodpile.App`).

## Features

- **Repositories & Tabs**: multiple repository tabs, recent repositories list, live file-system watcher, persisted settings, and portable mode.
- **History & Commit Graph**: streaming commit history with commit graph, branch/remote/tag badges, unpushed commit markers, relative dates, and `Current branch` / `All branches` scope toggle.
- **Commit Details & Diff**: commit message and body, clickable parent commits, changed file list, and virtualized read-only diff view.
- **Working Copy & Partial Staging**: stage/unstage all, discard changes, submodule update, hunk-level stage/discard, line-level partial staging/unstaging, and commit.
- **Branches & Remotes**: create, checkout, rename, delete, and merge branches; fetch, pull, and push; open the remote repository in the browser (`Remote` button).
- **Merge Conflicts**: conflict banner with `Abort` / `Continue` and per-file actions (`VS Code`, `Ours`, `Theirs`, `Resolve`).
- **Worktrees**: sidebar list with dirty counts, branch usage badges, history `wt` markers, agent/task labels, and activity status; open worktrees as grouped tabs; create worktrees with a step-by-step dialog, `.worktrees` exclude entry, submodule init, and VS Code launch; delete, lock/unlock, prune, merge, diff, open in Explorer/VS Code/terminal; CLI `Woodpile.exe status "<text>"` for agents.
- **History Rewrite**: reword, fixup, and drop unpublished local commits with automatic backup refs, undo notification, and a history-edits backup manager.
- **Search & File History**: toolbar search with `author:`, `msg:`, `sha:`, and `file:` prefixes, background commit-body search, cached file path index with git fallback, and a file history panel with commit diff and comparison.
- **Settings, Fonts & Logs**: live settings dialog (git/editor/terminal, auto-fetch, theme and accent, UI and diff font picker with family/weight/size, layouts, repository and worktree defaults), daily logs with 14-day retention and credential masking, crash dialog with log opening, and command log panel.
- **UI & Customization**: three layouts (`Bottom`, `Right`, `Off`), collapsible/resizable sidebar (`Changes` / `History`, `Branches` / `Remotes` / `Tags` with search filter and flat/tree modes), `System` / `Light` / `Dark` themes, and command progress/error dialogs.

## Roadmap

Planned features and improvements:

- **Additional Git Workflows**: stash, blame, cherry-pick, commit amend, toolbar merge, interactive rebase UI, pickaxe search, and Git LFS UI.
- **Productivity & Platform Support**: command palette, repository health checks (`fsmonitor`, `untrackedCache`, `commit-graph`), CLI mode (`woodpile open`), update checks, and Linux/macOS release packages.

## Agent Worktree Status

Inside a Woodpile worktree, agents can report their current activity to the open Woodpile window:

```powershell
Woodpile.exe status "running tests"
```

The command runs without opening a window, finds the worktree from the current folder, writes `status` and `statusAt` to `woodpile.json` in the worktree's Git directory, and exits with code `0`. Outside a Git repository it prints an error to stderr and exits with code `1`.

Add this paragraph to the `CLAUDE.md` or `AGENTS.md` of an agent working in Woodpile worktrees:

> When working inside a Woodpile worktree, report your current activity with `Woodpile.exe status "<short description>"` (for example, `Woodpile.exe status "running tests"`) when you start a major step and when you finish it. The command writes to the worktree's `woodpile.json` and updates the Woodpile UI. If `Woodpile.exe` is not on `PATH`, use its full path.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- `git` available in `PATH`
- For Native AOT publishing on Windows: Visual Studio Build Tools with **Desktop development with C++** (MSVC + Windows SDK)

## Build and Run

```powershell
# Build solution (warnings are treated as errors)
dotnet build Woodpile.sln

# Run unit and integration tests
dotnet test Woodpile.sln

# Run the app in Debug mode
dotnet run --project src/Woodpile.App

# Publish Native AOT (win-x64) to .\output
.\build.cmd
```

Other build scripts and targets:

```powershell
# Debug build to .\output
.\build-debug.cmd

# Native AOT publish for win-arm64
dotnet publish src/Woodpile.App/Woodpile.App.csproj -c Release -r win-arm64 -o output --nologo
```

## Project Structure

```text
Woodpile.sln
src/
  Woodpile.Core/        git runner, parsers, models, graph layout, operations, settings (no UI)
  Woodpile.App/         Avalonia desktop application (Woodpile.exe)
tests/
  Woodpile.Core.Tests/  xUnit unit and integration tests
docs/                   project documentation
.github/workflows/      CI and tag-based Native AOT release workflows
AGENTS.md               rules for AI agents working on the repository
```

## Data and Portable Mode

- **Windows**: `%APPDATA%\Woodpile\settings.json`, `%LOCALAPPDATA%\Woodpile\logs`, `%LOCALAPPDATA%\Woodpile\cache`
- **Linux**: `~/.config/Woodpile`, `~/.local/state/Woodpile/logs`, `~/.cache/Woodpile`
- **macOS**: `~/Library/Application Support/Woodpile`, `~/Library/Logs/Woodpile`, `~/Library/Caches/Woodpile`
- **Portable mode**: create an empty `portable.flag` file next to the executable to store settings, logs, and cache in a local `data/` folder.

## Documentation and License

- [CHANGELOG.md](CHANGELOG.md) — release notes and version history.
- [docs/README.md](docs/README.md) — project documentation index.
- [docs/contributing.md](docs/contributing.md) — how to work through branches and pull requests.
- [AGENTS.md](AGENTS.md) — repository conventions and rules for AI agents.
- [LICENSE](LICENSE) — MIT License.
