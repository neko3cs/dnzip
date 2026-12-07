using ICSharpCode.SharpZipLib.Zip;
using Shouldly;

namespace DnZip.Tests
{
  public sealed class ZipEntryCompressionTests
  {
    [Fact]
    public void GetSingleBlockSize_ShouldMatchInfoZipForFixedAndDynamicTrees()
    {
      var lengths = new[] { 19, 35, 55, 92, 191, 509, 997 };
      var alphabets = new[] { 1, 2, 3, 4, 5, 8, 12, 16, 24, 32, 64, 96, 128, 160, 192, 224, 256 };
      // Measured with Info-ZIP 3.0 at level 6. Zero represents an entry it stored.
      int[][] expectedSizes =
      [
        [5, 5, 6, 6, 6, 8, 11],
        [12, 19, 24, 35, 57, 116, 199],
        [18, 21, 32, 45, 73, 161, 298],
        [0, 27, 34, 48, 83, 198, 358],
        [0, 26, 34, 48, 86, 215, 401],
        [0, 30, 40, 53, 97, 244, 478],
        [0, 33, 42, 58, 108, 269, 521],
        [0, 0, 46, 63, 117, 285, 552],
        [0, 0, 52, 71, 132, 320, 612],
        [0, 0, 0, 77, 143, 344, 651],
        [0, 0, 0, 91, 170, 408, 776],
        [0, 0, 0, 0, 187, 447, 851],
        [0, 0, 0, 0, 0, 479, 905],
        [0, 0, 0, 0, 0, 505, 950],
        [0, 0, 0, 0, 0, 0, 986],
        [0, 0, 0, 0, 0, 0, 0],
        [0, 0, 0, 0, 0, 0, 0],
      ];

      var compression = new ZipEntryCompression();
      for (var row = 0; row < alphabets.Length; row++)
      {
        for (var column = 0; column < lengths.Length; column++)
        {
          var length = lengths[column];
          var sample = CreateSample(length, alphabets[row], column);
          var expected = expectedSizes[row][column];
          if (expected == 0)
          {
            compression.SelectForBufferedFile(sample, length).ShouldBe(CompressionMethod.Stored);
          }
          else
          {
            compression.GetSingleBlockSize(sample).ShouldBe(expected, $"alphabet {alphabets[row]}, length {length}");
          }
        }
      }
    }

    private static byte[] CreateSample(int length, int alphabet, int variant)
    {
      var state = (uint)(alphabet * 317 + variant * 101);
      var sample = new byte[length];
      for (var index = 0; index < sample.Length; index++)
      {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        sample[index] = (byte)((state % alphabet + variant * 37) % 256);
      }

      return sample;
    }
  }
}
