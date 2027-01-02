# Project instructions

## Language

- Repository documentation, code comments, identifiers, commit messages, and user-facing UI text: English.

## Personal data and AI tools

The repository is public. These rules cover files, commit messages, branch names, pull requests and release notes.

- Do not write personal data: a local path of your computer, a user name, an email, an employer, the name of a private repository. Write `<repo>` or a path relative to the repository. In tests and samples, use `example.com` and invented names.
- Do not write which AI tool or model helped, and add no line such as `Co-Authored-By` or `Generated with` for it. If it matters, write "AI assisted".
- The copyright line in `LICENSE` and the author data of git stay as they are. A tool name is fine when it is part of a feature, for example the file name `CLAUDE.md` in the README.

## Build and verify

- `dotnet build Woodpile.sln` — must be warning-free (`TreatWarningsAsErrors` is on). Do not hide warnings with `#pragma` or `NoWarn`. Warnings of MSBuild and the SDK are errors too. Only the codes in `WarningsNotAsErrors` (`Directory.Build.props`) stay warnings: security advisories of packages and retried file copies. If a build shows an advisory, tell the user.
  - The build also checks code style and unused code: usings, locals, assigned values, parameters and private members. `.editorconfig` has the list of rules. `dotnet format whitespace Woodpile.sln` fixes the formatting.
  - Name a parameter `_` (or `_1`, `_2`) if only a delegate or an event needs it.
  - A XAML event handler whose second parameter is not an `EventArgs` type must be `internal`. The analyzer does not see its use in the XAML.
  - XML documentation is not required.
