using System;
using System.IO;
using ICSharpCode.SharpZipLib.Zip;

namespace DnZip
{
  internal sealed class ZipEntryCompression
  {
    private const int WindowSize = 32768;
    private const int MinMatch = 3;
    private const int MaxMatch = 258;
    private const int MaxDistance = WindowSize - MaxMatch - MinMatch - 1;
    private const int FullBlock = WindowSize - 1;

    internal const int DeflateLevel = 6;
    // Beyond this range the first block can no longer be retained in the two-window input buffer.
    internal const int MaximumProbeSize = WindowSize + MaxDistance;

    private readonly DeflateBlockSize _block = new();
    private int[]? _heads;
    private int[]? _previous;

    internal static bool HasStoredSuffix(string entryPath) =>
      Path.GetExtension(entryPath) is ".Z" or ".zip" or ".zoo" or ".arc" or ".lzh" or ".arj";

    internal CompressionMethod SelectForBufferedFile(byte[] buffer, int size)
    {
      if (size < 5) return CompressionMethod.Stored;

      var deflatedSize = GetSingleBlockSize(buffer.AsSpan(0, size));
      return deflatedSize.HasValue && deflatedSize.Value >= size
        ? CompressionMethod.Stored
        : CompressionMethod.Deflated;
    }

    internal int? GetSingleBlockSize(ReadOnlySpan<byte> data)
    {
      // Info-ZIP can choose Stored only before its first Deflate block is flushed.
      _block.Reset();
      return FitsInSingleBlock(data) ? _block.GetEncodedSize() : null;
    }

    private bool FitsInSingleBlock(ReadOnlySpan<byte> data)
    {
      var heads = _heads ??= new int[WindowSize];
      var previous = _previous ??= new int[MaximumProbeSize];
      Array.Clear(heads);
      var position = 0;
      var tokens = 0;
      var pendingMatch = (Length: MinMatch - 1, Distance: 0);
      var hasPending = false;
      while (position < data.Length)
      {
        var consumed = position;
        var previousMatch = pendingMatch;
        var candidate = Insert(data, position, heads, previous);
        pendingMatch = FindMatch(data, position, candidate, previousMatch.Length, previous);
        if (previousMatch.Length >= MinMatch && pendingMatch.Length <= previousMatch.Length)
        {
          _block.AddMatch(previousMatch.Length, previousMatch.Distance);
          var end = position + previousMatch.Length - 1;
          while (++position < end)
          {
            Insert(data, position, heads, previous);
          }

          pendingMatch = (MinMatch - 1, 0);
          hasPending = false;
        }
        else
        {
          position++;
          if (!hasPending)
          {
            hasPending = true;
            continue;
          }

          _block.AddLiteral(data[consumed - 1]);
        }

        if (++tokens == FullBlock || _block.WouldFlushEarly(tokens, consumed)) return false;
      }

      if (hasPending) _block.AddLiteral(data[^1]);
      return true;
    }

    private static int Insert(ReadOnlySpan<byte> data, int position, int[] heads, int[] previous)
    {
      if (data.Length - position < MinMatch) return 0;

      var hash = ((data[position] << 10) ^ (data[position + 1] << 5) ^ data[position + 2]) & (WindowSize - 1);
      var candidate = heads[hash];
      previous[position] = candidate;
      heads[hash] = position;
      return candidate;
    }

    private static (int Length, int Distance) FindMatch(
      ReadOnlySpan<byte> data, int position, int candidate, int previousMatch, int[] previous)
    {
      // These search bounds are the level-6 parameters of the Info-ZIP 3.0 matcher.
      if (previousMatch >= 16) return (MinMatch - 1, 0);

      var limit = Math.Min(MaxMatch, data.Length - position);
      var bestLength = previousMatch;
      var bestPosition = 0;
      var remaining = previousMatch >= 8 ? 32 : 128;
      for (; candidate > 0 && position - candidate <= MaxDistance && remaining-- > 0; candidate = previous[candidate])
      {
        var length = 0;
        while (length < limit && data[candidate + length] == data[position + length])
        {
          length++;
        }

        if (length <= bestLength) continue;

        bestLength = length;
        bestPosition = candidate;
        if (length >= Math.Min(128, limit)) break;
      }

      return bestPosition == 0 || (bestLength == MinMatch && position - bestPosition > 4096)
        ? (MinMatch - 1, 0)
        : (bestLength, position - bestPosition);
    }
  }
}
