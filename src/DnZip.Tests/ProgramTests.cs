using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.Zip;
using Shouldly;

namespace DnZip.Tests
{
  [Collection("Console")]
  public sealed class ProgramTests
  {
    [Theory]
    [InlineData("-9", (int)ZipExitCode.InvalidArguments)]
    [InlineData("--unknown-option", (int)ZipExitCode.InvalidArguments)]
    [InlineData("--", (int)ZipExitCode.InvalidArguments)]
    [InlineData("-e", (int)ZipExitCode.InvalidArguments)]
    [InlineData("--help", 0)]
    public async Task Main_ShouldReturnCliExitCode(string argument, int expected)
    {
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      var savedExitCode = Environment.ExitCode;
      Console.SetError(consoleError);
      try
      {
        Environment.ExitCode = 0;
        (await Program.Main([argument])).ShouldBe(expected);
        if (argument is "-9" or "--" or "-e")
        {
          consoleError.ToString().ShouldContain("Error: ");
        }
      }
      finally
      {
        Console.SetError(originalError);
        Environment.ExitCode = savedExitCode;
      }
    }

    [Fact]
    public async Task Main_ShouldReturnCommandExitCodeWhenNoInputMatches()
    {
      using var workspace = new TestWorkspace();
      var output = Path.Combine(workspace.RootPath, "out.zip");
      var source = Path.Combine(workspace.RootPath, "missing.txt");
      var savedExitCode = Environment.ExitCode;
      try
      {
        Environment.ExitCode = 0;
        (await Program.Main([output, source])).ShouldBe((int)ZipExitCode.NothingToDo);
      }
      finally
      {
        Environment.ExitCode = savedExitCode;
      }
    }

    [Fact]
    public async Task Main_ShouldRejectPasswordPromptOnRedirectedStreams()
    {
      if (!Console.IsInputRedirected && !Console.IsOutputRedirected) return;

      using var workspace = new TestWorkspace();
      var output = Path.Combine(workspace.RootPath, "out.zip");
      var source = Path.Combine(workspace.RootPath, "input.txt");
      File.WriteAllText(source, "source");
      var savedExitCode = Environment.ExitCode;
      try
      {
        Environment.ExitCode = 0;
        (await Program.Main([output, source, "-e"])).ShouldBe((int)ZipExitCode.InvalidArguments);
        File.Exists(output).ShouldBeFalse();
      }
      finally
      {
        Environment.ExitCode = savedExitCode;
      }
    }

    [Fact]
    public async Task RunAsync_ShouldRunFilterModeWhenNoArgumentsAndOutputIsRedirected()
    {
      var inputBytes = Encoding.UTF8.GetBytes("hello\n");
      var outputBuffer = new MemoryStream();
      var savedExitCode = Environment.ExitCode;
      try
      {
        Environment.ExitCode = 0;
        var exitCode = await Program.RunAsync(
          [],
          isOutputRedirected: true,
          openStandardInput: () => new MemoryStream(inputBytes),
          openStandardOutput: () => new NonSeekableStream(outputBuffer));

        exitCode.ShouldBe((int)ZipExitCode.Success);
        outputBuffer.Position = 0;
        using var zipFile = new ZipFile(outputBuffer);
        zipFile.Count.ShouldBe(1);
        zipFile[0].Name.ShouldBe("-");
        using var entryStream = zipFile.GetInputStream(zipFile[0]);
        using var extracted = new MemoryStream();
        entryStream.CopyTo(extracted);
        extracted.ToArray().ShouldBe(inputBytes);
      }
      finally
      {
        Environment.ExitCode = savedExitCode;
      }
    }

    [Fact]
    public async Task RunAsync_ShouldShowHelpWhenNoArgumentsAndOutputIsInteractive()
    {
      var streamsOpened = false;
      var savedExitCode = Environment.ExitCode;
      try
      {
        Environment.ExitCode = 0;
        var exitCode = await Program.RunAsync(
          [],
          isOutputRedirected: false,
          openStandardInput: () =>
          {
            streamsOpened = true;
            return Stream.Null;
          },
          openStandardOutput: () =>
          {
            streamsOpened = true;
            return Stream.Null;
          });

        exitCode.ShouldBe((int)ZipExitCode.Success);
        streamsOpened.ShouldBeFalse();
      }
      finally
      {
        Environment.ExitCode = savedExitCode;
      }
    }

    [Fact]
    public async Task RunAsync_ShouldReturnReadErrorWhenStandardInputCannotBeOpened()
    {
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      var savedExitCode = Environment.ExitCode;
      Console.SetError(consoleError);
      try
      {
        Environment.ExitCode = 0;
        var exitCode = await Program.RunAsync(
          [],
          isOutputRedirected: true,
          openStandardInput: () => throw new IOException("stdin unavailable"),
          openStandardOutput: () => Stream.Null);

        exitCode.ShouldBe((int)ZipExitCode.ReadError);
        consoleError.ToString().ShouldContain("Error: Cannot read standard input: stdin unavailable");
      }
      finally
      {
        Console.SetError(originalError);
        Environment.ExitCode = savedExitCode;
      }
    }

    [Fact]
    public async Task RunAsync_ShouldReturnWriteErrorWhenStandardOutputCannotBeOpened()
    {
      using var consoleError = new StringWriter();
      var originalError = Console.Error;
      var savedExitCode = Environment.ExitCode;
      Console.SetError(consoleError);
      try
      {
        Environment.ExitCode = 0;
        var exitCode = await Program.RunAsync(
          [],
          isOutputRedirected: true,
          openStandardInput: () => new MemoryStream(),
          openStandardOutput: () => throw new IOException("stdout unavailable"));

        exitCode.ShouldBe((int)ZipExitCode.WriteError);
        consoleError.ToString().ShouldContain("Error: Cannot write ZIP archive to standard output: stdout unavailable");
      }
      finally
      {
        Console.SetError(originalError);
        Environment.ExitCode = savedExitCode;
      }
    }
  }
}