- `dotnet test Woodpile.sln` — must pass. Run it before you push.
- `.\build.cmd` — Native AOT publish for `win-x64` into `output\win-x64\` (no trim/AOT warnings). `.\build.cmd win-arm64` needs the C++ ARM64 build tools.
- `dotnet run --project src/Woodpile.App` — run the app.
- Releases, version bumps, and tags are created by the user only, following `docs/release.md`. Do not tag or publish on your own.

Test commands:

| What | Command | Time |
|---|---|---|
| Fast tests, no `git` started | `dotnet test tests/Woodpile.Tests --filter "Category!=Integration"` | about 10 s (2 s of test run) |
| Tests of one area | `dotnet test tests/Woodpile.Tests --filter "FullyQualifiedName~Woodpile.Tests.Git.Ops.Rewrite"` | 10-20 s |
| Window tests, no screen needed | `dotnet test tests/Woodpile.WindowTests` | about 3 min |
| All tests, before you push | `dotnet test Woodpile.sln` | about 5 min |

When to run `.\build.cmd` (Native AOT, 35-45 s, always a full build):

- Run it once before you push if the pull request changes `src/Woodpile.App/` (`.cs` or `.axaml`), `src/Woodpile.App.ViewModels/`, any `.csproj`, `Directory.Build.props`, package versions, a `JsonSerializerContext`, `Program.cs` or `CliMode.cs`.
- Do not run it if the pull request changes only tests, docs, `tools/`, `.github/`, `src/Woodpile.Platform` or `src/Woodpile.Git`. The analyzers check those projects in `dotnet build`, and CI does the final check.
- Between edits inside a task, run `dotnet build`, not the AOT publish.

## Git workflow

- `main` is protected. Never commit to `main` and never push to it. All changes go through a pull request.
- One task = one branch = one pull request by default. Small related tasks may share one branch and one pull request. Use one commit per task with `Task: <id>` in the body, and merge with Rebase and merge so each task stays one commit on `main`. This gives fewer merge conflicts and a faster flow. Keep a large or risky task in its own pull request.
- For a long task, save progress with local atomic checkpoint commits in the worktree after each completed and verified planned step or sub-task: one logical change per commit, in order, with a Conventional Commit message and `Task: <id>` in the body. Do not push checkpoint commits. Before opening a pull request, keep only atomic commits that belong to the task history, or squash step checkpoints into the planned task commit(s) with a body that lists the changes.
- Start from a fresh `main`:
  `git switch main && git pull --ff-only && git switch -c <type>/<short-name>`.
- Your own working copies for development tasks go under the repository root at `.worktree/<branch-name>` (singular, ignored by `.gitignore`), with `/` in branch names replaced by `-` (for example, `.worktree/fix-example`). Give each task its own branch and worktree. Remove the worktree and the merged branch after the PR is complete. This folder is not the `.worktrees` folder that the Woodpile app creates for its users (see "Data and paths").
- Branch names: `feat/…`, `fix/…`, `refactor/…`, `docs/…`, `ci/…`, `chore/…`. Lower case, words joined with `-`. Example: `fix/progress-sheet-per-tab`.
- Commit messages: Conventional Commits, English, imperative, max 72 characters, no period. Example: `fix: keep Cancel as default in destructive dialogs`. Put the task ID in the body: `Task: M11-04`.
- Push the branch and open a pull request: `git push -u origin HEAD`, then `gh pr create --fill`.
- Merge a pull request only when all CI checks are green: `build-windows`, `build-windows-arm64`, `test-windows` and `build-linux`. If one check is red or still running, do not merge. Merge commits are disabled and `main` requires a linear history, so use **Rebase and merge** or **Squash and merge**. Rebase keeps the branch commits and their descriptions. Squash creates one commit from the pull request title.
- Choose the merge method by the commits:
  - Use rebase when each commit is a separate change that is useful in the history, for example a feature split into steps.
  - Use squash when the pull request has many small or unimportant commits, for example test cleanup or review fixes.
  - Before a squash, write the squash commit body. List the main changes. Give each `fix:` or `feat:` change its own line, so the changelog and `git log --grep` find it.
- Write the pull request title and every commit message as a Conventional Commit.
- Do not force-push a branch after a review started; add commits instead. Do not rewrite `main`. Do not create tags or releases.
- Keep the pull request small: one logical change, no unrelated refactoring or formatting.
- A pull request with a change that the user can see adds one line to `CHANGELOG.md` under `[Unreleased]`.

## Layout

- `src/Woodpile.Platform/` — net10.0 library. It has no git code and no UI: process runner, settings, paths, logging, `IPlatformShell`. It has no project reference. Tests: `--filter "FullyQualifiedName~Woodpile.Tests.Platform"`.
- `src/Woodpile.Git/` — net10.0 library with no UI. It references `Platform`. Folders and their tests (`--filter "FullyQualifiedName~<namespace>"`):
  - `Running/` — `GitRunner`, `GitLocator`, options, results, command log text. Tests: `Woodpile.Tests.Git.Running`.
  - `Model/` — records for commits, refs, changes, blame. Tests: `Woodpile.Tests.Git.Model`.
  - `Parsing/` — read git output and parse it. Tests: `Woodpile.Tests.Git.Parsing`.
  - `Graph/` — commit graph layout. Tests: `Woodpile.Tests.Git.Graph`.
  - `Search/` — path index and search. Tests: `Woodpile.Tests.Git.Search`.
  - `Ops/` — high-level operations, in folders by area: `Branches/`, `Changes/`, `Commits/`, `Diff/`, `Files/`, `Merge/`, `Remote/`, `Repository/`, `Rewrite/`, `Safety/`, `Stash/`, `Submodules/`, `Worktrees/`. Tests: `Woodpile.Tests.Git.Ops`.
  - `Blame/` — blame cache, navigation and targets. Tests: `Woodpile.Tests.Git.Blame`.
- `src/Woodpile.App.ViewModels/` — net10.0 library with no Avalonia reference: view models in folders by area (`Blame/`, `Changes/`, `Commits/`, `Common/`, `Diff/`, `FileHistory/`, `Files/`, `History/`, `MainWindow/`, `Operations/`, `Remote/`, `RepoBrowser/`, `RepoTab/`, `Settings/`, `Sidebar/`), plus `Flows/`, `Dialogs/`, `Syntax/`, `Highlighting/`. It references `Git` and `Platform`. Its namespaces are `Woodpile.App.*`. Tests: `Woodpile.Tests.App`.
- `src/Woodpile.App/` — Avalonia app (exe: `Woodpile.exe`): Views (`Common/`, `CommitWindow/`, `Dialogs/`, `Diff/`, `MainWindow/`, `Panes/`, `RepoBrowser/`), Controls, Themes. It references `App.ViewModels`, `Git` and `Platform`. Tests: `Woodpile.Tests.App`.
- `tests/Woodpile.Tests/` — xUnit tests. Folders: `Platform/`, `Git/<same folder as in Woodpile.Git>`, `App/`, `Fixtures/`. `App/` and `Git/Ops/` have the same area folders as the code. `App/Views/` has the tests of the `Woodpile.App` project.
- `tests/Woodpile.WindowTests/` — xUnit tests that open the real `MainWindow` with `Avalonia.Headless`. A separate project, because the app needs one UI thread and its own process: tests in `Woodpile.Tests` create controls on many threads. Its tests are in folders by area.
- `docs/` — project documentation.
- Put a new file in the folder of its area, not in the project root. The namespace stays the one of the neighbor files and does not include the subfolder.
- Dependency rule: `App` → `App.ViewModels` → `Git` → `Platform`. `Platform` never references `Git`.

## Stack and code conventions

- .NET 10, Avalonia 12 (Fluent theme), CommunityToolkit.Mvvm, xUnit, Native AOT (`win-x64` primary; the same code also builds for `linux-x64` and `osx-arm64`).
- Prefer classic, simple solutions over clever abstractions or extra tooling.
- One public type per file, `sealed` by default, `record` for models. Dependencies via constructor; no DI container. No static mutable state.
- Comments only where "why" is non-obvious.
- AOT-safe code only: no reflection, `dynamic`, `Activator.CreateInstance`, `Type.GetType(string)`. JSON via source-generated `JsonSerializerContext`. XAML compiled bindings (`x:DataType` on every View and every `DataTemplate`).
- Every git call is async and takes a `CancellationToken`. The UI thread never waits for git: no `.Result`, `.Wait()`, `Thread.Sleep`.
- Git is invoked only through `GitRunner` with `ProcessStartInfo.ArgumentList` (never one concatenated string). File paths go after `--`.
- No extra NuGet packages without user approval. Package versions are in `Directory.Packages.props`, not in project files.
- Before you use a library API (especially Avalonia 12), check it in the current documentation. API names in task plans are only hints.
- A `CancellationToken` parameter is always the last parameter of a method. Optional parameters go before it.
- Fill a bound collection in one step. Build a `List<T>` first, then assign a new collection or call a batch add. Do not call `Clear()` and then `Add` in a loop on a collection that the UI shows.
- A binding through `ActiveTab` must give a safe value when no tab is open. An overlay stays hidden and a command stays disabled.

## View models and flows

- A flow is what one user command does: dialogs, questions, saved preferences and git calls. Put a new flow in `Woodpile.App.ViewModels/Flows/`, not in the `MainWindow` code-behind. `PushFlow` is the example.
- A code-behind handler has no logic of its own. It gets the tab and calls the view model inside `RunUiAsync`.
- `Woodpile.App.ViewModels` has no Avalonia reference. Do not add one. Use `IUiDispatcher` for the UI thread and timers, and `IDialogs` for dialogs. `ViewModelDependencyTests` checks this.
- A new dialog of a flow needs a request record in `Woodpile.App.ViewModels/Dialogs/`, a method in `IDialogs` and its code in `Views/Dialogs/AvaloniaDialogs.cs`. A result with several values is a record too.
- A flow runs a git command that changes something through `OperationRunner`: `RunAsync` with the progress sheet, `RunQuietAsync` without it.
- Do not use `ConfigureAwait(false)` in a flow or in `OperationRunner`. Dialogs and bound properties need the UI thread.
- Each new flow has tests with `FakeDialogs`. Cancel changes nothing in git and saves nothing. A confirmed dialog gives the right options and saves the preferences.
- Before you change an old flow in the `MainWindow` code-behind, move it to a flow class in a separate commit.

## Git invocation

- Always `-c core.quotepath=false -c color.ui=false`.
- Environment: `GIT_TERMINAL_PROMPT=0`, `LC_ALL=C`; for background reads (status, log) also `GIT_OPTIONAL_LOCKS=0`.
- Questions of git and ssh (`AskPass`): `SSH_ASKPASS` points to `Woodpile.exe`, and `SSH_ASKPASS_REQUIRE=force`. Never set `GIT_ASKPASS`: it wins over `core.askPass` of the user. When the user has an own `SSH_ASKPASS`, set none of these variables. `WOODPILE_ASKPASS_PIPE` and `WOODPILE_ASKPASS_TOKEN` connect the helper to the open window. `WOODPILE_ASKPASS_COMMAND` names the git command, so one Cancel refuses all its questions. `WOODPILE_ASKPASS_MODE=deny` refuses every question: background reads have it, and any command that runs without a user action must set it. Never log an answer or the token.
- `GitRunner` sets `GIT_LITERAL_PATHSPECS=1`. Git reads every pathspec as a plain path, so `*`, `?` and `[` in a file name are not wildcards. A call that needs globs sets `GIT_LITERAL_PATHSPECS=0` in `AdditionalEnvironment`.
- UTF-8 stdout/stderr; machine-readable formats only (`-z`, `--porcelain`, custom `--format`).
- Read stdout as a stream (`IAsyncEnumerable`), not "wait for completion then parse".
- Non-zero exit code → `GitException` with command, code and stderr (except commands where non-zero is a normal answer).
- Log every call: arguments, working directory, duration, exit code.
- One repository has one queue of mutating commands; read commands run in parallel; cancel stale requests via `CancellationTokenSource`.

## Safety

- A dangerous operation is one that can lose data with no way back: `reset --hard`, discard, delete of a file, branch, tag, stash, worktree or backup, drop of a commit, force push, abort of a merge or rebase.
- Every dangerous operation asks in a dialog first. In that dialog `Cancel` is the default button and has the focus. Enter never confirms a dangerous action.
- An operation that git itself refuses when data is at risk (`git switch` with local changes) needs no dialog.
- Before rewriting history, create a backup ref `refs/woodpile/backup/<timestamp>`.

## UI rules

- Every `CheckBox` and `RadioButton` has its label in `Content`, so a click on the text toggles it. Do not set `Padding="0"` on them.
- Every check box, radio button, combo box and editable text box in a dialog has a tooltip. The tooltip says what the option does and names the git option in brackets. Set it on the row container so it shows over the label too.
- Text that can be longer than its column has `TextTrimming` or the shared fade mask. It never draws over the next column.
- A click on a tree node selects it. The chevron, a double-click, Enter, and the Left and Right keys expand and collapse it.
- A control gets a role class, not `FontSize`, `FontWeight`, `Margin`, `Padding` or a color. `UiStyleGuardTests` checks this.
- A focus frame or outline follows the visible shape of its control and is centered on it: opposite gaps are equal. Rounding the corners is not enough; a shifted frame is a bug. A window test must assert the frame bounds/margins relative to the control or glyph (small DPI tolerance), not only corner radius, thickness or brushes.
- When a shared focus template or margin changes, check every affected control type with different bounds or padding (`Button`, `ToggleButton`, `CheckBox`, `RadioButton`, `Button.swatch`). For visual checks, inspect a zoomed crop at normal and minimum size, not only the full window.
- If no role fits, add it to `Themes/Styles.axaml` and `docs/ui-guidelines.md` first.
- Do not hard-code a remote name.
- Follow the screen rules in `docs/ui-guidelines.md`: contrast, one main button, no raw error text, a name for icon-only buttons.
- Before you change the look, read `docs/ui-guidelines.md`. Before you write or review a view, read `docs/ui-checklist.md`: it lists the UI problems that Woodpile already had.
- Dialogs use the shared helpers in `DialogBase` (`Form`, `AddRow`, `Option`, `SetContext`) and the text roles `body`, `caption` and `heading`.
- No error before the first edit of a field. A scroll bar never lies on content: use `WpScrollBarGutter`.

## Cross-platform

- No OS-specific code in `Git`: no `.exe` in names, no `\\` in paths, no `%APPDATA%`. Platform-specific code goes behind `IPlatformShell` and `AppPaths`.
- Build paths with `Path.Combine`; data folders come from `AppPaths`.
- Keyboard shortcuts use the platform modifier (Ctrl/Cmd), never hard-coded `Ctrl`.
- UI font is the system font (do not set `Segoe UI` explicitly); monospace fallback list: `Cascadia Mono`, `Consolas`, `Menlo`, `DejaVu Sans Mono`.

## Tests

- A test that starts `git` or `Woodpile.exe` has `[Trait("Category", "Integration")]` on its class. `IntegrationTraitTests` checks this. A class that mixes string tests and git tests is split into `<Name>Tests` and `<Name>GitTests`.
- Parsers: a test for every format with a sample git output, including empty output, paths with spaces and Cyrillic, renames.
- Integration: `TempRepo` fixture creates a repository in a temp folder, makes commits through `GitRunner`, removes the folder on `Dispose`.
- A temporary repository that you make by hand sets `core.fsmonitor` to `false` right after `git init`. Each submodule sets it too. Else a global setting leaves a daemon running for days.
- UI design: prefer explicit and predictable behavior, with no extra complexity. Follow Windows 11 and macOS conventions. See `docs/ui-guidelines.md`, "Principle: explicit and predictable".
- Window tests (`tests/Woodpile.WindowTests`) check keys, clicks, focus, scroll position and dialogs. They do not check the look. Add a test there when you fix such a bug. Each test class has `[Collection(HeadlessAppCollection.Name)]` and starts the app with `HeadlessApp.RunAsync`. Wait with `WindowDriver.WaitForAsync`, never with a fixed delay. `portable.flag` in the project keeps the app away from the profile of the user. Do not remove it.
- Pull requests do not attach screenshots. After a view change, check the view yourself with `tools/ui-shot.ps1` on the demo repository (light theme). Keep the images local, outside the repository. If your tool has subagents, a cheaper subagent may review them. Do not commit screenshots, except the README image, which must always combine the light and dark themes. Check the dark theme only when the user explicitly requests it; the README image is the exception. See `docs/contributing.md`.
- Check every UI change at the normal size and at the minimum size, with short and long text. See `docs/ui-guidelines.md`, "Check a change".

## Data and paths

- Settings: `%APPDATA%\Woodpile\settings.json`; logs: `%LOCALAPPDATA%\Woodpile\logs`; cache: `%LOCALAPPDATA%\Woodpile\cache\<repo path hash>`.
- Portable mode: a `portable.flag` file next to the exe → everything in a `data` folder next to the exe.
- Linux: `~/.config/Woodpile`, `~/.local/state/Woodpile/logs`, `~/.cache/Woodpile`.
- macOS: `~/Library/Application Support/Woodpile`, `~/Library/Logs/Woodpile`, `~/Library/Caches/Woodpile`.
- Worktrees that the app creates for its users (product feature, not your development worktree): path `repo\.worktrees\<branch>` (`/` in branch → `-`), `/.worktrees/` entry in `.git/info/exclude`. Labels in `.git/worktrees/<id>/woodpile.json` plus `branch.<name>.description`.
- Reference large repository for measurements: path is provided via the `WOODPILE_TEST_REPO` environment variable.
