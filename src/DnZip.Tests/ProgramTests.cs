using System;
using System.IO;
using System.Threading.Tasks;
using Shouldly;

namespace DnZip.Tests
{
  public sealed class ProgramTests
  {
    [Theory]
    [InlineData("-9", (int)ZipExitCode.InvalidArguments)]
    [InlineData("--unknown-option", (int)ZipExitCode.InvalidArguments)]
    [InlineData("--", (int)ZipExitCode.InvalidArguments)]
    [InlineData("--help", 0)]
    public async Task Main_ShouldReturnCliExitCode(string argument, int expected)
    {
      var savedExitCode = Environment.ExitCode;
      try
      {
        Environment.ExitCode = 0;
        (await Program.Main([argument])).ShouldBe(expected);
      }
      finally
      {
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Main_ShouldRejectMissingArgumentsOrPasswordPromptOnRedirectedStreams(bool encrypt)
    {
      if (!Console.IsInputRedirected && !Console.IsOutputRedirected) return;

      using var workspace = new TestWorkspace();
      var output = Path.Combine(workspace.RootPath, "out.zip");
      var source = Path.Combine(workspace.RootPath, "input.txt");
      File.WriteAllText(source, "source");
      string[] arguments = encrypt ? [output, source, "-e"] : [];
      var savedExitCode = Environment.ExitCode;
      try
      {
        Environment.ExitCode = 0;
        (await Program.Main(arguments)).ShouldBe((int)ZipExitCode.InvalidArguments);
        File.Exists(output).ShouldBeFalse();
      }
      finally
      {
        Environment.ExitCode = savedExitCode;
      }
    }
  }
}
