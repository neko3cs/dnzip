using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Shouldly;

namespace DnZip.Tests
{
  public sealed class DnZipCliTests : IDisposable
  {
    private readonly TestWorkspace _workspace = new();

    [Theory]
    [InlineData("out", "out.zip")]
    [InlineData("out.backup", "out.backup")]
    public async Task Cli_ShouldCreateArchiveWithExpectedExtension(string output, string expectedName)
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "file content");

      var result = await RunCli(output, "a.txt");

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, expectedName));
      archive.Entries.Single().FullName.ShouldBe("a.txt");
      using var reader = new StreamReader(archive.Entries.Single().Open());
      reader.ReadToEnd().ShouldBe("file content");
    }

    [Theory]
    [InlineData("out", "a.txt", "data", "-r")]
    [InlineData("out", "a.txt", "data", "--recurse-paths")]
    [InlineData("--recurse-paths", "out", "a.txt", "data")]
    [InlineData("out", "a.txt", "-r", "data")]
    public async Task Cli_ShouldApplyRecursionToMultipleInputs(params string[] arguments)
    {
      var nestedDirectory = _workspace.CreateSourceDirectory(Path.Combine("data", "sub"));
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "first file");
      File.WriteAllText(Path.Combine(nestedDirectory.FullName, "b.txt"), "nested file");

      var result = await RunCli(arguments);

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Select(entry => entry.FullName).Order().ShouldBe([
        "a.txt", "data/", "data/sub/", "data/sub/b.txt"
      ]);
    }

    [Theory]
    [InlineData(false, false, "data/", "single.txt")]
    [InlineData(false, true, "single.txt")]
    [InlineData(true, false, "data/", "data/a.txt", "data/empty/", "data/sub/", "data/sub/b.txt", "single.txt")]
    [InlineData(true, true, "data/a.txt", "data/sub/b.txt", "single.txt")]
    public async Task Cli_ShouldIncludeExpectedEntriesForDirectoryOptions(
      bool recursePaths, bool noDirEntries, params string[] expectedEntries)
    {
      var nestedDirectory = _workspace.CreateSourceDirectory(Path.Combine("data", "sub"));
      _workspace.CreateSourceDirectory(Path.Combine("data", "empty"));
      File.WriteAllText(Path.Combine(_workspace.RootPath, "data", "a.txt"), "direct file");
      File.WriteAllText(Path.Combine(nestedDirectory.FullName, "b.txt"), "nested file");
      File.WriteAllText(Path.Combine(_workspace.RootPath, "single.txt"), "explicit file");

      var arguments = new List<string> { "out", "data", "single.txt" };
      if (recursePaths) arguments.Add("-r");
      if (noDirEntries) arguments.Add("-D");

      var result = await RunCli(arguments.ToArray());

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ShouldBe(expectedEntries);
    }

    [Theory]
    [InlineData("./data/a.txt", "data/a.txt")]
    [InlineData("././data/a.txt", "data/a.txt")]
    [InlineData(".//data/a.txt", "data/a.txt")]
    [InlineData("data/sub/../a.txt", "data/sub/../a.txt")]
    public async Task Cli_ShouldPreserveRelativeHierarchy(string input, string entryName)
    {
      _workspace.CreateSourceDirectory(Path.Combine("data", "sub"));
      File.WriteAllText(Path.Combine(_workspace.RootPath, "data", "a.txt"), "source file");

      var result = await RunCli("out", input);

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Single().FullName.ShouldBe(entryName);
    }

    [Fact]
    public async Task Cli_ShouldAcceptBundledRecursionAndDirectoryOptions()
    {
      var directory = _workspace.CreateSourceDirectory(Path.Combine("outer", "inner"));
      File.WriteAllText(Path.Combine(directory.FullName, "a.txt"), "nested");

      var result = await RunCli("out", "outer", "-rD");

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Single().FullName.ShouldBe("outer/inner/a.txt");
    }

    [Fact]
    public async Task Cli_ShouldTreatOptionsAfterTerminatorAsLiteralPaths()
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "-input.txt"), "dash");
      File.WriteAllText(Path.Combine(_workspace.RootPath, "-9"), "number");

      var result = await RunCli("out", "--", "-input.txt", "-9");

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Select(entry => entry.FullName).ShouldBe(["-input.txt", "-9"]);
    }

    [Fact]
    public async Task Cli_ShouldPreserveRepeatedSeparatorsInEntryName()
    {
      var directory = _workspace.CreateSourceDirectory("data");
      File.WriteAllText(Path.Combine(directory.FullName, "a.txt"), "source");

      var result = await RunCli("out", "data//a.txt");

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Single().FullName.ShouldBe("data//a.txt");
    }

    [Fact]
    public async Task Cli_ShouldKeepAbsolutePathHierarchyWithoutTheRoot()
    {
      var directory = _workspace.CreateSourceDirectory(Path.Combine("data", "sub"));
      var input = Path.Combine(directory.FullName, "a.txt");
      File.WriteAllText(input, "source file");
      var root = Path.GetPathRoot(input)!;

      var result = await RunCli("out", input);

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Single().FullName.ShouldBe(Path.GetRelativePath(root, input).Replace('\\', '/'));
    }

    [Fact]
    public async Task Cli_ShouldDeduplicatePathsFoundByRecursionAndPassedExplicitly()
    {
      var directory = _workspace.CreateSourceDirectory("data");
      File.WriteAllText(Path.Combine(directory.FullName, "a.txt"), "source file");
      var input = Path.Combine("data", "a.txt");

      var result = await RunCli("out", "data", input, input, "-r", "-D");

      result.ExitCode.ShouldBe(0, result.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Single().FullName.ShouldBe("data/a.txt");
    }

    [Theory]
    [InlineData(false, "data/a.txt", "./data/a.txt")]
    [InlineData(true, "data/a.txt", "./data/a.txt")]
    [InlineData(true, "data", "./data/a.txt", "-r", "-D")]
    public async Task Cli_ShouldReportEntryNameCollisionWithoutChangingOutput(
      bool existingArchive, params string[] inputs)
    {
      var directory = _workspace.CreateSourceDirectory("data");
      File.WriteAllText(Path.Combine(directory.FullName, "a.txt"), "source file");
      var archivePath = Path.Combine(_workspace.RootPath, "out.zip");
      byte[]? original = null;
      if (existingArchive)
      {
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
          archive.CreateEntry("retained.txt");
        }

        original = File.ReadAllBytes(archivePath);
      }

      var result = await RunCli(["out", .. inputs]);

      result.ExitCode.ShouldBe(16, result.Output);
      result.Output.ShouldContain("map to the same ZIP entry 'data/a.txt'");
      result.Output.ShouldContain("'./data/a.txt'");
      if (original is null)
      {
        File.Exists(archivePath).ShouldBeFalse();
      }
      else
      {
        File.ReadAllBytes(archivePath).ShouldBe(original);
      }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a ZIP archive")]
    public async Task Cli_ShouldPreserveExistingOutputWhenZipFormatIsInvalid(string contents)
    {
      var archivePath = Path.Combine(_workspace.RootPath, "out.zip");
      File.WriteAllText(archivePath, contents);
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "new entry");
      var original = File.ReadAllBytes(archivePath);

      var result = await RunCli("out", "a.txt");

      result.ExitCode.ShouldBe(3, result.Output);
      result.Output.ShouldContain("is not a valid ZIP archive");
      File.ReadAllBytes(archivePath).ShouldBe(original);
    }

    [Fact]
    public async Task Cli_ShouldPreserveZipWithAnInvalidLocalHeader()
    {
      var archivePath = Path.Combine(_workspace.RootPath, "out.zip");
      File.WriteAllText(Path.Combine(_workspace.RootPath, "old.txt"), "old entry");
      var create = await RunCli("out", "old.txt");
      create.ExitCode.ShouldBe(0, create.Output);
      var damaged = File.ReadAllBytes(archivePath);
      damaged[0] = 0;
      File.WriteAllBytes(archivePath, damaged);
      File.WriteAllText(Path.Combine(_workspace.RootPath, "new.txt"), "new entry");

      var update = await RunCli("out", "new.txt");

      update.ExitCode.ShouldBe(3, update.Output);
      File.ReadAllBytes(archivePath).ShouldBe(damaged);
    }

    [Fact]
    public async Task Cli_ShouldCommitReadableInputsAndKeepOldEntryForLockedInput()
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "first.txt"), "old entry");
      var lockedPath = Path.Combine(_workspace.RootPath, "locked.txt");
      File.WriteAllText(lockedPath, "old locked entry");
      var create = await RunCli("out", "first.txt", "locked.txt");
      create.ExitCode.ShouldBe(0, create.Output);
      var archivePath = Path.Combine(_workspace.RootPath, "out.zip");
      File.WriteAllText(Path.Combine(_workspace.RootPath, "first.txt"), "new entry");
      File.WriteAllText(lockedPath, "blocked replacement");

      using var lockedInput = File.Open(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
      var update = await RunCli("out", "first.txt", "locked.txt");

      update.ExitCode.ShouldBe(18, update.Output);
      update.StandardError.ShouldContain("Warning: Cannot read source path: locked.txt");
      update.Output.ShouldContain("updating: first.txt");
      update.Output.ShouldNotContain("updating: locked.txt");
      var entries = ZipArchiveReader.GetEntries(archivePath);
      entries.Single(entry => entry.Name == "first.txt").Content.ShouldBe("new entry");
      entries.Single(entry => entry.Name == "locked.txt").Content.ShouldBe("old locked entry");
      Directory.GetFiles(_workspace.RootPath, ".dnzip-*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public async Task Cli_ShouldCommitEmptyZipWhenAllFoundFilesAreUnreadable()
    {
      var inputPath = Path.Combine(_workspace.RootPath, "locked.txt");
      File.WriteAllText(inputPath, "source content");
      using var lockedInput = File.Open(inputPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

      var result = await RunCli("out", "locked.txt");

      result.ExitCode.ShouldBe(18, result.Output);
      result.StandardError.ShouldContain("Warning: Cannot read source path: locked.txt");
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cli_ShouldWarnAboutMissingInputAndArchiveExistingFile()
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "source content");

      var result = await RunCli("out", "missing.txt", "a.txt");

      result.ExitCode.ShouldBe(0, result.Output);
      result.StandardError.ShouldContain("Warning: Source path not found: missing.txt");
      result.StandardError.ShouldNotContain("adding:");
      result.Output.ShouldContain("adding: a.txt");
      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Single().FullName.ShouldBe("a.txt");
    }

    [Theory]
    [InlineData(false, "missing.txt")]
    [InlineData(false, "empty")]
    [InlineData(true, "missing.txt")]
    [InlineData(true, "empty")]
    public async Task Cli_ShouldLeaveOutputUntouchedWhenNoEntriesMatch(bool existingArchive, string input)
    {
      _workspace.CreateSourceDirectory("empty");
      var archivePath = Path.Combine(_workspace.RootPath, "out.zip");
      byte[]? originalHash = null;
      if (existingArchive)
      {
        File.WriteAllText(Path.Combine(_workspace.RootPath, "old.txt"), "original");
        var create = await RunCli("out", "old.txt");
        create.ExitCode.ShouldBe(0, create.Output);
        originalHash = SHA256.HashData(File.ReadAllBytes(archivePath));
      }

      var result = await RunCli("out", input, "-D", "-e");

      result.ExitCode.ShouldBe(12, result.Output);
      result.StandardError.ShouldContain("Nothing to do");
      if (originalHash is null)
      {
        File.Exists(archivePath).ShouldBeFalse();
      }
      else
      {
        SHA256.HashData(File.ReadAllBytes(archivePath)).ShouldBe(originalHash);
      }
    }

    [Fact]
    public async Task Cli_ShouldReportOutputErrorWhenParentDirectoryDoesNotExist()
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "source content");

      var result = await RunCli("missing/out", "a.txt");

      result.ExitCode.ShouldBe(15, result.Output);
      result.StandardError.ShouldContain("Cannot create output archive");
      Directory.Exists(Path.Combine(_workspace.RootPath, "missing")).ShouldBeFalse();
    }

    [Fact]
    public async Task Cli_ShouldReportReadErrorWhenExistingArchiveCannotBeOpened()
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "source content");
      var create = await RunCli("out", "a.txt");
      create.ExitCode.ShouldBe(0, create.Output);
      using var lockedArchive = File.Open(Path.Combine(_workspace.RootPath, "out.zip"),
        FileMode.Open, FileAccess.ReadWrite, FileShare.None);

      var result = await RunCli("out", "a.txt");

      result.ExitCode.ShouldBe(11, result.Output);
      result.StandardError.ShouldContain("Cannot read existing ZIP archive");
    }

    [Fact]
    public async Task Cli_ShouldCompressStandardInputToStandardOutputInFilterMode()
    {
      var input = Encoding.UTF8.GetBytes("hello\n");

      var result = await RunCliWithStandardInput(input);

      result.ExitCode.ShouldBe(0, result.StandardError);
      result.StandardError.ShouldContain("adding: -");
      using var stream = new MemoryStream(result.StandardOutput);
      using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
      var entry = archive.Entries.Single();
      entry.FullName.ShouldBe("-");
      using var entryStream = entry.Open();
      using var extracted = new MemoryStream();
      entryStream.CopyTo(extracted);
      extracted.ToArray().ShouldBe(input);
    }

    [Fact]
    public async Task Cli_ShouldCreateValidZipForEmptyStandardInputInFilterMode()
    {
      var result = await RunCliWithStandardInput([]);

      result.ExitCode.ShouldBe(0, result.StandardError);
      result.StandardError.ShouldContain("adding: -");
      using var stream = new MemoryStream(result.StandardOutput);
      using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
      var entry = archive.Entries.Single();
      entry.FullName.ShouldBe("-");
      entry.Length.ShouldBe(0);
    }

    [Fact]
    public async Task Cli_ShouldPreserveBinaryDataInFilterMode()
    {
      var input = new byte[] { 0x00, 0x01, 0x0A, 0x0D, 0x0A, 0x7F, 0x80, 0xFE, 0xFF, 0x00 };

      var result = await RunCliWithStandardInput(input);

      result.ExitCode.ShouldBe(0, result.StandardError);
      result.StandardError.ShouldContain("adding: -");
      using var stream = new MemoryStream(result.StandardOutput);
      using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
      var entry = archive.Entries.Single();
      entry.FullName.ShouldBe("-");
      using var entryStream = entry.Open();
      using var extracted = new MemoryStream();
      entryStream.CopyTo(extracted);
      extracted.ToArray().ShouldBe(input);
    }

    [Theory]
    [InlineData("-e")]
    [InlineData("-r")]
    [InlineData("-D")]
    [InlineData("-rDe")]
    public async Task Cli_ShouldRejectOptionsOnlyWithoutPositionalArguments(string option)
    {
      var result = await RunCli(option);

      result.ExitCode.ShouldBe(16, result.Output);
      result.StandardError.ShouldContain("Specify an output archive");
    }

    [Fact]
    public async Task Cli_ShouldReportPasswordErrorWhenStreamsAreRedirected()
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "source content");

      var result = await RunCli("out", "a.txt", "-e");

      result.ExitCode.ShouldBe(16, result.Output);
      result.StandardError.ShouldContain("Password input requires an interactive terminal");
      File.Exists(Path.Combine(_workspace.RootPath, "out.zip")).ShouldBeFalse();
    }

    [Fact]
    public async Task Cli_ShouldKeepEntriesFromConcurrentUpdates()
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "original.txt"), "original");
      File.WriteAllText(Path.Combine(_workspace.RootPath, "first.txt"), "first update");
      File.WriteAllText(Path.Combine(_workspace.RootPath, "second.txt"), "second update");
      var create = await RunCli("out", "original.txt");
      create.ExitCode.ShouldBe(0, create.Output);

      var updates = await Task.WhenAll(RunCli("out", "first.txt"), RunCli("out", "second.txt"));

      foreach (var update in updates)
      {
        update.ExitCode.ShouldBe(0, update.Output);
      }

      using var archive = ZipFile.OpenRead(Path.Combine(_workspace.RootPath, "out.zip"));
      archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ShouldBe([
        "first.txt", "original.txt", "second.txt"
      ]);
    }

    [Fact]
    public async Task Cli_ShouldExcludeOutputArchiveFromExplicitAndRecursiveInputs()
    {
      var data = _workspace.CreateSourceDirectory("data");
      File.WriteAllText(Path.Combine(data.FullName, "old.txt"), "old entry");
      var create = await RunCli("data/out", "data/old.txt");
      create.ExitCode.ShouldBe(0, create.Output);
      File.WriteAllText(Path.Combine(data.FullName, "new.txt"), "new entry");

      var update = await RunCli("data/out", "data", "data/out.zip", "-r", "-D");

      update.ExitCode.ShouldBe(0, update.Output);
      using var archive = ZipFile.OpenRead(Path.Combine(data.FullName, "out.zip"));
      archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ShouldBe([
        "data/new.txt", "data/old.txt"
      ]);
    }

    [Theory]
    [InlineData("--recurse")]
    [InlineData("--archive-file-path")]
    [InlineData("--source-paths")]
    [InlineData("-9")]
    public async Task Cli_ShouldRejectUnsupportedOptionsAfterSourcePaths(string option)
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "source file");
      File.WriteAllText(Path.Combine(_workspace.RootPath, option), "option is also a file name");

      var result = await RunCli("out", "a.txt", option);

      result.ExitCode.ShouldBe(16, result.Output);
      result.Output.ShouldContain($"Argument '{option}' is not recognized.");
      File.Exists(Path.Combine(_workspace.RootPath, "out.zip")).ShouldBeFalse();
    }

    public void Dispose()
    {
      _workspace.Dispose();
    }

    private async Task<(int ExitCode, string Output, string StandardError)> RunCli(params string[] arguments)
    {
      var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
      {
        WorkingDirectory = _workspace.RootPath,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
      };
      startInfo.ArgumentList.Add(typeof(DnZipCommand).Assembly.Location);
      foreach (var argument in arguments)
      {
        startInfo.ArgumentList.Add(argument);
      }

      using var process = Process.Start(startInfo)!;
      process.StandardInput.Close();
      var output = process.StandardOutput.ReadToEndAsync();
      var error = process.StandardError.ReadToEndAsync();
      await process.WaitForExitAsync();
      var standardError = await error;
      return (process.ExitCode, await output + standardError, standardError);
    }

    private async Task<(int ExitCode, byte[] StandardOutput, string StandardError)> RunCliWithStandardInput(
      byte[] standardInput,
      params string[] arguments)
    {
      var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
      {
        WorkingDirectory = _workspace.RootPath,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
      };
      startInfo.ArgumentList.Add(typeof(DnZipCommand).Assembly.Location);
      foreach (var argument in arguments)
      {
        startInfo.ArgumentList.Add(argument);
      }

      using var process = Process.Start(startInfo)!;
      using var outputBuffer = new MemoryStream();
      var outputTask = process.StandardOutput.BaseStream.CopyToAsync(outputBuffer);
      var errorTask = process.StandardError.ReadToEndAsync();
      if (standardInput.Length > 0)
      {
        await process.StandardInput.BaseStream.WriteAsync(standardInput);
      }

      process.StandardInput.Close();
      await Task.WhenAll(outputTask, errorTask, process.WaitForExitAsync());
      return (process.ExitCode, outputBuffer.ToArray(), await errorTask);
    }
  }
}
