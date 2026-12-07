using System;
using System.IO;
using System.Linq;
using DnZip;
using Shouldly;
using Xunit;

namespace DnZip.Tests
{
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
    public void PrepareArguments_ShouldRejectUnsupportedNumericOptionsAndMissingOutput(string value, string message)
    {
      var error = Should.Throw<ArchiveOperationException>(() => DnZipCommand.PrepareArguments([value]));

      error.ExitCode.ShouldBe(ZipExitCode.InvalidArguments);
      error.Message.ShouldBe(message);
    }

    [Fact]
    public void Compress_ShouldPassTheOriginalSourceSpellingForDiagnostics()
    {
      var inputPath = Path.Combine(_workspace.RootPath, "input.txt");
      File.WriteAllText(inputPath, "source");
      var originalSpelling = Path.Combine(_workspace.RootPath, ".", "input.txt");
      var archiveService = new FakeArchiveService();
      var command = CreateCommand(archiveService: archiveService);

      var result = command.Compress(Path.Combine(_workspace.RootPath, "output.zip"), [originalSpelling]);

      result.ShouldBe((int)ZipExitCode.Success);
      var source = archiveService.Sources!.Single();
      source.Source.FullName.ShouldBe(inputPath);
      source.InputPath.ShouldBe(originalSpelling);
    }

    [Fact]
    public void Compress_ShouldReturnError_WhenArchivePathIsEmpty()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var command = CreateCommand();

      var result = command.Compress(string.Empty, [sourceDirectory.FullName]);

      result.ShouldBe(16);
    }

    [Fact]
    public void Compress_ShouldReturnError_WhenSourcePathListIsEmpty()
    {
      var archivePath = Path.Combine(_workspace.RootPath, "output.zip");
      var command = CreateCommand();

      var result = command.Compress(archivePath, []);

      result.ShouldBe(12);
      File.Exists(archivePath).ShouldBeFalse();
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
