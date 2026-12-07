using System.Diagnostics;
using System.IO.Compression;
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
    [InlineData("--recurse")]
    [InlineData("--archive-file-path")]
    [InlineData("--source-paths")]
    public async Task Cli_ShouldRejectUnsupportedOptionsAfterSourcePaths(string option)
    {
      File.WriteAllText(Path.Combine(_workspace.RootPath, "a.txt"), "source file");
      File.WriteAllText(Path.Combine(_workspace.RootPath, option), "option is also a file name");

      var result = await RunCli("out", "a.txt", option);

      result.ExitCode.ShouldBe(1);
      result.Output.ShouldContain($"Argument '{option}' is not recognized.");
      File.Exists(Path.Combine(_workspace.RootPath, "out.zip")).ShouldBeFalse();
    }

    public void Dispose()
    {
      _workspace.Dispose();
    }

    private async Task<(int ExitCode, string Output)> RunCli(params string[] arguments)
    {
      var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
      {
        WorkingDirectory = _workspace.RootPath,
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
      var output = process.StandardOutput.ReadToEndAsync();
      var error = process.StandardError.ReadToEndAsync();
      await process.WaitForExitAsync();
      return (process.ExitCode, await output + await error);
    }
  }
}
