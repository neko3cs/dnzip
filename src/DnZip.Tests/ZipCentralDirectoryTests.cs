using System.Buffers.Binary;
using System.IO;
using System.Linq;
using ICSharpCode.SharpZipLib.Zip;
using Shouldly;

namespace DnZip.Tests
{
  public sealed class ZipCentralDirectoryTests
  {
    [Fact]
    public void Merge_ShouldReadZip64AndPreserveCommentAndLocalRecords()
    {
      using var original = CreateArchive("original.bin", 42, "original comment");
      using var zip64Original = AddZip64EndRecord(original);
      using var additions = CreateArchive("added.bin", 19, "discarded comment");
      using var output = new MemoryStream();
      var directory = new ZipCentralDirectory(zip64Original, StringCodec.Default);

      directory.Merge(additions, output, StringCodec.Default);

      output.Position = 0;
      using var archive = new ZipFile(output, leaveOpen: true);
      archive.ZipFileComment.ShouldBe("original comment");
      archive.TestArchive(testData: true).ShouldBeTrue();
      archive.Cast<ZipEntry>().Select(entry => entry.Name).ShouldBe(["original.bin", "added.bin"]);
      using var originalData = archive.GetInputStream(archive.GetEntry("original.bin"));
      originalData.ReadByte().ShouldBe(42);
      using var addedData = archive.GetInputStream(archive.GetEntry("added.bin"));
      addedData.ReadByte().ShouldBe(19);
    }

    [Fact]
    public void Merge_ShouldWriteZip64LocatorWhenDirectoryStartsBeyondFourGiB()
    {
      const long start = (long)uint.MaxValue + 1024;
      using var original = CreateArchive("original.bin", 42, "saved");
      using var additions = CreateArchive("added.bin", 19, "");
      using var output = new OffsetMemoryStream(start);
      var directory = new ZipCentralDirectory(original, StringCodec.Default);

      directory.Merge(additions, output, StringCodec.Default);

      var bytes = output.ToArray();
      var footer = bytes.AsSpan(bytes.Length - 103);
      BinaryPrimitives.ReadUInt32LittleEndian(footer).ShouldBe(0x06064b50u);
      BinaryPrimitives.ReadInt64LittleEndian(footer[4..]).ShouldBe(44);
      BinaryPrimitives.ReadUInt16LittleEndian(footer[12..]).ShouldBe((ushort)45);
      BinaryPrimitives.ReadUInt16LittleEndian(footer[14..]).ShouldBe((ushort)45);
      BinaryPrimitives.ReadUInt64LittleEndian(footer[16..]).ShouldBe(0ul);
      BinaryPrimitives.ReadInt64LittleEndian(footer[24..]).ShouldBe(2);
      BinaryPrimitives.ReadInt64LittleEndian(footer[32..]).ShouldBe(2);
      var length = BinaryPrimitives.ReadInt64LittleEndian(footer[40..]);
      var offset = BinaryPrimitives.ReadInt64LittleEndian(footer[48..]);
      BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)(offset - start))).ShouldBe(0x02014b50u);
      BinaryPrimitives.ReadUInt32LittleEndian(footer[56..]).ShouldBe(0x07064b50u);
      BinaryPrimitives.ReadUInt32LittleEndian(footer[60..]).ShouldBe(0u);
      BinaryPrimitives.ReadInt64LittleEndian(footer[64..]).ShouldBe(offset + length);
      BinaryPrimitives.ReadUInt32LittleEndian(footer[72..]).ShouldBe(1u);
      BinaryPrimitives.ReadUInt32LittleEndian(footer[76..]).ShouldBe(0x06054b50u);
      BinaryPrimitives.ReadUInt32LittleEndian(footer[80..]).ShouldBe(0u);
      BinaryPrimitives.ReadUInt16LittleEndian(footer[84..]).ShouldBe((ushort)2);
      BinaryPrimitives.ReadUInt16LittleEndian(footer[86..]).ShouldBe((ushort)2);
      BinaryPrimitives.ReadUInt32LittleEndian(footer[88..]).ShouldBe((uint)length);
      BinaryPrimitives.ReadUInt32LittleEndian(footer[92..]).ShouldBe(uint.MaxValue);
      footer[98..].ToArray().ShouldBe("saved"u8.ToArray());
    }

    private static MemoryStream CreateArchive(string name, byte content, string comment)
    {
      var output = new MemoryStream();
      using var zip = new ZipOutputStream(output) { IsStreamOwner = false };
      zip.SetComment(comment);
      zip.PutNextEntry(new ZipEntry(name) { Size = 1 });
      zip.WriteByte(content);
      zip.CloseEntry();
      return output;
    }

    private static MemoryStream AddZip64EndRecord(MemoryStream source)
    {
      var archive = source.ToArray();
      const int commentSize = 16;
      var endOffset = archive.Length - 22 - commentSize;
      var end = archive.AsSpan(endOffset);
      var output = new MemoryStream();
      output.Write(archive.AsSpan(0, endOffset));
      using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
      writer.Write(0x06064b50u);
      writer.Write(44L);
      writer.Write((ushort)45);
      writer.Write((ushort)45);
      writer.Write(0);
      writer.Write(0);
      writer.Write(1L);
      writer.Write(1L);
      writer.Write((long)BinaryPrimitives.ReadUInt32LittleEndian(end[12..]));
      writer.Write((long)BinaryPrimitives.ReadUInt32LittleEndian(end[16..]));
      writer.Write(0x07064b50u);
      writer.Write(0);
      writer.Write((long)endOffset);
      writer.Write(1);
      BinaryPrimitives.WriteUInt16LittleEndian(end[8..], ushort.MaxValue);
      BinaryPrimitives.WriteUInt16LittleEndian(end[10..], ushort.MaxValue);
      BinaryPrimitives.WriteUInt32LittleEndian(end[12..], uint.MaxValue);
      BinaryPrimitives.WriteUInt32LittleEndian(end[16..], uint.MaxValue);
      output.Write(end);
      return output;
    }
  }
}
