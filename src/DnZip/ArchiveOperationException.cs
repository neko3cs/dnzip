using System;

namespace DnZip
{
  internal sealed class ArchiveOperationException(ZipExitCode exitCode, string message, Exception? inner = null)
    : Exception(message, inner)
  {
    internal ZipExitCode ExitCode { get; } = exitCode;
  }
}
