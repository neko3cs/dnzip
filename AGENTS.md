# Agent Guidelines - DnZip

This document captures the current project-specific guidance for AI agents working on DnZip.

DnZip is a .NET CLI tool for creating ZIP archives with optional encryption, recursive directory support, multiple input paths, and optional omission of directory entries.

## Development commands

When building, testing, or packaging DnZip, AI agents must use the corresponding Makefile target from the repository root. Run `make` for the full target list.

- `make build` restores dependencies and builds DnZip in Release.
- `make test` runs all xUnit tests in Release.
- `make pack` creates the Release NuGet tool package in `artifacts/packages/`.
- `make check` runs `format-check`, `build`, `test`, and `pack` in order.
- `make format` formats the solution.
- `make coverage` collects coverage under `artifacts/coverage/`. Run `make coverage-report` after collection if ReportGenerator is available.
- `make mutation-test` requires Stryker.NET and enforces the 80% mutation score threshold.

The Makefile uses `src/DnZip.Tests/` as the working directory for test-related recipes.

### Run

```bash
dotnet run --project src/DnZip/DnZip.csproj -- <archiveFilePath> <sourcePath> [sourcePath...] [options]
```

Supported options map to `DnZipCommand.Compress` parameters:

- `-r`, `--recurse`: include subdirectories recursively
- `-e`, `--encrypt`: encrypt the archive and prompt for a password
- `-D`, `--no-dir-entries`: do not create directory entries, similar to `zip -D`

Example:

```bash
dotnet run --project src/DnZip/DnZip.csproj -- output.zip ./data ./assets --recurse
```

## Current code structure

- `src/DnZip/Program.cs`: composition root only; registers encoding and starts `ConsoleAppFramework`
- `src/DnZip/DnZipCommand.cs`: CLI command logic, validation, exit-code behavior, password confirmation, and source path resolution
- `src/DnZip/ArchiveSource.cs`: resolved archive input with its final entry path
- `src/DnZip/ZipArchiveService.cs`: ZIP archive creation and recursive entry writing
- `src/DnZip/IPasswordPrompt.cs`: abstraction for password input
- `src/DnZip/SharpromptPasswordPrompt.cs`: production implementation using `Sharprompt`
- `src/DnZip/IArchiveService.cs`: abstraction for archive creation

### Test structure

Keep a strict **one file, one class** rule.

Examples:

- `src/DnZip.Tests/DnZipCommandTests.cs`
- `src/DnZip.Tests/ZipArchiveServiceTests.cs`
- `src/DnZip.Tests/FakePasswordPrompt.cs`
- `src/DnZip.Tests/FakeArchiveService.cs`
- `src/DnZip.Tests/TestWorkspace.cs`

Do not re-introduce a single large test file that mixes unrelated test classes or helper classes.

`Program` is intentionally thin and should generally not need direct tests.

## Code style and conventions

### General

- Target framework: `.NET 10`
- Indentation: **2 spaces**, no tabs
- Prefer LF line endings
- Use Allman braces
- Use block-scoped namespaces

### Naming

- Classes, interfaces, methods: `PascalCase`
- Parameters and locals: `camelCase`
- Private fields: `_camelCase`

### Using directives

- Put `using` directives at the top of the file
- Order groups as: `System.*`, third-party namespaces, then project namespaces
- Sort each group alphabetically when practical

### Types and language features

- Prefer modern C# features when they improve clarity
- Use `var` when the type is obvious from the right-hand side
- Use `string.IsNullOrEmpty()` for basic string validation

## Error handling and CLI behavior

- Successful CLI execution should return `0`
- Failures should return `1`
- Expected user-facing failures should print a clear message instead of crashing silently
- Unexpected failures at the command layer should be surfaced to the console and converted to exit code `1`

## Libraries in use

### ZIP handling: SharpZipLib

- ZIP creation uses `ICSharpCode.SharpZipLib`
- Use `Encoding.GetEncoding("Shift_JIS")` for archive entry compatibility with Windows tools
- Register code pages first with:

```csharp
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
```

- Compression level is set to best compression via `zipStream.SetLevel(9)`
- Use `Path.GetRelativePath` and `ZipEntry.CleanName` when building archive paths

### CLI framework: ConsoleAppFramework

- The entry point remains `ConsoleApp.RunAsync(args, command.Compress)`
- Command parameters become CLI arguments/options automatically
- Short option aliases are defined via XML doc comments on command parameters

### Password prompting: Sharprompt

- Production password input goes through `IPasswordPrompt`
- `SharpromptPasswordPrompt` is the concrete implementation and should call `Prompt.Password(...)`
- For tests, prefer fake implementations over static hooks

## Agent rules and best practices

1. Preserve 2-space indentation.
2. Keep remaining HACK comments until the corresponding feature is actually implemented.
3. Keep `Program` thin; prefer extracting behavior into classes with explicit dependencies.
4. If a dependency needs to be faked in tests, introduce an interface and inject it rather than adding static test hooks.
5. Keep tests focused per class and per responsibility.
6. Run verification after changes using the applicable Makefile targets.
7. Do not run `git commit` or `git push` unless the user explicitly asks.
8. If CLI syntax changes, update `README.md` as part of the same change.

## Verification checklist

- [ ] Code follows 2-space indentation
- [ ] `make build` succeeds
- [ ] No new compiler warnings are introduced
- [ ] Exit codes remain correct (`0` on success, `1` on failure)
- [ ] Password prompting stays behind `IPasswordPrompt`
- [ ] Tests remain one-file-per-class
