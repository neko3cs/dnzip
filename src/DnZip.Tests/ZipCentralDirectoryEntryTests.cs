using System.Buffers.Binary;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using Shouldly;

namespace DnZip.Tests
{
  public sealed class ZipCentralDirectoryEntryTests
  {
    [Theory]
    [InlineData(0, false, false, false)]
    [InlineData(1, false, false, false)]
    [InlineData(4294967294L, false, false, false)]
    [InlineData(4294967295L, false, false, false)]
    [InlineData(4294967296L, false, true, false)]
    [InlineData(4294967297L, false, false, true)]
    [InlineData(4294967298L, false, true, true)]
    [InlineData(30, true, false, false)]
    [InlineData(4294967299L, true, true, true)]
    public void Write_ShouldPreserveEntryMetadataAndRelocateStandardAndZip64Offsets(
      long newOffset, bool oldZip64Offset, bool expandedSize, bool compressedSize)
    {
      var record = CreateCentralRecord(oldZip64Offset, expandedSize, compressedSize);
      var entry = new ZipCentralDirectoryEntry("file.txt", 20, 7, record);
      using var output = new MemoryStream();

      entry.Write(output, newOffset);

      var bytes = output.ToArray();
      var header = bytes.AsSpan(0, ZipCentralDirectoryEntry.HeaderSize);
      var usesZip64Offset = oldZip64Offset || newOffset >= uint.MaxValue;
      BinaryPrimitives.ReadUInt32LittleEndian(header[42..]).ShouldBe(usesZip64Offset ? uint.MaxValue : (uint)newOffset);
      BinaryPrimitives.ReadUInt16LittleEndian(header[6..]).ShouldBe((ushort)(usesZip64Offset ? 45 : 20));
      BinaryPrimitives.ReadUInt32LittleEndian(header[20..]).ShouldBe(compressedSize ? uint.MaxValue : 7u);
      BinaryPrimitives.ReadUInt32LittleEndian(header[24..]).ShouldBe(expandedSize ? uint.MaxValue : 13u);
      Encoding.ASCII.GetString(bytes.AsSpan(46, 8)).ShouldBe("file.txt");
      Encoding.ASCII.GetString(bytes.AsSpan(bytes.Length - 3)).ShouldBe("end");
      var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[30..]);
      extraLength.ShouldBe((ushort)(6 + (usesZip64Offset || expandedSize || compressedSize
        ? 4 + 8 * ((usesZip64Offset ? 1 : 0) + (expandedSize ? 1 : 0) + (compressedSize ? 1 : 0))
        : 0)));
      using var extra = new ZipExtraData(bytes.AsSpan(54, extraLength).ToArray());
      extra.Find(0x1234).ShouldBeTrue();
      extra.ReadShort().ShouldBe(0x5040);
      extra.Find(1).ShouldBe(usesZip64Offset || expandedSize || compressedSize);
      if (expandedSize) extra.ReadLong().ShouldBe(13);
      if (compressedSize) extra.ReadLong().ShouldBe(7);
      if (usesZip64Offset) extra.ReadLong().ShouldBe(newOffset);
    }

