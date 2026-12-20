# Changelog

## [Unreleased]

### Fixed
- Ask for confirmation before a force push or aborting a merge or rebase, and keep Cancel as the default button in dangerous dialogs.
- Keep the progress sheet and workspace overlays hidden when no repository tab is open.
- Keep expanded sidebar lists visible with at least four rows and scroll the whole sidebar when sections do not fit.
- Fix the layout exception when switching sidebar modes and keep the Auto-hide sidebar opening on left-edge hover.
- Keep child commits above their parents in history even when another ref points at an older ancestor.
- Hide stash and backup-ref commits from `All branches` history while keeping the current detached HEAD commit visible.
- In `Current branch`, show only `HEAD` and its upstream, then select and scroll to the `HEAD` commit.

## [0.1.1] - 2026-12-18

### Added
- Working Copy screen with staged/unstaged lists, working tree diffs, discard for files and hunks, hunk and line-level staging, commit/amend with subject counter, and submodule change details/update.
- Branch management and remote workflows: create/checkout/rename/delete/merge, SourceTree-style fetch/pull/push dialogs, conflict banner with `Abort`/`Continue` and per-file resolution actions, and branch/commit context menus.
- Worktrees: sidebar list with dirty counts, branch usage badges and history markers; open worktrees as grouped tabs; creation dialog with `.worktrees` exclude entry, submodule initialization and VS Code launch; agent/task labels in `woodpile.json` with branch descriptions; activity status; delete/lock/unlock/prune; merge/diff/open in Explorer, VS Code and terminal.
- CLI mode `Woodpile.exe status "<text>"` for agents working in worktrees, plus README instructions for `CLAUDE.md`/`AGENTS.md`.
- Critical error logging to `logs/critical.log` for unhandled exceptions.
- File-system watcher updates for working tree and ref changes; window placement, per-layout panel sizes, sidebar expander/scroll state, and nested settings persistence.

### Fixed
- Worktree paths are normalized so Explorer opens the correct folder and deleting a worktree closes its tab safely.
- Progress dialog sizing and commit context menu pointer placement.
- Sidebar section counters count only real refs, and panel sizes are preserved independently per layout mode.

## [0.0.1] - 2026-12-17

Initial release.

### Added
- Repository tabs, recent repositories and persisted settings (including portable mode).
- Streaming history list with commit graph, branch/remote/tag badges, unpushed markers and relative dates.
- Commit details with body, clickable parents, file list and read-only virtualized diff view.
- Branch create/checkout/rename/delete, merge, fetch/pull/push and conflict banner with resolution actions.
- Remote toolbar button, three layouts, draggable splitters/columns, sidebar sections/filter/tree/modes and System/Light/Dark theme.
- Command progress log dialogs with cancel and error dialogs.
- GitHub CI and tag-based release workflow: Native AOT win-x64 and win-arm64, portable zip with SHA-256 checksum.
