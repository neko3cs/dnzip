using System.Collections.Generic;

namespace DnZip
{
  public sealed record ArchiveUpdateResult(
    IReadOnlyList<string> AddedEntries,
    IReadOnlyList<string> UpdatedEntries,
    bool HasUnreadableInputs);
}
