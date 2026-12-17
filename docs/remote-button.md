# Remote button (SourceTree-style)

The toolbar has a **Remote** button, like SourceTree's Remote button. It opens the
repository's remote web page in the default browser.

Behavior:
- Reads the URL of the `origin` remote (`git remote get-url origin`).
- If there is no `origin`, the first configured remote is used.
- Supports `http://`, `https://`, `git@host:path` and `ssh://` URLs; SSH/SCP-like URLs
  are converted to `https://host/path`, and a trailing `.git` is removed.
- If no remote exists or the URL is not a web URL (for example a local path),
  the status bar shows a clear message instead of opening a browser.
- The remote URL is never written to logs or settings by this button.

Implementation:
- `src/Woodpile.Core/Ops/RemoteOps.cs` — reads the remote URL and converts it to a web URL.
- `src/Woodpile.App/Views/MainWindow.axaml(.cs)` — toolbar button and opening the URL via the OS shell.
