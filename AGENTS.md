# AGENTS.md — rules for AI agents

Woodpile is a custom git client written in C# for Windows (then Linux and macOS), a replacement for SourceTree.
Application and executable name: **Woodpile** (`Woodpile.exe`).

Language policy:
- Repository documentation, code comments, identifiers, and commit messages — **English**.
- User-facing UI text — **Russian**.

Project documentation lives in `docs/`.

## Source of truth

Accepted decisions and conventions are captured in this file and in `docs/`.
Do not change accepted architectural decisions on your own. If a decision gets in the way, stop and ask the user before proceeding.

## Workflow

1. Work on one task at a time, strictly in order.
2. Do **only** that task. Nothing "for the future".
3. After the task:
   - `dotnet build Woodpile.sln` with no warnings (`TreatWarningsAsErrors` is enabled);
   - `dotnet test Woodpile.sln` is green;
   - any manual check for the task is performed.
4. One git commit per task, message like `M0-01: Solution and empty window`.
5. If stuck after three attempts, stop and ask the user. Do not work around it by changing the stack or dropping requirements.

## Stack and structure

- .NET 10 LTS, latest C#, Avalonia 12 (Fluent theme), MVVM via CommunityToolkit.Mvvm (source generators), xUnit.
- Publishing: Native AOT, primary target `win-x64`; the same code also builds for `linux-x64` and `osx-arm64`.
- Solution: [Woodpile.sln](Woodpile.sln)

```
src/
  Woodpile.Core/        net10.0, no Avalonia references: Git, Parsing, Model, Graph, Ops, Search, Infra
  Woodpile.App/         Avalonia app (exe: Woodpile.exe): Views, ViewModels, Controls, Themes
tests/
  Woodpile.Core.Tests/  xUnit: parser unit tests and integration tests on a temporary repo
docs/                   project documentation (English)
```

Dependency rule: `App → Core`. `Core` knows nothing about UI.

## Commands

```powershell
dotnet build Woodpile.sln
dotnet test Woodpile.sln
dotnet run --project src/Woodpile.App
dotnet publish src/Woodpile.App -c Release -r win-x64
.\build.cmd          # publish app to .\output
```

## Hard rules

- **The UI thread never waits for git.** Every git call is `async` and takes a `CancellationToken`. No `.Result`, `.Wait()`, `Thread.Sleep`.
- **Native AOT-compatible code only**: no reflection, `dynamic`, `Activator.CreateInstance`, `Type.GetType(string)`. JSON only via source-generated `JsonSerializerContext`. XAML only with compiled bindings (`x:DataType` on every View, `AvaloniaUseCompiledBindingsByDefault`).
- **Git is invoked only through `GitRunner`** (arrives in M1). No other direct `git` process launches.
- **Git arguments are passed as a list** (`ProcessStartInfo.ArgumentList`), never as one concatenated string.
- **Dangerous operations** (`reset --hard`, deleting a branch or worktree, discard, drop) require user confirmation in a dialog.
- **Before rewriting history**, a backup ref `refs/woodpile/backup/<timestamp>` is created.
- Verify library APIs (especially Avalonia) against current documentation.
- **No OS-specific code in `Core`**: no `.exe` in names, no `\\` in paths, no `%APPDATA%`. Platform-specific code goes behind `IPlatformShell` and `AppPaths`.
- Do not add NuGet packages without user approval.
- A build is valid only if `dotnet publish -c Release -r win-x64` succeeds with no trim/AOT warnings.

## Code conventions

- One public type per file. `sealed` by default. `record` for models.
- No static mutable state. Dependencies via constructor; no DI container, object graph is composed in `App.axaml.cs`.
- Comments only where "why" is non-obvious.
- Git invocation:
  - always `-c core.quotepath=false -c color.ui=false`;
  - environment: `GIT_TERMINAL_PROMPT=0`, `LC_ALL=C`; for background reads (status, log) also `GIT_OPTIONAL_LOCKS=0`;
  - stdout/stderr as UTF-8; machine-readable formats (`-z`, `--porcelain`, custom `--format`), never parse "human" output;
  - read stdout as a stream (`IAsyncEnumerable`), not "wait for completion then parse";
  - non-zero exit code → `GitException` with command, code and stderr (except commands where non-zero is a normal answer);
  - every call is logged: arguments, working directory, duration, exit code.
- Threading: one repository has one queue of mutating commands; read commands run in parallel; stale requests are cancelled via `CancellationTokenSource`.
- UI font is the system font (do not set `Segoe UI` explicitly); monospace fallback list: `Cascadia Mono`, `Consolas`, `Menlo`, `DejaVu Sans Mono`.
- Keyboard shortcuts use the platform modifier (Ctrl/Cmd), never hard-coded `Ctrl`.
- Build paths with `Path.Combine`; data folders come from `AppPaths`.

## Tests

- Parsers: a test for every format with a sample git output, including empty output, paths with spaces and Cyrillic, renames.
- Integration: `TempRepo` fixture creates a repository in a temp folder, makes commits through `GitRunner`, removes the folder on `Dispose`.
- UI is not covered by automated tests; every UI task has a manual check.

## Data and paths

- Settings: `%APPDATA%\Woodpile\settings.json`; logs: `%LOCALAPPDATA%\Woodpile\logs`; cache: `%LOCALAPPDATA%\Woodpile\cache\<repo path hash>`.
- Portable mode: a `portable.flag` file next to the exe → everything in a `data` folder next to the exe.
- Linux: `~/.config/Woodpile`, `~/.local/state/Woodpile/logs`, `~/.cache/Woodpile`.
- macOS: `~/Library/Application Support/Woodpile`, `~/Library/Logs/Woodpile`, `~/Library/Caches/Woodpile`.
- Worktrees: path `repo\.worktrees\<branch>` (`/` in branch → `-`), `/.worktrees/` entry in `.git/info/exclude`; labels in `.git/worktrees/<id>/woodpile.json` plus `branch.<name>.description`.
- Reference large repository for measurements: path is provided via the WOODPILE_TEST_REPO environment variable.
