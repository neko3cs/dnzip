using System;

namespace DnZip
{
  // Estimates a single block using Info-ZIP's Huffman ordering and the DEFLATE header format.
  internal sealed class DeflateBlockSize
  {
    private static readonly int[] LengthStarts =
      [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
    private static readonly int[] DistanceStarts =
      [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049,
        3073, 4097, 6145, 8193, 12289, 16385, 24577];
    private static readonly int[] HeaderOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private readonly int[] _literalCounts = new int[286];
    private readonly int[] _distanceCounts = new int[30];
    private int _matchCount;
    private int _lengthExtraBits;
    private int _distanceExtraBits;

    internal void Reset()
    {
      Array.Clear(_literalCounts);
      Array.Clear(_distanceCounts);
      _literalCounts[256] = 1;
      _matchCount = 0;
      _lengthExtraBits = 0;
      _distanceExtraBits = 0;
    }

    internal void AddLiteral(byte value) => _literalCounts[value]++;

    internal void AddMatch(int length, int distance)
    {
      var lengthCode = CodeForValue(LengthStarts, length);
      var distanceCode = CodeForValue(DistanceStarts, distance);
      _literalCounts[257 + lengthCode]++;
      _distanceCounts[distanceCode]++;
      _matchCount++;
      _lengthExtraBits += lengthCode == 28 ? 0 : Math.Max(0, lengthCode / 4 - 1);
      _distanceExtraBits += Math.Max(0, distanceCode / 2 - 1);
    }

    internal bool WouldFlushEarly(int tokens, int inputLength) =>
      tokens % 4096 == 0 && _matchCount < tokens / 2
      && tokens + (_matchCount * 5 + _distanceExtraBits) / 8 < inputLength / 2;

    internal int GetEncodedSize()
    {
      var fixedBits = _matchCount * 5;
      for (var symbol = 0; symbol < _literalCounts.Length; symbol++)
      {
        var width = symbol < 144 ? 8 : symbol < 256 ? 9 : symbol < 280 ? 7 : 8;
        fixedBits += _literalCounts[symbol] * width;
      }

      Span<int> literalLengths = stackalloc int[286];
      Span<int> distanceLengths = stackalloc int[30];
      Span<int> headerCounts = stackalloc int[19];
      Span<int> headerLengths = stackalloc int[19];
      headerCounts.Clear();
      var literalSymbols = BuildCodeLengths(_literalCounts, literalLengths, 15);
      var distanceSymbols = BuildCodeLengths(_distanceCounts, distanceLengths, 15);
      CountHeaderSymbols(literalLengths[..literalSymbols], headerCounts);
      CountHeaderSymbols(distanceLengths[..distanceSymbols], headerCounts);
      BuildCodeLengths(headerCounts, headerLengths, 7);

      var headerSymbols = HeaderOrder.Length;
      while (headerSymbols > 4 && headerLengths[HeaderOrder[headerSymbols - 1]] == 0) headerSymbols--;

      var dynamicBits = BitCount(_literalCounts, literalLengths) + BitCount(_distanceCounts, distanceLengths)
        + BitCount(headerCounts, headerLengths) + 14 + 3 * headerSymbols
        + 2 * headerCounts[16] + 3 * headerCounts[17] + 7 * headerCounts[18];
      return (Math.Min(fixedBits, dynamicBits) + _lengthExtraBits + _distanceExtraBits + 3 + 7) / 8;
    }

    private static int CodeForValue(int[] starts, int value)
    {
      var index = Array.BinarySearch(starts, value);
      return index >= 0 ? index : ~index - 1;
    }

    private static int BitCount(ReadOnlySpan<int> counts, ReadOnlySpan<int> lengths)
    {
      var bits = 0;
      for (var symbol = 0; symbol < counts.Length; symbol++)
      {
        bits += counts[symbol] * lengths[symbol];
      }

      return bits;
    }

    private static void CountHeaderSymbols(ReadOnlySpan<int> lengths, Span<int> counts)
    {
      var previous = -1;
      for (var start = 0; start < lengths.Length;)
      {
        var bits = lengths[start];
        var repeated = bits == previous;
        var limit = bits == 0 ? 138 : repeated ? 6 : 7;
        var end = start + 1;
        while (end < lengths.Length && end - start < limit && lengths[end] == bits) end++;

        var run = end - start;
        if (run < (bits == 0 || repeated ? 3 : 4))
        {
          counts[bits] += run;
        }
        else if (bits == 0)
        {
          counts[run <= 10 ? 17 : 18]++;
        }
        else
        {
          if (!repeated) counts[bits]++;
          counts[16]++;
        }

        previous = bits;
        start = end;
      }
    }

    private static int BuildCodeLengths(ReadOnlySpan<int> counts, Span<int> lengths, int maxLength)
    {
      var leaves = counts.Length;
      Span<int> weights = stackalloc int[2 * leaves];
      Span<int> depths = stackalloc int[2 * leaves];
      Span<int> parents = stackalloc int[2 * leaves];
      Span<int> removalOrder = stackalloc int[2 * leaves];
      Span<int> heap = stackalloc int[leaves + 1];
      counts.CopyTo(weights);
      depths.Clear();
      lengths.Clear();
      var size = 0;
      var largest = -1;
      for (var symbol = 0; symbol < leaves; symbol++)
      {
        if (counts[symbol] != 0) heap[++size] = largest = symbol;
      }

      while (size < 2)
      {
        var symbol = largest < 2 ? ++largest : 0;
        weights[symbol] = 1;
        heap[++size] = symbol;
      }

      for (var index = size / 2; index > 0; index--)
      {
        MoveDown(heap, size, index, weights, depths);
      }

      var nextNode = leaves;
      var removed = 0;
      while (size > 1)
      {
        var first = heap[1];
        heap[1] = heap[size--];
        MoveDown(heap, size, 1, weights, depths);
        var second = heap[1];
        removalOrder[removed++] = first;
        removalOrder[removed++] = second;
        weights[nextNode] = weights[first] + weights[second];
        depths[nextNode] = 1 + Math.Max(depths[first], depths[second]);
        parents[first] = parents[second] = nextNode;
        heap[1] = nextNode++;
        MoveDown(heap, size, 1, weights, depths);
      }

      var overflow = 0;
      Span<int> lengthCounts = stackalloc int[maxLength + 1];
      lengthCounts.Clear();
      depths[heap[1]] = 0;
      for (var index = removed - 1; index >= 0; index--)
      {
        var node = removalOrder[index];
        var bits = depths[parents[node]] + 1;
        if (bits > maxLength)
        {
          bits = maxLength;
          overflow++;
        }

        depths[node] = bits;
        if (node >= leaves) continue;

        lengths[node] = bits;
        lengthCounts[bits]++;
      }

      if (overflow > 0) LimitCodeLengths(lengths, lengthCounts, removalOrder[..removed], maxLength, overflow);
      return largest + 1;
    }

    private static void MoveDown(Span<int> heap, int size, int index, ReadOnlySpan<int> weights, ReadOnlySpan<int> depths)
    {
      var node = heap[index];
      while (index * 2 <= size)
      {
        var child = index * 2;
        if (child < size && ComesFirst(heap[child + 1], heap[child], weights, depths)) child++;
        if (ComesFirst(node, heap[child], weights, depths)) break;

        heap[index] = heap[child];
        index = child;
      }

      heap[index] = node;
    }

    private static bool ComesFirst(int left, int right, ReadOnlySpan<int> weights, ReadOnlySpan<int> depths) =>
      weights[left] < weights[right] || (weights[left] == weights[right] && depths[left] <= depths[right]);

    private static void LimitCodeLengths(
      Span<int> lengths, Span<int> counts, ReadOnlySpan<int> removalOrder, int maxLength, int overflow)
    {
      while (overflow > 0)
      {
        var bits = maxLength - 1;
        while (counts[bits] == 0) bits--;
        counts[bits]--;
        counts[bits + 1] += 2;
        counts[maxLength]--;
        overflow -= 2;
      }

      var index = 0;
      for (var bits = maxLength; bits > 0; bits--)
      {
        for (var left = counts[bits]; left > 0; left--)
        {
          while (removalOrder[index] >= lengths.Length) index++;
          lengths[removalOrder[index++]] = bits;
        }
      }
    }
  }
}
