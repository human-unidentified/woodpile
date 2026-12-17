# Woodpile

Git client written in C# (.NET 10, Avalonia, Native AOT) — a replacement for SourceTree.
Windows first; Linux and macOS build from the same code.

## Structure

```
Woodpile.sln
src/
  Woodpile.Core/        git, parsers, models, operations (no UI)
  Woodpile.App/         Avalonia application
tests/
  Woodpile.Core.Tests/  xUnit tests
docs/                   project documentation
AGENTS.md               rules for AI agents working on the repository
```

## Build and run

```powershell
dotnet build Woodpile.sln
dotnet test Woodpile.sln
dotnet run --project src/Woodpile.App
.\build.cmd          # publish app to .\output
```

## Documentation

- [docs/README.md](docs/README.md) — project documentation.
- [AGENTS.md](AGENTS.md) — rules for AI agents.
