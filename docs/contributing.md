# Contributing

`main` is protected: never commit to it or push to it. Every change goes through a pull request.
One task = one branch = one pull request by default. Keep each pull request small and focused. Small related tasks may share one branch and one pull request. Use one commit per task with `Task: <id>` in the body, and merge with Rebase and merge so each task stays one commit on `main`. This gives fewer merge conflicts and a faster flow. Keep a large or risky task in its own pull request.

## 1. Start a task

```powershell
git switch main
git pull --ff-only
git switch -c fix/changes-empty-state
```

Use branch prefixes `feat/`, `fix/`, `refactor/`, `docs/`, `ci/`, or `chore/`.
Use lower case with words joined by `-`.

## 2. Work, verify, commit

While you work, use the fast loop. It builds the solution and runs the tests that do not start `git`:

```powershell
dotnet build Woodpile.sln
dotnet test tests/Woodpile.Tests --filter "Category!=Integration"
```

One settings folder has one window: a start (`dotnet run --project src/Woodpile.App`, or the exe in the build folder) without `portable.flag` brings the already running copy for the same settings folder to the front and opens a folder argument there, instead of a second window. To run a separate copy beside it, start a portable copy (an empty `portable.flag` next to the exe).

After a change of a view, also run the window tests. They open the real main window with no screen and take minutes, not seconds: on a 20-thread development machine 368 tests took about 6 minutes 22 seconds (measured 2026-12-29; your time depends on CPU and load):

```powershell
dotnet test tests/Woodpile.WindowTests
```

For a faster local run, `tools/test-window-shards.ps1` builds the window tests (unless `-NoBuild` is given), copies the output into temporary portable folders with their own `data` profiles, splits the test classes into 4 shards and runs them in parallel with `dotnet vstest`. It checks that every shard exited cleanly, that all discovered tests ran exactly once and that the union of the results equals the full list, then removes the temporary copies, including after a failure. It reports each shard's own completion time and the phases separately. It is a local helper only. On the same machine a run with `-NoBuild` took 138.4 s of total wall time (measured 2026-12-29; shards took 92.8, 135.6, 109.7 and 113.7 s). That total includes test discovery, copying the outputs, the parallel shards and result verification; the default run also includes the build. Your time depends on CPU and load.

CI splits the Windows tests by class: 4 jobs for the unit tests and 2 jobs for the window tests (`.github/workflows/windows-tests.yml`). Each job runs `tools/test-shard.ps1`. Then `tools/check-test-shards.ps1` checks that every test ran in exactly one job. A new test class needs no change there. To run one part on your computer: `tools/test-shard.ps1 -Project Woodpile.Tests -Shard 1 -Shards 4`.

To test one area, filter by namespace, for example `--filter "FullyQualifiedName~Woodpile.Tests.Git.Ops.Rewrite"`. Before you push, run all tests and commit:

```powershell
dotnet test Woodpile.sln
git add -A
git commit -m "fix: show one empty state on a clean Changes screen"
```

The full solution run takes several minutes and can exceed a 10-minute local tool limit. In that case run the two test projects in separate commands: `dotnet test tests/Woodpile.Tests` and `dotnet test tests/Woodpile.WindowTests`.

Before you push, the build must have no warnings and all tests must pass. Run `.\build.cmd` once if the change touches the App, a project file or a package version (see `AGENTS.md`).
Write commit messages as Conventional Commits in English, imperative mood, at most 72 characters, with no period.
Put the task ID in the commit body: `Task: M11-04`.

## 3. Open a pull request

```powershell
git push -u origin HEAD
gh pr create --fill
gh pr checks --watch
gh pr merge --rebase
```

`main` allows **Rebase and merge** and **Squash and merge**; merge commits are disabled and a linear history is required.
Rebase keeps the branch commits with their messages. Squash creates one commit from the pull request title.

Choose the merge method by the commits:

- **Rebase:** each commit is a separate change that is useful in the history. Example: a feature split into steps.
- **Squash:** the pull request has many small or unimportant commits. Examples: test cleanup, review fixes.

Before a squash, write the commit body. List the main changes. Give each `fix:` or `feat:` change its own line, so the changelog and `git log --grep` find it:

```powershell
gh pr merge --squash --subject "test: clean up the test suite" --body-file squash-body.md
```
Write the pull request title and every commit message as a Conventional Commit.
Merge only when all checks pass: `build-windows`, `build-windows-arm64`, `test-windows` and `build-linux`. Do not use `--auto`: it merges when only the required checks pass. The branch is deleted after merge.
Without `gh`, `git push` prints a link to open the pull request in a browser.

## 4. Return to `main`

```powershell
git switch main
git pull --ff-only
git branch -d fix/changes-empty-state
```

## UI check

Pull requests do not attach screenshots. After a view change, check the view yourself with `tools/ui-shot.ps1` on the demo repository (light theme). Keep the images local, outside the repository. If your tool has subagents, a cheaper subagent may review them. Do not commit screenshots, except the README image, which must always combine the light and dark themes. Check the dark theme only when the user explicitly requests it; the README image is the exception.
Use the demo repository and a neutral path such as `D:\Sources\harbor-notes`, not a user profile folder, so the images are safe to use in the README.
`tools/ui-shot.ps1` runs a temporary portable copy of the app; `%APPDATA%\Woodpile` is not read or changed.

