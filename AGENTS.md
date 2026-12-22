# Agent Guidelines - DnZip

This document captures the current project-specific guidance for AI agents working on DnZip.

DnZip is a .NET CLI tool for creating ZIP archives with optional encryption, recursive directory support, multiple input paths, and optional omission of directory entries.

## Design documents

Read the authoritative design documents under `docs/` before changing behavior, architecture, or verification rules:

- [docs/architecture.md](docs/architecture.md) (and `docs/adr/`): architecture style, boundaries, technology stack, persistence/concurrency, and coding rules
- [docs/requirements.md](docs/requirements.md) (and `docs/scenarios/`): goals, scope, business scenarios (BDD), functional/non-functional requirements, and acceptance criteria
- [docs/specification.md](docs/specification.md): component structure, state transitions, business rules, CLI/ZIP I/F, and error/exit-code specifications
- [docs/tests.md](docs/tests.md): test levels, test environment, 8-kind quality gates, and exit criteria

## Development commands

When building, testing, or packaging DnZip, AI agents must use the corresponding Makefile target from the repository root. Run `make` for the full target list.

- `make build` restores dependencies and builds DnZip in Release.
- `make test` runs all xUnit tests in Release.
- `make pack` creates the Release NuGet tool package in `artifacts/packages/`.
- `make pack-release` creates the Windows x64 ReadyToRun and portable (`any`) NuGet packages on Windows.
- `make publish-win-x64` creates the Windows x64 Native AOT executable in `artifacts/win-x64/`.
- `make check` runs `format-check`, `build`, `test`, and `pack` in order.
- `make format-check` checks solution formatting without writing changes.
- `make format` formats the solution.
- `make coverage` collects coverage under `artifacts/coverage/`. Run `make coverage-report` after collection if ReportGenerator is available.
- `make mutation-test` requires Stryker.NET and enforces the 80% mutation score threshold.
- `make security-audit` audits direct and transitive NuGet dependencies for High/Critical vulnerabilities.

The Makefile uses `src/DnZip.Tests/` as the working directory for test-related recipes.

### Run

```bash
dotnet run --project src/DnZip/DnZip.csproj -- <archiveFilePath> <sourcePath> [sourcePath...] [options]
```

Supported options map to `DnZipCommand.Compress` parameters:

- `-r`, `--recurse-paths`: include subdirectories recursively
- `-e`, `--encrypt`: encrypt the archive and prompt for a password
- `-D`, `--no-dir-entries`: do not create directory entries, similar to `zip -D`

Example:

```bash
dotnet run --project src/DnZip/DnZip.csproj -- output.zip ./data ./assets --recurse-paths
```

## Current code structure

- `src/DnZip/Program.cs`: composition root; registers encoding, prepares CLI arguments, starts `ConsoleAppFramework`, and maps argument-parse exit codes
- `src/DnZip/DnZipCommand.cs`: CLI command logic, validation, exit-code behavior, password confirmation, and source path resolution
- `src/DnZip/ArchiveSource.cs`: resolved archive input with its normalized entry path and original input path
- `src/DnZip/ArchiveUpdateResult.cs`: summary of added/updated entry names and unreadable-input flag
- `src/DnZip/ArchiveOperationException.cs`: domain exception carrying a `ZipExitCode`
- `src/DnZip/ZipExitCode.cs`: Info-ZIP compatible CLI exit-code definitions
- `src/DnZip/ZipArchiveService.cs`: ZIP archive creation/updating, cross-process Mutex serialization, entry enumeration, and atomic staging/publishing
- `src/DnZip/ZipCentralDirectory.cs`: existing ZIP validation (including ZIP64 and archive comments) and passthrough merging
- `src/DnZip/ZipCentralDirectoryEntry.cs`: central directory entry validation, raw local-record copying, and ZIP64 offset rewriting
- `src/DnZip/ZipEntryCompression.cs`: Deflate vs. Stored selection (stored suffixes and first-block probe)
- `src/DnZip/DeflateBlockSize.cs`: single-block Deflate size estimator for Info-ZIP compatible Stored fallback
- `src/DnZip/FileIdentity.cs`: OS file-identity lookup (Windows `GetFileInformationByHandleEx`, Linux `statx`) to exclude output archive hard links
- `src/DnZip/IPasswordPrompt.cs`: abstraction for password input
- `src/DnZip/SharpromptPasswordPrompt.cs`: production implementation using `Sharprompt`
- `src/DnZip/IArchiveService.cs`: abstraction for archive creation

### Test structure

Keep a strict **one file, one class** rule.

Examples:

- `src/DnZip.Tests/ProgramTests.cs`
- `src/DnZip.Tests/DnZipCliTests.cs`
- `src/DnZip.Tests/DnZipCommandTests.cs`
- `src/DnZip.Tests/ZipArchiveServiceTests.cs`
- `src/DnZip.Tests/ZipCentralDirectoryTests.cs`
- `src/DnZip.Tests/FakePasswordPrompt.cs`
- `src/DnZip.Tests/FakeArchiveService.cs`
- `src/DnZip.Tests/TestWorkspace.cs`

Do not re-introduce a single large test file that mixes unrelated test classes or helper classes.

## Code style and conventions

### General

- Target framework: `.NET 10`
- Indentation: **2 spaces**, no tabs
- Prefer LF line endings
- Use Allman braces
- Use block-scoped namespaces

### Naming

- Classes, interfaces, and non-test methods (including test helpers): English `PascalCase`
- Name xUnit `[Fact]` and `[Theory]` methods in Japanese. Use the terminology in `docs/` to describe the condition and expected result in the method name itself.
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

- Use the exit codes defined in [the specification](docs/specification.md#エラー通知仕様).
- Expected user-facing failures should print a clear message instead of crashing silently
- Surface unexpected command failures and map them to the applicable exit code.

## Libraries in use

### ZIP handling: SharpZipLib

- ZIP creation uses `ICSharpCode.SharpZipLib`
- Register code pages first with:

```csharp
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
```

- Follow [the specification](docs/specification.md) for entry path normalization, encoding, and compression.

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
- [ ] Exit codes match the specification
- [ ] Password prompting stays behind `IPasswordPrompt`
- [ ] Tests remain one-file-per-class
