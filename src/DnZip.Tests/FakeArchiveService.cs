using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnZip;

namespace DnZip.Tests
{
  public sealed class FakeArchiveService : IArchiveService
  {
    public FileInfo? ArchiveFile { get; private set; }
    public IReadOnlyList<ArchiveSource>? Sources { get; private set; }
    public bool RecursePaths { get; private set; }
    public string Password { get; private set; } = string.Empty;
    public bool NoDirEntries { get; private set; }
    public int CallCount { get; private set; }
    public int StreamCallCount { get; private set; }
    public Stream? InputStream { get; private set; }
    public Stream? OutputStream { get; private set; }
    public ArchiveUpdateResult? ResultToReturn { get; set; }
    public string? UnreadablePathToReport { get; set; }
    public Exception? ExceptionToThrow { get; set; }

    public ArchiveUpdateResult CreateArchive(
      FileInfo archiveFile,
      IReadOnlyList<ArchiveSource> sources,
      bool recursePaths,
      Func<string> getPassword,
      bool noDirEntries,
      Action<string>? reportUnreadable = null)
    {
      CallCount++;
      ArchiveFile = archiveFile;
      Sources = sources;
      RecursePaths = recursePaths;
      Password = getPassword();
      NoDirEntries = noDirEntries;

      if (UnreadablePathToReport is not null)
      {
        reportUnreadable?.Invoke(UnreadablePathToReport);
      }

      if (ExceptionToThrow is not null)
      {
        throw ExceptionToThrow;
      }

      return ResultToReturn ?? new ArchiveUpdateResult(sources.Select(source => source.EntryPath).ToArray(), [], false);
    }

    public void CreateStreamArchive(Stream input, Stream output)
    {
      StreamCallCount++;
      InputStream = input;
      OutputStream = output;

      if (ExceptionToThrow is not null)
      {
        throw ExceptionToThrow;
      }
    }
  }
}
