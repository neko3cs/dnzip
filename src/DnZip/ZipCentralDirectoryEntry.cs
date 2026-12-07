using System;
using System.Buffers.Binary;
using System.IO;
using ICSharpCode.SharpZipLib.Zip;

namespace DnZip
{
  internal sealed class ZipCentralDirectoryEntry(string name, long localOffset, long compressedSize, byte[] record)
  {
    internal const int HeaderSize = 46;
    private const int OffsetField = 42;
    private const int Zip64Tag = 1;
    private const ushort Zip64Version = 45;
    private const uint LocalHeaderSignature = 0x04034b50;
    private const int LocalHeaderSize = 30;

    internal string Name { get; } = name;
    internal long LocalOffset { get; } = localOffset;

    internal void ValidateLocalRecord(Stream source, long end)
    {
      source.Position = LocalOffset;
      Span<byte> header = stackalloc byte[LocalHeaderSize];
      source.ReadExactly(header);
      var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[26..]);
      var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
      var maxDataSize = end - LocalOffset - LocalHeaderSize - nameLength - extraLength;
      if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalHeaderSignature
        || compressedSize < 0 || compressedSize > maxDataSize)
      {
        throw new ZipException("Invalid ZIP local record.");
      }
    }

    internal void CopyLocalRecord(Stream source, Stream output, long end, byte[] buffer)
    {
      try
      {
        source.Position = LocalOffset;
      }
      catch (IOException e)
      {
        throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot seek to ZIP entry '{Name}': {e.Message}", e);
      }
      var remaining = end - LocalOffset;
      if (output.Position >= uint.MaxValue && ReadRecordedOffset() != uint.MaxValue)
      {
        Span<byte> header = stackalloc byte[LocalHeaderSize];
        ReadLocalData(source, header);
        SetZip64Version(header[4..]);
        output.Write(header);
        remaining -= header.Length;
      }

      while (remaining > 0)
      {
        var block = buffer.AsSpan(0, (int)Math.Min(remaining, buffer.Length));
        ReadLocalData(source, block);
        output.Write(block);
        remaining -= block.Length;
      }
    }

    private void ReadLocalData(Stream source, Span<byte> buffer)
    {
      try
      {
        source.ReadExactly(buffer);
      }
      catch (IOException e)
      {
        throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read ZIP entry '{Name}': {e.Message}", e);
      }
    }

    internal void Write(Stream output, long newOffset)
    {
      var header = record.AsSpan(0, HeaderSize);
      var recordedOffset = ReadRecordedOffset();
      if (recordedOffset != uint.MaxValue && newOffset < uint.MaxValue)
      {
        BinaryPrimitives.WriteUInt32LittleEndian(header[OffsetField..], (uint)newOffset);
        output.Write(record);
        return;
      }

      // ZIP64 fields are present only when the corresponding fixed-width field is saturated.
      var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
      var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[30..]);
      var extraStart = HeaderSize + nameLength;
      using var extra = new ZipExtraData(record.AsSpan(extraStart, extraLength).ToArray());
      var offsetIndex = 0;
      if (BinaryPrimitives.ReadUInt32LittleEndian(header[24..]) == uint.MaxValue) offsetIndex += sizeof(long);
      if (BinaryPrimitives.ReadUInt32LittleEndian(header[20..]) == uint.MaxValue) offsetIndex += sizeof(long);

      var hasZip64 = extra.Find(Zip64Tag);
      var valueLength = hasZip64 ? extra.ValueLength : 0;
      var slotLength = recordedOffset == uint.MaxValue ? sizeof(long) : 0;
      if (valueLength < offsetIndex + slotLength) throw new ZipException("Missing ZIP64 entry offset.");

      var value = new byte[valueLength + sizeof(long) - slotLength];
      if (hasZip64)
      {
        var oldValue = record.AsSpan(extraStart + extra.CurrentReadIndex, valueLength);
        oldValue[..offsetIndex].CopyTo(value);
        oldValue[(offsetIndex + slotLength)..].CopyTo(value.AsSpan(offsetIndex + sizeof(long)));
      }

      BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(offsetIndex), newOffset);
      extra.AddEntry(Zip64Tag, value);
      var extraBytes = extra.GetEntryData();
      BinaryPrimitives.WriteUInt16LittleEndian(header[30..], checked((ushort)extraBytes.Length));
      BinaryPrimitives.WriteUInt32LittleEndian(header[OffsetField..], uint.MaxValue);
      if (recordedOffset != uint.MaxValue) SetZip64Version(header[6..]);

      output.Write(record.AsSpan(0, extraStart));
      output.Write(extraBytes);
      output.Write(record.AsSpan(extraStart + extraLength));
    }

    private uint ReadRecordedOffset() => BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(OffsetField));

    private static void SetZip64Version(Span<byte> field)
    {
      var version = BinaryPrimitives.ReadUInt16LittleEndian(field);
      BinaryPrimitives.WriteUInt16LittleEndian(field, Math.Max(version, Zip64Version));
    }
  }
}
