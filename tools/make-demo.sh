#!/bin/sh
# Builds a small demo repository for README screenshots. Argument: target folder.
set -e
R="$1"
rm -rf "$R" "$R-remote.git"
mkdir -p "$R"
cd "$R"
export GIT_AUTHOR_NAME="Dana Reed" GIT_AUTHOR_EMAIL="dana@example.com"
export GIT_COMMITTER_NAME="Dana Reed" GIT_COMMITTER_EMAIL="dana@example.com"
git init -q -b main
git config user.name "Dana Reed"
git config user.email "dana@example.com"
git config commit.gpgsign false
# A global core.fsmonitor=true would leave a daemon running for the demo repository and each worktree.
git config core.fsmonitor false
D=0
c() { # message, author
  D=$((D+1))
  export GIT_AUTHOR_DATE="2026-12-$(printf %02d $((1 + D / 3)))T$((10 + (D % 3) * 3)):1$((D % 6)):00"
  export GIT_COMMITTER_DATE="$GIT_AUTHOR_DATE"
  if [ -n "$2" ]; then export GIT_AUTHOR_NAME="$2"; else export GIT_AUTHOR_NAME="Dana Reed"; fi
  git add -A
  git commit -q -m "$1"
}
mkdir -p src/notes src/sync docs tests
printf '# Harbor Notes\n\nA small note taking tool.\n' > README.md
printf 'namespace Harbor.Notes;\n\npublic sealed record Note(string Id, string Title, string Body);\n' > src/notes/Note.cs
# A small picture for the image diff.
base64 -d > docs/logo.png <<'EOF'
iVBORw0KGgoAAAANSUhEUgAAAGAAAABgCAYAAADimHc4AAAABHNCSVQICAgIfAhkiAAAAPBJREFU
eJzt2UsOAUEUQFHEekhYHwPWR8KGmJv51fU5ZwFdlb55SXfeZAIAAAAAAPy66bMPWGxWl9dc5Tud
98en3uHsdVfhEQLEBIgJEBMgJkBMgJgAMQFiAsQEiM1HH3jaHUYfeZfldj30PBMQEyAmQEyAmAAx
AWICxIb/B4z+zv50JiAmQEyAmAAxAWICxASI2QfcsA/4MwLEBIgJEBMgJkBMgJh9QMwExASICRAT
ICZATICYALGf2wd823+GCYgJEBMgJkBMgJgAMQFi9gExExATICZATICYADEBYgLEBIgJEBMgJgAA
AAAAAMCbXQFEJxAsQxupEQAAAABJRU5ErkJggg==
EOF
c "chore: create project skeleton"
printf 'namespace Harbor.Notes;\n\npublic sealed class NoteStore\n{\n    private readonly Dictionary<string, Note> _notes = new();\n\n    public void Save(Note note) => _notes[note.Id] = note;\n\n    public Note? Find(string id) => _notes.GetValueOrDefault(id);\n}\n' > src/notes/NoteStore.cs
c "feat: add in-memory note store"
printf 'namespace Harbor.Notes.Tests;\n\npublic class NoteStoreTests\n{\n    [Fact]\n    public void Save_then_find_returns_note() { }\n}\n' > tests/NoteStoreTests.cs
c "test: cover save and find" "Milan Ortega"
git tag v0.1.0
git switch -q -c feat/markdown-export
printf 'namespace Harbor.Notes;\n\npublic static class MarkdownExport\n{\n    public static string Render(Note note) => $"# {note.Title}\\n\\n{note.Body}\\n";\n}\n' > src/notes/MarkdownExport.cs
c "feat: export a note as Markdown" "Milan Ortega"
printf '## Export\n\nRun `harbor export <id>` to write a note as Markdown.\n' > docs/export.md
c "docs: describe Markdown export" "Milan Ortega"
git switch -q main
printf 'namespace Harbor.Notes;\n\npublic sealed class NoteStore\n{\n    private readonly Dictionary<string, Note> _notes = new(StringComparer.Ordinal);\n\n    public void Save(Note note) => _notes[note.Id] = note;\n\n    public Note? Find(string id) => _notes.GetValueOrDefault(id);\n\n    public bool Remove(string id) => _notes.Remove(id);\n}\n' > src/notes/NoteStore.cs
c "feat: remove a note by id"
printf '# Harbor Notes\n\nA small note taking tool.\n\n## Build\n\n    dotnet build\n' > README.md
c "docs: add build instructions"
D=$((D+1)); export GIT_AUTHOR_DATE="2026-12-$(printf %02d $((1 + D / 3)))T$((10 + (D % 3) * 3)):15:00"; export GIT_COMMITTER_DATE="$GIT_AUTHOR_DATE" GIT_AUTHOR_NAME="Dana Reed"
git merge -q --no-ff feat/markdown-export -m "Merge branch 'feat/markdown-export'"
git switch -q -c feat/sync-engine
printf 'namespace Harbor.Sync;\n\npublic interface ISyncTarget\n{\n    Task PushAsync(string id, string body, CancellationToken cancellationToken);\n}\n' > src/sync/ISyncTarget.cs
c "feat: define sync target contract" "Ines Kovac"
printf 'namespace Harbor.Sync;\n\npublic sealed class SyncQueue\n{\n    private readonly Queue<string> _pending = new();\n\n    public void Enqueue(string id) => _pending.Enqueue(id);\n\n    public int Count => _pending.Count;\n}\n' > src/sync/SyncQueue.cs
c "feat: queue notes that wait for sync" "Ines Kovac"
git switch -q main
git switch -q -c fix/empty-title
printf 'namespace Harbor.Notes;\n\npublic sealed record Note(string Id, string Title, string Body)\n{\n    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "(untitled)" : Title;\n}\n' > src/notes/Note.cs
c "fix: show a placeholder for an empty title"
git switch -q main
D=$((D+1)); export GIT_AUTHOR_DATE="2026-12-$(printf %02d $((1 + D / 3)))T$((10 + (D % 3) * 3)):15:00"; export GIT_COMMITTER_DATE="$GIT_AUTHOR_DATE" GIT_AUTHOR_NAME="Dana Reed"
git merge -q --no-ff fix/empty-title -m "Merge branch 'fix/empty-title'"
printf 'namespace Harbor.Notes;\n\npublic static class NoteSearch\n{\n    public static IEnumerable<Note> ByTitle(IEnumerable<Note> notes, string text) =>\n        notes.Where(n => n.Title.Contains(text, StringComparison.OrdinalIgnoreCase));\n}\n' > src/notes/NoteSearch.cs
c "feat: search notes by title"
printf 'namespace Harbor.Notes.Tests;\n\npublic class NoteSearchTests\n{\n    [Fact]\n    public void Search_ignores_case() { }\n}\n' > tests/NoteSearchTests.cs
c "test: cover title search" "Milan Ortega"
git tag v0.2.0
printf '# Changelog\n\n## 0.2.0\n\n- Markdown export\n- Title search\n' > CHANGELOG.md
c "docs: start a changelog"
git clone -q --bare . "$R-remote.git"
git remote add origin "$R-remote.git"
git fetch -q origin
git branch -q --set-upstream-to=origin/main main
git branch -q --set-upstream-to=origin/feat/sync-engine feat/sync-engine
printf 'namespace Harbor.Notes;\n\npublic static class NoteSearch\n{\n    public static IEnumerable<Note> ByTitle(IEnumerable<Note> notes, string text) =>\n        notes.Where(n => n.Title.Contains(text, StringComparison.OrdinalIgnoreCase));\n\n    public static IEnumerable<Note> ByBody(IEnumerable<Note> notes, string text) =>\n        notes.Where(n => n.Body.Contains(text, StringComparison.OrdinalIgnoreCase));\n}\n' > src/notes/NoteSearch.cs
c "feat: search notes by body text"
# working copy changes
base64 -d > docs/logo.png <<'EOF'
iVBORw0KGgoAAAANSUhEUgAAAKAAAABgCAYAAACaJ3mZAAAABHNCSVQICAgIfAhkiAAAATBJREFU
eJzt3LFNA0EQQNEzcgMOoB3cDESUQwTNmHYgoARIgQwt2q/l3ivAt7K+RqfV6LYNAAAAAAAAAAAA
WN1h9Aeu7y4ff3OUNb09n4f/wz27qg/AvgmQlABJCZCUAEkJkJQASQmQlABJCZCUAEkdZz/w9el2
9iN/5eb+pT7CrpiApARISoCkpr8D8t37w7b0PuXpcWyn1AQkJUBSAiQ1/R3QPRtfmYCkBEhKgKQE
SEqApARISoCk7AP+4J5yLhOQlABJCZCUAEkJkJQASQmQlH1AUiYgKQGSEiApAZISICkBkhIgqX+3
D+iecS0mICkBkhIgKd8HjI1+X291JiApAZISICn7gKRMQFICJCVAUgIkJUBSAiQlQFICJCVAUgIk
JUAAAAAAAAAAAAAAhnwCogEU7VifuuIAAAAASUVORK5CYII=
EOF
printf 'namespace Harbor.Notes;\n\npublic sealed class NoteStore\n{\n    private readonly Dictionary<string, Note> _notes = new(StringComparer.Ordinal);\n\n    public int Count => _notes.Count;\n\n    public void Save(Note note)\n    {\n        ArgumentNullException.ThrowIfNull(note);\n        _notes[note.Id] = note;\n    }\n\n    public Note? Find(string id) => _notes.GetValueOrDefault(id);\n\n    public bool Remove(string id) => _notes.Remove(id);\n}\n' > src/notes/NoteStore.cs
printf '## Search\n\nUse `harbor find <text>` to search titles and bodies.\n' > docs/search.md
printf '# Changelog\n\n## Unreleased\n\n- Body search\n\n## 0.2.0\n\n- Markdown export\n- Title search\n' > CHANGELOG.md
git add CHANGELOG.md
git log --oneline --graph --all | head -30
git status --short
# a stash
printf '# Harbor Notes\n\n[build badge]\n\nA small note taking tool.\n' > README.md
git stash push -q -m "wip: readme badges" README.md
# two worktrees with work in progress
echo "/.worktrees/" >> .git/info/exclude
git worktree add -q .worktrees/feat-sync-engine feat/sync-engine
git worktree add -q -b feat/tag-filter .worktrees/feat-tag-filter main
printf 'namespace Harbor.Sync;\n\npublic sealed class RetryPolicy\n{\n    public int MaxAttempts { get; init; } = 3;\n}\n' > .worktrees/feat-sync-engine/src/sync/RetryPolicy.cs
printf '\n// TODO: drain the queue in batches\n' >> .worktrees/feat-sync-engine/src/sync/SyncQueue.cs
printf 'namespace Harbor.Notes;\n\npublic static class TagFilter\n{\n}\n' > .worktrees/feat-tag-filter/src/notes/TagFilter.cs
git worktree list
