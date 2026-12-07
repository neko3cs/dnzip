using System.IO;

namespace DnZip
{
  public sealed class ArchiveSource(FileSystemInfo source, string entryPath, string? inputPath = null)
  {
    public FileSystemInfo Source { get; } = source;
    public string EntryPath { get; } = entryPath;
    public string InputPath { get; } = inputPath ?? source.FullName;
  }
}
