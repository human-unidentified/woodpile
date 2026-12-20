# Project instructions

## Language

- Repository documentation, code comments, identifiers, commit messages, and user-facing UI text: English.

## Build and verify

- `dotnet build Woodpile.sln` — must be warning-free (`TreatWarningsAsErrors` is on).
- `dotnet test Woodpile.sln` — must pass.
- `.\build.cmd` — Native AOT publish for `win-x64` into `output\` (no trim/AOT warnings).
- `dotnet run --project src/Woodpile.App` — run the app.
- Releases, version bumps, and tags are created by the user only, following `docs/release.md`. Do not tag or publish on your own.

## Git workflow

- `main` is protected. Never commit to `main` and never push to it. All changes go through a pull request.
- One task = one branch = one pull request. Start from a fresh `main`:
  `git switch main && git pull --ff-only && git switch -c <type>/<short-name>`.
- Branch names: `feat/…`, `fix/…`, `refactor/…`, `docs/…`, `ci/…`, `chore/…`. Lower case, words joined with `-`. Example: `fix/progress-sheet-per-tab`.
- Commit messages: Conventional Commits, English, imperative, max 72 characters, no period. Example: `fix: keep Cancel as default in destructive dialogs`. Put the task ID in the body: `Task: M11-04`.
- Before you push: `dotnet build Woodpile.sln` (no warnings) and `dotnet test Woodpile.sln` (green).
- Push the branch and open a pull request: `git push -u origin HEAD`, then `gh pr create --fill`.
- After the `build-windows` check is green, a pull request is merged with **Rebase and merge** or **Squash and merge**. Merge commits are disabled and `main` requires a linear history. Rebase keeps the branch commits and their descriptions; squash creates one commit from the pull request title. Write the pull request title and every commit message as a Conventional Commit.
- Do not force-push a branch after a review started; add commits instead. Do not rewrite `main`. Do not create tags or releases.
- Keep the pull request small: one logical change, no unrelated refactoring or formatting.

## Layout

- `src/Woodpile.Core/` — net10.0 library with no UI or OS-specific code: git, parsers, models, graph, operations, search, infra.
- `src/Woodpile.App/` — Avalonia app (exe: `Woodpile.exe`): Views, ViewModels, Controls, Themes.
- `tests/Woodpile.Core.Tests/` — xUnit tests.
- `docs/` — project documentation.
- Dependency rule: `App` → `Core`.

## Stack and code conventions

- .NET 10, Avalonia 12 (Fluent theme), CommunityToolkit.Mvvm, xUnit, Native AOT (`win-x64` primary; the same code also builds for `linux-x64` and `osx-arm64`).
- Prefer classic, simple solutions over clever abstractions or extra tooling.
- One public type per file, `sealed` by default, `record` for models. Dependencies via constructor; no DI container. No static mutable state.
- Comments only where "why" is non-obvious.
- AOT-safe code only: no reflection, `dynamic`, `Activator.CreateInstance`, `Type.GetType(string)`. JSON via source-generated `JsonSerializerContext`. XAML compiled bindings (`x:DataType` on every View).
- Every git call is async and takes a `CancellationToken`. The UI thread never waits for git: no `.Result`, `.Wait()`, `Thread.Sleep`.
- Git is invoked only through `GitRunner` with `ProcessStartInfo.ArgumentList` (never one concatenated string).
- No extra NuGet packages without user approval.

## Git invocation

- Always `-c core.quotepath=false -c color.ui=false`.
- Environment: `GIT_TERMINAL_PROMPT=0`, `LC_ALL=C`; for background reads (status, log) also `GIT_OPTIONAL_LOCKS=0`.
- UTF-8 stdout/stderr; machine-readable formats only (`-z`, `--porcelain`, custom `--format`).
- Read stdout as a stream (`IAsyncEnumerable`), not "wait for completion then parse".
- Non-zero exit code → `GitException` with command, code and stderr (except commands where non-zero is a normal answer).
- Log every call: arguments, working directory, duration, exit code.
- One repository has one queue of mutating commands; read commands run in parallel; cancel stale requests via `CancellationTokenSource`.

## Safety

- Dangerous operations (`reset --hard`, discard, deleting a branch or worktree, drop) require user confirmation in a dialog.
- Before rewriting history, create a backup ref `refs/woodpile/backup/<timestamp>`.

## Cross-platform

- No OS-specific code in `Core`: no `.exe` in names, no `\\` in paths, no `%APPDATA%`. Platform-specific code goes behind `IPlatformShell` and `AppPaths`.
- Build paths with `Path.Combine`; data folders come from `AppPaths`.
- Keyboard shortcuts use the platform modifier (Ctrl/Cmd), never hard-coded `Ctrl`.
- UI font is the system font (do not set `Segoe UI` explicitly); monospace fallback list: `Cascadia Mono`, `Consolas`, `Menlo`, `DejaVu Sans Mono`.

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
- Reference large repository for measurements: path is provided via the `WOODPILE_TEST_REPO` environment variable.
