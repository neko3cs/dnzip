using System;
using System.IO;
using System.Linq;
using DnZip;
using Shouldly;
using Xunit;

namespace DnZip.Tests
{
  [Collection("Console")]
  public class DnZipCommandTests : IDisposable
  {
    private readonly TestWorkspace _workspace = new();

    [Fact]
    public void PrepareArguments_ShouldGroupOptionsBeforePathsAndRespectTerminator()
    {
      var args = new[] { "out", "./-", "-rD", "--encrypt", "--", "-literal", "--help", "-9", "other" };

      DnZipCommand.PrepareArguments(args).ShouldBe([
        "-r", "-D", "--encrypt", "out", "./-", "\0-literal", "\0--help", "\0-9", "other"
      ]);
    }

    [Theory]
    [InlineData("-9", "Argument '-9' is not recognized.")]
    [InlineData("--", "Specify an output archive.")]
    [InlineData("-e", "Specify an output archive.")]
    [InlineData("-r", "Specify an output archive.")]
    [InlineData("-D", "Specify an output archive.")]
    [InlineData("-rDe", "Specify an output archive.")]
    [InlineData("--encrypt", "Specify an output archive.")]
    [InlineData("--recurse-paths", "Specify an output archive.")]
    [InlineData("--no-dir-entries", "Specify an output archive.")]
    public void PrepareArguments_ShouldRejectUnsupportedNumericOptionsAndMissingOutput(string value, string message)
    {
      var error = Should.Throw<ArchiveOperationException>(() => DnZipCommand.PrepareArguments([value]));

      error.ExitCode.ShouldBe(ZipExitCode.InvalidArguments);
      error.Message.ShouldBe(message);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("--version")]
    public void PrepareArguments_ShouldAllowHelpAndVersionWithoutOutputArchive(string option)
    {
      DnZipCommand.PrepareArguments([option]).ShouldBe([option]);
    }

    [Fact]
    public void PrepareArguments_ShouldReturnEmptyForEmptyArguments()
    {
      DnZipCommand.PrepareArguments([]).ShouldBeEmpty();
    }

