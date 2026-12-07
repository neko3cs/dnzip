using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;

namespace DnZip
{
  internal sealed class ZipCentralDirectory
  {
    private const uint EndSignature = 0x06054b50;
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const int EndSize = 22;
    private const int Zip64EndSize = 56;
    private const int Zip64LocatorSize = 20;

    private readonly Stream _source;
    private readonly List<ZipCentralDirectoryEntry> _entries;
    private readonly Dictionary<long, long> _recordEnds;
    private readonly byte[] _comment;

    internal ZipCentralDirectory(Stream source, StringCodec codec)
    {
      _source = source;
      using var archive = new ZipFile(source, leaveOpen: true, codec);

      var (endOffset, end) = ReadEndRecord(source);
      _comment = end[EndSize..];
      var (directoryEnd, directorySize, directoryOffset) = ReadDirectoryLocation(source, endOffset, end);
      var directoryStart = directoryEnd - directorySize;
      var archiveOffset = directoryStart - directoryOffset;
      if (directorySize < 0 || directoryOffset < 0 || directoryStart < 0 || archiveOffset < 0 || directoryStart > source.Length)
      {
        throw new ZipException("Invalid ZIP central directory location.");
      }

      source.Position = directoryStart;
      _entries = new List<ZipCentralDirectoryEntry>(checked((int)archive.Count));
      Span<byte> header = stackalloc byte[ZipCentralDirectoryEntry.HeaderSize];
      foreach (ZipEntry entry in archive)
      {
        source.ReadExactly(header);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != CentralHeaderSignature)
        {
          throw new ZipException("Invalid ZIP central directory entry.");
        }

        var variableSize = BinaryPrimitives.ReadUInt16LittleEndian(header[28..])
          + BinaryPrimitives.ReadUInt16LittleEndian(header[30..])
          + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
        var localOffset = checked(archiveOffset + entry.Offset);
        if (source.Position + variableSize > directoryEnd || localOffset < archiveOffset || localOffset >= directoryStart)
        {
          throw new ZipException("ZIP entry falls outside the archive.");
        }

        var record = new byte[header.Length + variableSize];
        header.CopyTo(record);
        source.ReadExactly(record.AsSpan(header.Length));
        _entries.Add(new ZipCentralDirectoryEntry(entry.Name, localOffset, entry.CompressedSize, record));
      }

      var offsets = _entries.Select(entry => entry.LocalOffset).Append(directoryStart).Distinct().Order().ToArray();
      _recordEnds = new Dictionary<long, long>(offsets.Length - 1);
      for (var i = 1; i < offsets.Length; i++)
      {
        _recordEnds.Add(offsets[i - 1], offsets[i]);
      }

      foreach (var entry in _entries)
      {
        entry.ValidateLocalRecord(source, _recordEnds[entry.LocalOffset]);
      }
    }

    internal void Merge(Stream additions, Stream output, StringCodec codec)
    {
      ZipCentralDirectory newDirectory;
      try
      {
        newDirectory = new ZipCentralDirectory(additions, codec);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read the staged ZIP entries: {e.Message}", e);
      }
      var newNames = new HashSet<string>(newDirectory._entries.Select(entry => entry.Name), StringComparer.Ordinal);
      var directory = new List<(ZipCentralDirectoryEntry Entry, long Offset)>();
      var buffer = new byte[81920];

      // Copy local records as-is, including encrypted bytes and data descriptors.
      CopyLocalRecords(output, directory, buffer, newNames);
      newDirectory.CopyLocalRecords(output, directory, buffer, excludedNames: null);

      var directoryOffset = output.Position;
      foreach (var (entry, offset) in directory)
      {
        entry.Write(output, offset);
      }

      WriteEndRecord(output, directory.Count, directoryOffset, _comment);
    }

    internal ArchiveUpdateResult DescribeChanges(List<string> names)
    {
      var oldNames = new HashSet<string>(_entries.Select(entry => entry.Name), StringComparer.Ordinal);
      var added = new List<string>();
      var updated = new List<string>();
      foreach (var name in names)
      {
        (oldNames.Contains(name) ? updated : added).Add(name);
      }

      return new ArchiveUpdateResult(added, updated, false);
    }

