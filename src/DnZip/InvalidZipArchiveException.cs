using System;

namespace DnZip
{
  internal sealed class InvalidZipArchiveException(string archivePath, Exception inner)
    : Exception($"Existing output '{archivePath}' is not a valid ZIP archive.", inner);
}