    [Fact]
    public void CompressStream_ShouldDelegateToArchiveServiceAndReportAddingToStandardError()
    {
      var archiveService = new FakeArchiveService();
      var command = CreateCommand(archiveService: archiveService);
      using var input = new MemoryStream();
      using var output = new MemoryStream();
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.CompressStream(input, output);

        result.ShouldBe((int)ZipExitCode.Success);
        archiveService.StreamCallCount.ShouldBe(1);
        archiveService.InputStream.ShouldBeSameAs(input);
        archiveService.OutputStream.ShouldBeSameAs(output);
        consoleError.ToString().ShouldContain("adding: -");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Theory]
    [InlineData((int)ZipExitCode.ReadError, "Cannot read standard input")]
    [InlineData((int)ZipExitCode.WriteError, "Cannot write ZIP archive to standard output")]
    public void CompressStream_ShouldReturnExitCodeFromArchiveOperationException(int expectedCode, string message)
    {
      var archiveService = new FakeArchiveService
      {
        ExceptionToThrow = new ArchiveOperationException((ZipExitCode)expectedCode, message)
      };
      var command = CreateCommand(archiveService: archiveService);
      using var input = new MemoryStream();
      using var output = new MemoryStream();
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.CompressStream(input, output);

        result.ShouldBe(expectedCode);
        consoleError.ToString().ShouldContain($"Error: {message}");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void CompressStream_ShouldReturnWriteErrorForUnexpectedException()
    {
      var archiveService = new FakeArchiveService
      {
        ExceptionToThrow = new InvalidOperationException("unexpected failure")
      };
      var command = CreateCommand(archiveService: archiveService);
      using var input = new MemoryStream();
      using var output = new MemoryStream();
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.CompressStream(input, output);

        result.ShouldBe((int)ZipExitCode.WriteError);
        consoleError.ToString().ShouldContain("Error: unexpected failure");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldPassTheOriginalSourceSpellingForDiagnostics()
    {
      var inputPath = Path.Combine(_workspace.RootPath, "input.txt");
      File.WriteAllText(inputPath, "source");
      var originalSpelling = Path.Combine(_workspace.RootPath, ".", "input.txt");
      var archiveService = new FakeArchiveService();
      var command = CreateCommand(archiveService: archiveService);
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(Path.Combine(_workspace.RootPath, "output.zip"), [originalSpelling]);

        result.ShouldBe((int)ZipExitCode.Success);
        consoleError.ToString().ShouldBeEmpty();
        var source = archiveService.Sources!.Single();
        source.Source.FullName.ShouldBe(inputPath);
        source.InputPath.ShouldBe(originalSpelling);
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldReturnError_WhenArchivePathIsEmpty()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var command = CreateCommand();
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(string.Empty, [sourceDirectory.FullName]);

        result.ShouldBe(16);
        consoleError.ToString().ShouldContain("Error: Specify an output archive.");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldReturnError_WhenSourcePathListIsEmpty()
    {
      var archivePath = Path.Combine(_workspace.RootPath, "output.zip");
      var command = CreateCommand();
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(archivePath, []);

        result.ShouldBe(12);
        File.Exists(archivePath).ShouldBeFalse();
        consoleError.ToString().ShouldContain("Error: Nothing to do.");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldWarnAndReturnNothingToDo_WhenSourcePathIsEmptyString()
    {
      var archivePath = Path.Combine(_workspace.RootPath, "output.zip");
      var command = CreateCommand();
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(archivePath, [string.Empty]);

        result.ShouldBe((int)ZipExitCode.NothingToDo);
        var lines = consoleError.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.ShouldBe([
          "Warning: Source path not found: (empty path)",
          "Error: Nothing to do. No archive entries matched."
        ]);
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldReportOutputError_WhenArchivePathContainsInvalidCharacters()
    {
      var inputPath = Path.Combine(_workspace.RootPath, "input.txt");
      File.WriteAllText(inputPath, "source");
      var command = CreateCommand();
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress("bad\0path.zip", [inputPath]);

        result.ShouldBe((int)ZipExitCode.OutputError);
        consoleError.ToString().ShouldContain("Cannot create output archive");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldReportUnreadableWarningAndReturnUnreadableInputs()
    {
      var inputPath = Path.Combine(_workspace.RootPath, "input.txt");
      File.WriteAllText(inputPath, "source");
      var archiveService = new FakeArchiveService
      {
        UnreadablePathToReport = "locked.txt",
        ResultToReturn = new ArchiveUpdateResult([], [], HasUnreadableInputs: true)
      };
      var command = CreateCommand(archiveService: archiveService);
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(Path.Combine(_workspace.RootPath, "output.zip"), [inputPath]);

        result.ShouldBe((int)ZipExitCode.UnreadableInputs);
        consoleError.ToString().ShouldContain("Warning: Cannot read source path: locked.txt");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldAppendZipExtensionAndReportAddedAndUpdatedEntries()
    {
      var inputPath = Path.Combine(_workspace.RootPath, "input.txt");
      File.WriteAllText(inputPath, "source");
      var archiveService = new FakeArchiveService
      {
        ResultToReturn = new ArchiveUpdateResult(["added.txt"], ["updated.txt"], false)
      };
      var command = CreateCommand(archiveService: archiveService);
      using var consoleOut = new StringWriter();
      var originalOut = Console.Out;
      Console.SetOut(consoleOut);

      try
      {
        var result = command.Compress(Path.Combine(_workspace.RootPath, "output"), [inputPath]);

        result.ShouldBe((int)ZipExitCode.Success);
        archiveService.ArchiveFile!.Name.ShouldBe("output.zip");
        consoleOut.ToString().ShouldContain("  adding: added.txt");
        consoleOut.ToString().ShouldContain("  updating: updated.txt");
      }
      finally
      {
        Console.SetOut(originalOut);
      }
    }

    [Fact]
    public void Compress_ShouldReturnSuccess_WhenOnlyUpdatedEntriesExist()
    {
      var inputPath = Path.Combine(_workspace.RootPath, "input.txt");
      File.WriteAllText(inputPath, "source");
      var archiveService = new FakeArchiveService
      {
        ResultToReturn = new ArchiveUpdateResult([], ["updated.txt"], false)
      };
      var command = CreateCommand(archiveService: archiveService);

      var result = command.Compress(Path.Combine(_workspace.RootPath, "output.zip"), [inputPath]);

      result.ShouldBe((int)ZipExitCode.Success);
    }

    [Fact]
    public void Compress_ShouldDecodeEscapedOperands()
    {
      var dashFile = Path.Combine(_workspace.RootPath, "-dash.txt");
      File.WriteAllText(dashFile, "dash");
      var archiveService = new FakeArchiveService();
      var command = CreateCommand(archiveService: archiveService);

      var result = command.Compress(
        "\0" + Path.Combine(_workspace.RootPath, "-out.zip"),
        recursePaths: false,
        encrypt: false,
        noDirEntries: false,
        "\0" + dashFile);

      result.ShouldBe((int)ZipExitCode.Success);
      archiveService.ArchiveFile!.Name.ShouldBe("-out.zip");
      archiveService.Sources!.Single().Source.FullName.ShouldBe(dashFile);
    }

    [Fact]
    public void Compress_ShouldReturnError_WhenSourcePathDoesNotExist()
    {
      var archivePath = Path.Combine(_workspace.RootPath, "output.zip");
      var missingPath = Path.Combine(_workspace.RootPath, "missing");
      var command = CreateCommand();

      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(archivePath, [missingPath]);

        result.ShouldBe(12);
        File.Exists(archivePath).ShouldBeFalse();
        consoleError.ToString().ShouldContain($"Warning: Source path not found: {missingPath}");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldDelegateToArchiveService_WhenInputIsValid()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var archivePath = Path.Combine(_workspace.RootPath, "output.zip");
      var archiveService = new FakeArchiveService();
      var command = CreateCommand(archiveService: archiveService);

      var result = command.Compress(archivePath, [sourceDirectory.FullName], recurse: true);

      result.ShouldBe(0);
      archiveService.CallCount.ShouldBe(1);
      archiveService.ArchiveFile.ShouldNotBeNull();
      archiveService.ArchiveFile!.FullName.ShouldBe(new FileInfo(archivePath).FullName);
      archiveService.Sources.ShouldNotBeNull();
      archiveService.Sources!.Count.ShouldBe(1);
      archiveService.Sources[0].Source.ShouldBeOfType<DirectoryInfo>();
      archiveService.Sources[0].Source.FullName.ShouldBe(sourceDirectory.FullName);
      var volumeRoot = Path.GetPathRoot(sourceDirectory.FullName)!;
      archiveService.Sources[0].EntryPath.ShouldBe(
        Path.GetRelativePath(volumeRoot, sourceDirectory.FullName).Replace('\\', '/'));
      archiveService.RecursePaths.ShouldBeTrue();
      archiveService.NoDirEntries.ShouldBeFalse();
      archiveService.Password.ShouldBeEmpty();
    }

    [Fact]
    public void Compress_ShouldDelegateAllSourcePaths_WhenMultipleInputsAreProvided()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var sourceFile = Path.Combine(_workspace.RootPath, "single.txt");
      File.WriteAllText(sourceFile, "single");
      var archivePath = Path.Combine(_workspace.RootPath, "multi.zip");
      var archiveService = new FakeArchiveService();
      var command = CreateCommand(archiveService: archiveService);

      var result = command.Compress(archivePath, [sourceDirectory.FullName, sourceFile], recurse: true);

      result.ShouldBe(0);
      archiveService.Sources.ShouldNotBeNull();
      var volumeRoot = Path.GetPathRoot(_workspace.RootPath)!;
      archiveService.Sources!.Select(source => source.EntryPath).ShouldBe([
        Path.GetRelativePath(volumeRoot, sourceDirectory.FullName).Replace('\\', '/'),
        Path.GetRelativePath(volumeRoot, sourceFile).Replace('\\', '/')
      ]);
    }

    [Fact]
    public void Compress_ShouldPassPasswordToArchiveService_WhenEncryptionIsEnabled()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var archivePath = Path.Combine(_workspace.RootPath, "encrypted.zip");
      var archiveService = new FakeArchiveService();
      var passwordPrompt = new FakePasswordPrompt("secret", "secret");
      var command = CreateCommand(passwordPrompt, archiveService);

      var result = command.Compress(archivePath, [sourceDirectory.FullName], encrypt: true);

      result.ShouldBe(0);
      archiveService.CallCount.ShouldBe(1);
      archiveService.Password.ShouldBe("secret");
      passwordPrompt.Messages.ShouldBe(new[] { "Enter password", "Verify password" });
    }

    [Fact]
    public void Compress_ShouldPassNoDirEntriesToArchiveService_WhenOptionIsEnabled()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var archivePath = Path.Combine(_workspace.RootPath, "nodir.zip");
      var archiveService = new FakeArchiveService();
      var command = CreateCommand(archiveService: archiveService);

      var result = command.Compress(archivePath, [sourceDirectory.FullName], recurse: true, noDirEntries: true);

      result.ShouldBe(0);
      archiveService.NoDirEntries.ShouldBeTrue();
      archiveService.RecursePaths.ShouldBeTrue();
    }

    [Fact]
    public void Compress_ShouldReturnError_WhenPasswordVerificationFails()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var archivePath = Path.Combine(_workspace.RootPath, "password-mismatch.zip");
      var command = CreateCommand(new FakePasswordPrompt("first", "second"));

      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(archivePath, [sourceDirectory.FullName], encrypt: true);

        result.ShouldBe(16);
        consoleError.ToString().ShouldContain("Error: Password verification failed.");
        File.Exists(archivePath).ShouldBeFalse();
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void Compress_ShouldReturnError_WhenArchiveServiceThrows()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var archivePath = Path.Combine(_workspace.RootPath, "throws.zip");
      var archiveService = new FakeArchiveService
      {
        ExceptionToThrow = new DirectoryNotFoundException("boom")
      };
      var command = CreateCommand(archiveService: archiveService);

      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      Console.SetError(consoleError);

      try
      {
        var result = command.Compress(archivePath, [sourceDirectory.FullName]);

        result.ShouldBe(14);
        consoleError.ToString().ShouldContain("Error: boom");
      }
      finally
      {
        Console.SetError(originalError);
      }
    }

    [Fact]
    public void TryGetPassword_ShouldRejectEmptyPasswordBeforeConfirmation()
    {
      var prompt = new FakePasswordPrompt(string.Empty);
      var command = CreateCommand(prompt);

      var result = command.TryGetPassword(out var password);

      result.ShouldBeFalse();
      password.ShouldBeEmpty();
      prompt.Messages.ShouldBe(["Enter password"]);
    }

    [Fact]
    public void TryGetPassword_ShouldReturnFalse_WhenPasswordsDoNotMatch()
    {
      var prompt = new FakePasswordPrompt("first", "second");
      var command = CreateCommand(prompt);

      var result = command.TryGetPassword(out var password);

      result.ShouldBeFalse();
      password.ShouldBeEmpty();
      prompt.Messages.ShouldBe(new[] { "Enter password", "Verify password" });
    }

    [Fact]
    public void TryGetPassword_ShouldReturnTrue_WhenPasswordsMatch()
    {
      var prompt = new FakePasswordPrompt("same-password", "same-password");
      var command = CreateCommand(prompt);

      var result = command.TryGetPassword(out var password);

      result.ShouldBeTrue();
      password.ShouldBe("same-password");
      prompt.Messages.ShouldBe(new[] { "Enter password", "Verify password" });
    }

    public void Dispose()
    {
      _workspace.Dispose();
    }

    private static DnZipCommand CreateCommand(IPasswordPrompt? passwordPrompt = null, IArchiveService? archiveService = null)
    {
      return new DnZipCommand(
        passwordPrompt ?? new FakePasswordPrompt(),
        archiveService ?? new FakeArchiveService()
      );
    }
  }
}
