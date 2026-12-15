using System;
using System.Collections.Generic;
using System.IO;

namespace DnZip
{
  public interface IArchiveService
  {
    ArchiveUpdateResult CreateArchive(
      FileInfo archiveFile,
      IReadOnlyList<ArchiveSource> sources,
      bool recursePaths,
      Func<string> getPassword,
      bool noDirEntries,
      Action<string>? reportUnreadable = null
    );

    void CreateStreamArchive(Stream input, Stream output);
  }
}