    private void CopyLocalRecords(
      Stream output,
      List<(ZipCentralDirectoryEntry Entry, long Offset)> directory,
      byte[] buffer,
      HashSet<string>? excludedNames)
    {
      foreach (var entry in _entries)
      {
        if (excludedNames?.Contains(entry.Name) == true) continue;

        directory.Add((entry, output.Position));
        entry.CopyLocalRecord(_source, output, _recordEnds[entry.LocalOffset], buffer);
      }
    }

    private static (long Offset, byte[] Record) ReadEndRecord(Stream source)
    {
      var tail = new byte[(int)Math.Min(source.Length, EndSize + ushort.MaxValue)];
      var tailOffset = source.Length - tail.Length;
      source.Position = tailOffset;
      source.ReadExactly(tail);
      for (var index = tail.Length - EndSize; index >= 0; index--)
      {
        var candidate = tail.AsSpan(index);
        if (BinaryPrimitives.ReadUInt32LittleEndian(candidate) == EndSignature
          && BinaryPrimitives.ReadUInt16LittleEndian(candidate[20..]) == candidate.Length - EndSize)
        {
          return (tailOffset + index, candidate.ToArray());
        }
      }

      throw new ZipException("ZIP end record not found.");
    }

    private static (long End, long Size, long Offset) ReadDirectoryLocation(Stream source, long endOffset, byte[] end)
    {
      if (endOffset >= Zip64LocatorSize)
      {
        Span<byte> locator = stackalloc byte[Zip64LocatorSize];
        source.Position = endOffset - Zip64LocatorSize;
        source.ReadExactly(locator);
        if (BinaryPrimitives.ReadUInt32LittleEndian(locator) == Zip64LocatorSignature)
        {
          var zip64EndOffset = BinaryPrimitives.ReadInt64LittleEndian(locator[8..]);
          if (zip64EndOffset < 0 || zip64EndOffset > endOffset - Zip64LocatorSize - Zip64EndSize)
          {
            throw new ZipException("Invalid ZIP64 directory locator.");
          }

          Span<byte> zip64End = stackalloc byte[Zip64EndSize];
          source.Position = zip64EndOffset;
          source.ReadExactly(zip64End);
          if (BinaryPrimitives.ReadUInt32LittleEndian(zip64End) != Zip64EndSignature)
          {
            throw new ZipException("ZIP64 end record not found.");
          }

          return (zip64EndOffset, BinaryPrimitives.ReadInt64LittleEndian(zip64End[40..]),
            BinaryPrimitives.ReadInt64LittleEndian(zip64End[48..]));
        }
      }

      return (endOffset, BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(12)),
        BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(16)));
    }

    private static void WriteEndRecord(Stream output, int count, long directoryOffset, byte[] comment)
    {
      var directorySize = output.Position - directoryOffset;
      using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
      if (count >= ushort.MaxValue || directoryOffset >= uint.MaxValue || directorySize >= uint.MaxValue)
      {
        var zip64EndOffset = output.Position;
        writer.Write(Zip64EndSignature);
        writer.Write((long)(Zip64EndSize - 12));
        writer.Write((ushort)45);
        writer.Write((ushort)45);
        writer.Write(0);
        writer.Write(0);
        writer.Write((long)count);
        writer.Write((long)count);
        writer.Write(directorySize);
        writer.Write(directoryOffset);
        writer.Write(Zip64LocatorSignature);
        writer.Write(0);
        writer.Write(zip64EndOffset);
        writer.Write(1);
      }

      writer.Write(EndSignature);
      writer.Write(0);
      writer.Write((ushort)Math.Min(count, ushort.MaxValue));
      writer.Write((ushort)Math.Min(count, ushort.MaxValue));
      writer.Write((uint)Math.Min(directorySize, uint.MaxValue));
      writer.Write((uint)Math.Min(directoryOffset, uint.MaxValue));
      writer.Write((ushort)comment.Length);
      writer.Write(comment);
    }
  }
}
