# Releasing

Releases are cut by hand: push a tag, the `Build and Release` workflow does the rest.

## Steps

1. Make sure `main` is green in the `CI` workflow and the working tree is clean.
2. In `CHANGELOG.md`, rename the top `## [Unreleased]` section to `## [X.Y.Z] - YYYY-MM-DD` and adjust it if needed. Add a fresh `## [Unreleased]` section above it for further changes.
3. Commit the changelog and push `main`.
4. Tag the commit: `git tag vX.Y.Z`, then `git push origin vX.Y.Z`. **The tag is the only place you type the version** — no need to edit the csproj. The workflow stamps it into the publish and asset names.
5. The workflow first checks that the tag is newer than every previous tag (older or equal versions fail the build), then builds Native AOT for `win-x64` (`windows-latest`) and `win-arm64` (`windows-11-arm`), packages portable zips `Woodpile-X.Y.Z-<rid>.zip` with `.sha256` checksums, and creates the GitHub release. Release notes come from the top `CHANGELOG.md` section.

`workflow_dispatch` runs the same build without creating a release; those assets are named with the value in `Woodpile.App.csproj` (`0.2.0-dev`), like local builds.

## Versioning

- Semantic versioning: `vMAJOR.MINOR.PATCH`. While the app is young, stay on 0.x: bump MINOR for features, PATCH for fixes.
- The tag defines the version. It is passed to `dotnet publish -p:Version=...`, so assets and the release always match the tag; versions that do not increase are rejected.
- Local and `workflow_dispatch` builds use `0.2.0-dev` from `Woodpile.App.csproj`.
- Never move or delete a published tag or release; cut a new patch release instead.
