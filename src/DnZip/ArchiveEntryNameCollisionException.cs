using System;

namespace DnZip
{
  internal sealed class ArchiveEntryNameCollisionException(string entryName, string firstPath, string secondPath)
    : Exception($"Source paths '{firstPath}' and '{secondPath}' map to the same ZIP entry '{entryName}'.");
}
