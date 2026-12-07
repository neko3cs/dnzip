using System.Buffers.Binary;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using Shouldly;

namespace DnZip.Tests
{
  public sealed class ZipEntryMetadataTests : IDisposable
  {
    private readonly TestWorkspace _workspace = new();

    [Fact]
    public void CreateArchive_ShouldUseUnicodeFlagOnlyForNonAsciiNamesAndRecordUtcModificationTime()
    {
      var ascii = Path.Combine(_workspace.RootPath, "a.txt");
      var japanese = Path.Combine(_workspace.RootPath, "日本語.txt");
      var directory = _workspace.CreateSourceDirectory("資料");
      var asciiTime = new DateTimeOffset(2025, 6, 7, 8, 9, 11, 125, TimeSpan.Zero);
      var japaneseTime = asciiTime.AddSeconds(4);
      var directoryTime = asciiTime.AddSeconds(6);
      var text = "日本語の内容";
      File.WriteAllText(ascii, "ascii");
      File.WriteAllText(japanese, text);
      File.SetLastWriteTimeUtc(ascii, asciiTime.UtcDateTime);
      File.SetLastWriteTimeUtc(japanese, japaneseTime.UtcDateTime);
      Directory.SetLastWriteTimeUtc(directory.FullName, directoryTime.UtcDateTime);

      var output = new FileInfo(Path.Combine(_workspace.RootPath, "metadata.zip"));
      new ZipArchiveService().CreateArchive(output, [
        new ArchiveSource(new FileInfo(ascii), "a.txt"),
        new ArchiveSource(new FileInfo(japanese), "日本語.txt"),
        new ArchiveSource(directory, "資料")
      ], recursePaths: false, getPassword: () => string.Empty, noDirEntries: false);

      using var stream = output.OpenRead();
      using var archive = new ZipFile(stream, leaveOpen: true);
      var japaneseEntry = archive.GetEntry("日本語.txt");
      VerifyHeaders(stream, archive.GetEntry("a.txt"), unicode: false, asciiTime);
      VerifyHeaders(stream, japaneseEntry, unicode: true, japaneseTime);
      VerifyHeaders(stream, archive.GetEntry("資料/"), unicode: true, directoryTime);

      using var reader = new StreamReader(archive.GetInputStream(japaneseEntry), Encoding.UTF8);
      reader.ReadToEnd().ShouldBe(text);
    }

    [Theory]
    [InlineData(-1L, true)]
    [InlineData(2147483647L, true)]
    [InlineData(2147483648L, false)]
    public void CreateArchive_ShouldEncodeOnlyTimestampsWithinSignedUnixRange(long seconds, bool expected)
    {
      var input = new FileInfo(Path.Combine(_workspace.RootPath, "time.txt"));
      File.WriteAllText(input.FullName, "timestamp");
      File.SetLastWriteTimeUtc(input.FullName, DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.AddMilliseconds(500));
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "time.zip"));

      new ZipArchiveService().CreateArchive(output, [new ArchiveSource(input, input.Name)],
        recursePaths: false, getPassword: () => string.Empty, noDirEntries: false);

      using var archive = new ZipFile(output.FullName);
      using var extra = new ZipExtraData(archive[0].ExtraData);
      extra.Find(0x5455).ShouldBe(expected);
      if (expected)
      {
        extra.ReadByte().ShouldBe(1);
        extra.ReadInt().ShouldBe((int)seconds);
      }
    }

    public void Dispose() => _workspace.Dispose();

    private static void VerifyHeaders(Stream stream, ZipEntry entry, bool unicode, DateTimeOffset modified)
    {
      const int unicodeFlag = 0x0800;
      entry.IsUnicodeText.ShouldBe(unicode);
      VerifyTimestamp(entry.ExtraData, modified);

      stream.Position = entry.Offset;
      Span<byte> localHeader = stackalloc byte[30];
      stream.ReadExactly(localHeader);
      BinaryPrimitives.ReadUInt32LittleEndian(localHeader).ShouldBe(0x04034B50u);
      var flags = BinaryPrimitives.ReadUInt16LittleEndian(localHeader[6..]);
      (flags & unicodeFlag).ShouldBe(unicode ? unicodeFlag : 0);
      var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(localHeader[26..]);
      var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(localHeader[28..]);
      var name = new byte[nameLength];
      stream.ReadExactly(name);
      name.ShouldBe(Encoding.UTF8.GetBytes(entry.Name));
      var extra = new byte[extraLength];
      stream.ReadExactly(extra);
      VerifyTimestamp(extra, modified);
    }

    private static void VerifyTimestamp(byte[] extraData, DateTimeOffset modified)
    {
      using var extra = new ZipExtraData(extraData);
      extra.Find(0x5455).ShouldBeTrue();
      extra.ValueLength.ShouldBe(5);
      extra.ReadByte().ShouldBe(1);
      extra.ReadInt().ShouldBe((int)modified.ToUnixTimeSeconds());
    }
  }
}
