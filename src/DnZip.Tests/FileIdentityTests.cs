using System.Runtime.InteropServices;
using Shouldly;

namespace DnZip.Tests
{
  public sealed class FileIdentityTests : IDisposable
  {
    private readonly TestWorkspace _workspace = new();

    [Fact]
    public void CreateArchive_ShouldExcludeHardLinkToDestination()
    {
      if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return;

      var source = new FileInfo(Path.Combine(_workspace.RootPath, "old.txt"));
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "out.zip"));
      var alias = new FileInfo(Path.Combine(_workspace.RootPath, "alias.zip"));
      File.WriteAllText(source.FullName, "source");
      var archiveService = new ZipArchiveService();
      archiveService.CreateArchive(output, [new ArchiveSource(source, source.Name)], false, () => "", false);
      var original = File.ReadAllBytes(output.FullName);
      if (OperatingSystem.IsWindows())
      {
        CreateHardLink(alias.FullName, output.FullName, IntPtr.Zero).ShouldBeTrue();
      }
      else
      {
        Link(output.FullName, alias.FullName).ShouldBe(0);
      }

      var result = archiveService.CreateArchive(output, [new ArchiveSource(alias, alias.Name)], false, () => "", false);

      result.AddedEntries.ShouldBeEmpty();
      result.UpdatedEntries.ShouldBeEmpty();
      File.ReadAllBytes(output.FullName).ShouldBe(original);
    }

    [Fact]
    public void Read_ShouldDistinguishSeparateFilesWithIdenticalContents()
    {
      if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return;

      var first = Path.Combine(_workspace.RootPath, "first.txt");
      var second = Path.Combine(_workspace.RootPath, "second.txt");
      File.WriteAllText(first, "same");
      File.WriteAllText(second, "same");

      FileIdentity.Read(first).ShouldNotBeNull();
      FileIdentity.Read(second).ShouldNotBeNull();
      FileIdentity.Read(first).ShouldNotBe(FileIdentity.Read(second));
      FileIdentity.Read(Path.Combine(_workspace.RootPath, "missing.txt")).ShouldBeNull();
    }

    public void Dispose() => _workspace.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr attributes);

    [DllImport("libc", EntryPoint = "link")]
    private static extern int Link(string existingFileName, string newFileName);
  }
}