1. Build the app:

   ```powershell
   dotnet build Woodpile.sln
   ```

2. Create the demo repository:

   ```powershell
   sh tools/make-demo.sh D:/Sources/harbor-notes
   ```

   Run this in Git Bash or another shell with `sh`. If `sh` is not on `PATH`, use `& "C:\Program Files\Git\bin\sh.exe" tools/make-demo.sh D:/Sources/harbor-notes`.

3. Start the app with the light theme and save its PID:

   ```powershell
   $uiPid = .\tools\ui-shot.ps1 start -Repo D:\Sources\harbor-notes -Theme Light
   ```

4. Take a screenshot to read click coordinates, run actions, capture the screenshot, and stop the app:

   ```powershell
   .\tools\ui-shot.ps1 list -ProcessId $uiPid
   .\tools\ui-shot.ps1 shot D:\Sources\woodpile-before.png -ProcessId $uiPid
   .\tools\ui-shot.ps1 click 640 400 -ProcessId $uiPid
   .\tools\ui-shot.ps1 key 116 -ProcessId $uiPid
   .\tools\ui-shot.ps1 shot D:\Sources\woodpile-light.png -ProcessId $uiPid
   .\tools\ui-shot.ps1 stop -ProcessId $uiPid
   ```

   Click coordinates are pixels of the window screenshot. If the point is outside the target window (for example, a small tooltip is on top), `click` returns an error and sends no click.
   By default `shot`, `click` and `key` use the top window of the process. An open tooltip or dialog hides the main window. To pick another window, add `-Main` (the main window) or `-Title <text>` (the first window with that text in its title). Run `list` to see the titles. Example:

   ```powershell
   .\tools\ui-shot.ps1 shot D:\Sources\woodpile-main.png -ProcessId $uiPid -Main
   .\tools\ui-shot.ps1 shot D:\Sources\woodpile-dialog.png -ProcessId $uiPid -Title Settings
   ```

   Windows of the app that are not dialogs have their own titles. For the `Browse files` window use `-Title "Browse:"`.

   To test a window size, use `resize W H`. It sets the outer window size in screen pixels (DIP times the display scale, for example 1.5 at 150 %). It does not use the mouse, does not move the window and does not change the focus. Windows clamps the size to the window minimum, so `resize 1 1` gives the minimum size. `list` prints the size of each window. Example: a minimum, a narrow and a wide shot of a dialog.

   ```powershell
   .\tools\ui-shot.ps1 resize 1 1 -ProcessId $uiPid -Title Settings
   .\tools\ui-shot.ps1 list -ProcessId $uiPid
   .\tools\ui-shot.ps1 shot D:\Sources\settings-min.png -ProcessId $uiPid -Title Settings
   .\tools\ui-shot.ps1 resize 900 700 -ProcessId $uiPid -Title Settings
   .\tools\ui-shot.ps1 shot D:\Sources\settings-narrow.png -ProcessId $uiPid -Title Settings
   .\tools\ui-shot.ps1 resize 2000 1200 -ProcessId $uiPid -Title Settings
   .\tools\ui-shot.ps1 shot D:\Sources\settings-wide.png -ProcessId $uiPid -Title Settings
   ```

   `start` copies the app into `%TEMP%\woodpile-ui-shot` and deletes that folder first. Two agents at the same time need two folders. Pass `-RunDir <folder>` or set `WOODPILE_UI_SHOT_DIR`. `start` prints the folder it uses.

   Wait 6-7 seconds after `start` before the first click. After toggling `All branches`, wait 5 seconds before the next click. Coordinates depend on display scaling.

5. Repeat with `-Theme Dark` only when the user explicitly requests it.

## Parallel agents

Give each agent its own worktree and branch: one worktree = one branch = one pull request (one task, or a few small related tasks). Put agent worktrees in `.worktree/<branch-name>` (see `AGENTS.md`, "Git workflow").
If another pull request changes the same file, update your branch with **Update branch** or rebase it on `origin/main`.
Use `git push --force-with-lease` only on your own branch and only before review starts.

## Urgent fixes

Use the same path: a `fix/…` branch, a pull request, and rebase or squash merge. Do not bypass protection.

## Build on Linux

The Linux build passed a smoke test on Ubuntu 26.04.1 LTS with Wayland at 166% scaling. Use it at your own risk.

Native AOT cannot build for another OS. Run `./build-linux.sh` on Linux, or `build-linux.cmd` on Windows with WSL. The result is in `output/linux-x64`. Every pull request also builds a Linux package in CI.

Setup, runtime packages and known limits: [linux/README.md](linux/README.md).

## Source folders

```text
src/Woodpile.Platform/    Processes, settings, logging, OS shell (no git, no UI)
src/Woodpile.Git/         Git runner, parsers, models, operations, search (no UI)
src/Woodpile.App.ViewModels/ View models and command flows (no Avalonia)
src/Woodpile.App/         Avalonia application (Woodpile.exe)
tests/Woodpile.Tests/     xUnit tests
tests/Woodpile.WindowTests/ Tests of the main window, no screen needed
docs/                     Release process and notes
```

## How Woodpile talks to Git

Woodpile starts `git` with an argument list (never a shell string), reads machine-readable output (`-z`, `--porcelain`, custom `--format`) as a stream, and logs every call. There is no `libgit2`.
