# Contributing

`main` is protected: never commit to it or push to it. Every change goes through a pull request.
One task = one branch = one pull request. Keep each pull request small and focused.

## 1. Start a task

```powershell
git switch main
git pull --ff-only
git switch -c fix/changes-empty-state
```

Use branch prefixes `feat/`, `fix/`, `refactor/`, `docs/`, `ci/`, or `chore/`.
Use lower case with words joined by `-`.

## 2. Work, verify, commit

```powershell
dotnet build Woodpile.sln
dotnet test Woodpile.sln
git add -A
git commit -m "fix: show one empty state on a clean Changes screen"
```

Before you push, the build must have no warnings and all tests must pass.
Write commit messages as Conventional Commits in English, imperative mood, at most 72 characters, with no period.
Put the task ID in the commit body: `Task: M11-04`.

## 3. Open a pull request

```powershell
git push -u origin HEAD
gh pr create --fill
gh pr checks --watch
gh pr merge --rebase --auto
```

`main` allows **Rebase and merge** and **Squash and merge**; merge commits are disabled and a linear history is required.
Rebase keeps the branch commits with their messages. Squash creates one commit from the pull request title.
Write the pull request title and every commit message as a Conventional Commit.
Wait for the `build-windows` check to pass; the branch is deleted after merge.
Without `gh`, `git push` prints a link to open the pull request in a browser.

## 4. Return to `main`

```powershell
git switch main
git pull --ff-only
git branch -d fix/changes-empty-state
```

## Parallel agents

Give each agent its own worktree and branch: one worktree = one task = one pull request.
If another pull request changes the same file, update your branch with **Update branch** or rebase it on `origin/main`.
Use `git push --force-with-lease` only on your own branch and only before review starts.

## Urgent fixes

Use the same path: a `fix/…` branch, a pull request, and rebase or squash merge. Do not bypass protection.
