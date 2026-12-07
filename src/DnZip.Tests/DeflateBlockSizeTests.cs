using Shouldly;

namespace DnZip.Tests
{
  public sealed class DeflateBlockSizeTests
  {
    [Theory]
    [InlineData(16, 1, 881)]
    [InlineData(19, 1, 3622)]
    [InlineData(16, 2, 1402)]
    [InlineData(17, 2, 2250)]
    [InlineData(18, 2, 3620)]
    public void GetEncodedSize_ShouldLimitHuffmanCodesForHighlySkewedLiteralCounts(
      int symbols, int secondCount, int expected)
    {
      // A single dynamic block measured with zlib's Huffman-only strategy.
      var block = new DeflateBlockSize();
      block.Reset();
      var count = 1;
      var nextCount = secondCount;
      for (var symbol = 0; symbol < symbols; symbol++)
      {
        for (var index = 0; index < count; index++)
        {
          block.AddLiteral((byte)(symbol * 13));
        }

        (count, nextCount) = (nextCount, count + nextCount);
      }

      block.GetEncodedSize().ShouldBe(expected);
    }

    [Theory]
    [InlineData(4095, 0, 1, 20000, false)]
    [InlineData(4096, 0, 1, 8193, false)]
    [InlineData(4096, 0, 1, 8194, true)]
    [InlineData(8192, 0, 1, 16386, true)]
    [InlineData(4096, 2047, 1, 20000, true)]
    [InlineData(4096, 2048, 1, 20000, false)]
    [InlineData(4096, 8, 32768, 8228, false)]
    [InlineData(4096, 8, 32768, 8230, true)]
    public void WouldFlushEarly_ShouldAccountForTokenBoundaryAndMatchBits(
      int tokens, int matches, int distance, int inputLength, bool expected)
    {
      var block = new DeflateBlockSize();
      block.Reset();
      for (var match = 0; match < matches; match++)
      {
        block.AddMatch(3, distance);
      }

      block.WouldFlushEarly(tokens, inputLength).ShouldBe(expected);
    }
  }
}