    [Theory]
    [InlineData(0, false, 20, 20)]
    [InlineData(4294967294L, false, 20, 20)]
    [InlineData(4294967295L, false, 20, 45)]
    [InlineData(4294967295L, false, 63, 63)]
    [InlineData(4294967295L, true, 28, 28)]
    public void CopyLocalRecord_ShouldUpdateOnlyVersionWhenItNeedsANewZip64Offset(
      long position, bool oldZip64Offset, ushort oldVersion, ushort expectedVersion)
    {
      var data = CreateLocalRecord(8, 2, 3, 7);
      BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), oldVersion);
      var entry = new ZipCentralDirectoryEntry("file.txt", 8, 7, CreateCentralRecord(oldZip64Offset, false, false));
      using var input = new MemoryStream(data);
      using var output = new OffsetMemoryStream(position);

      entry.CopyLocalRecord(input, output, data.Length, new byte[11]);

      var expected = data[8..];
      BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(4), expectedVersion);
      output.ToArray().ShouldBe(expected);
    }

    [Fact]
    public void CopyLocalRecord_ShouldReportReadErrorWhenSourceEndsBeforeRecord()
    {
      var data = CreateLocalRecord(8, 2, 3, 7);
      var entry = new ZipCentralDirectoryEntry("file.txt", 8, 7, CreateCentralRecord(false, false, false));
      using var input = new MemoryStream(data[..^1]);
      using var output = new MemoryStream();

      var error = Should.Throw<ArchiveOperationException>(() =>
        entry.CopyLocalRecord(input, output, data.Length, new byte[11]));

      error.ExitCode.ShouldBe(ZipExitCode.ReadError);
      error.Message.ShouldContain(entry.Name);
      error.InnerException.ShouldBeOfType<EndOfStreamException>();
    }

    [Fact]
    public void Write_ShouldRejectSaturatedOffsetWithNoZip64ExtraField()
    {
      var record = CreateCentralRecord(false, false, false);
      BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(42), uint.MaxValue);
      var entry = new ZipCentralDirectoryEntry("file.txt", 8, 7, record);
      using var output = new MemoryStream();

      Should.Throw<ZipException>(() => entry.Write(output, 29)).Message.ShouldBe("Missing ZIP64 entry offset.");
      output.Length.ShouldBe(0);
    }

    [Theory]
    [InlineData(7, 45, true)]
    [InlineData(8, 45, false)]
    [InlineData(-1, 45, false)]
    [InlineData(7, 44, false)]
    public void ValidateLocalRecord_ShouldCheckTheFullHeaderAndDataRange(long payloadSize, long end, bool valid)
    {
      var entry = new ZipCentralDirectoryEntry("file.txt", 3, payloadSize, CreateCentralRecord(false, false, false));
      using var input = new MemoryStream(CreateLocalRecord(3, 2, 3, 8));

      if (valid)
      {
        Should.NotThrow(() => entry.ValidateLocalRecord(input, end));
      }
      else
      {
        Should.Throw<ZipException>(() => entry.ValidateLocalRecord(input, end));
      }
    }

    private static byte[] CreateCentralRecord(bool zip64Offset, bool expandedSize, bool compressedSize)
    {
      using var extra = new ZipExtraData();
      extra.AddEntry(0x1234, [0x40, 0x50]);
      if (zip64Offset || expandedSize || compressedSize)
      {
        extra.StartNewEntry();
        if (expandedSize) extra.AddLeLong(13);
        if (compressedSize) extra.AddLeLong(7);
        if (zip64Offset) extra.AddLeLong(20);
        extra.AddNewEntry(1);
      }

      var record = new byte[46 + 8 + extra.Length + 3];
      BinaryPrimitives.WriteUInt32LittleEndian(record, 0x02014b50);
      BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), (ushort)(zip64Offset ? 45 : 20));
      BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(20), compressedSize ? uint.MaxValue : 7);
      BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(24), expandedSize ? uint.MaxValue : 13);
      BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(28), 8);
      BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(30), (ushort)extra.Length);
      BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(32), 3);
      BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(42), zip64Offset ? uint.MaxValue : 20);
      "file.txt"u8.CopyTo(record.AsSpan(46));
      extra.GetEntryData().CopyTo(record, 54);
      "end"u8.CopyTo(record.AsSpan(record.Length - 3));
      return record;
    }

    private static byte[] CreateLocalRecord(int offset, ushort nameLength, ushort extraLength, int payloadLength)
    {
      var data = new byte[offset + 30 + nameLength + extraLength + payloadLength];
      new Random(17).NextBytes(data);
      var header = data.AsSpan(offset, 30);
      BinaryPrimitives.WriteUInt32LittleEndian(header, 0x04034b50);
      BinaryPrimitives.WriteUInt16LittleEndian(header[26..], nameLength);
      BinaryPrimitives.WriteUInt16LittleEndian(header[28..], extraLength);
      return data;
    }
  }
}
