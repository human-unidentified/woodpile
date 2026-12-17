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
- **UI & Customization**: three layouts (`Bottom`, `Right`, `Off`), collapsible/resizable sidebar (`Changes` / `History`, `Branches` / `Remotes` / `Tags` with search filter and flat/tree modes), `System` / `Light` / `Dark` themes, and command progress/error dialogs.

## Roadmap

Planned features and improvements:

- **Worktrees**: create worktrees from templates (with submodule init and file copying), delete worktrees, open in VS Code/terminal, and show worktree `HEAD` markers in the commit graph.
- **Local History Rewrite**: safe editing of local history (`reword`, `squash`, `fixup`, `drop`, and `undo` backed by backup refs).
- **Search & File History**: commit search (`author:`, `file:`, `msg:`, `sha:` prefixes) with a cached path index, plus per-file history.
- **Additional Git Workflows**: stash, blame, cherry-pick, commit amend, toolbar merge, interactive rebase UI, pickaxe search, and Git LFS UI.
- **Productivity & Platform Support**: command palette, repository health checks (`fsmonitor`, `untrackedCache`, `commit-graph`), CLI mode (`woodpile open`), update checks, and Linux/macOS release packages.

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
- [AGENTS.md](AGENTS.md) — repository conventions and rules for AI agents.
- [LICENSE](LICENSE) — MIT License.
