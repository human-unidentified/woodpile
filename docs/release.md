# Releasing

Releases are cut by hand: push a tag, the `Build and Release` workflow does the rest.

## Steps

1. Create a branch `release/X.Y.Z` from a fresh `main`.
2. In `CHANGELOG.md`, rename `## [Unreleased]` to `## [X.Y.Z] - YYYY-MM-DD` and add a new empty `## [Unreleased]` above it. Under the new title, write a short text for users, 10 to 15 lines, before the first `###`. Name only what a user notices, with no internal details. The release page shows this text and a link to the full list.
3. In `src/Woodpile.App/Woodpile.App.csproj` and in the `Determine version` step of `release.yml`, set the next development version (`X.Y+1.0-dev`). A patch release from `main` can already have the next version, then this step changes nothing.
4. Open a pull request. Wait until all checks are green, then merge it with Rebase and merge.
5. Tag the merge commit on `main`: `git switch main && git pull --ff-only && git tag vX.Y.Z && git push origin vX.Y.Z`.
6. The `Build and Release` workflow runs the tests, checks that the tag is newer than every previous tag and that `CHANGELOG.md` has a `## [X.Y.Z]` section, builds `win-x64` and `win-arm64`, and creates the GitHub release.
7. Open the release page and check: two zip files, two `.sha256` files, the notes match the changelog.

`workflow_dispatch` runs the same build without creating a release; those assets are named with the value from the `Determine version` step in `release.yml`. Local builds take the value from `<Version>` in `src/Woodpile.App/Woodpile.App.csproj`.

## Versioning

- Semantic versioning: `vMAJOR.MINOR.PATCH`. While the app is young, stay on 0.x: bump MINOR for features, PATCH for fixes.
- The tag defines the version. It is passed to `dotnet publish -p:Version=...`, so assets and the release always match the tag; versions that do not increase are rejected.
- Local builds take the development version from `<Version>` in `src/Woodpile.App/Woodpile.App.csproj`. `workflow_dispatch` builds take it from the `Determine version` step in `release.yml`.
- Never move or delete a published tag or release; cut a new patch release instead.
