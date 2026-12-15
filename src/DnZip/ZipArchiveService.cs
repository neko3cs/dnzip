using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using ICSharpCode.SharpZipLib.Checksum;
using ICSharpCode.SharpZipLib.Zip;

namespace DnZip
{
  public sealed class ZipArchiveService : IArchiveService
  {
    public ArchiveUpdateResult CreateArchive(
      FileInfo archiveFile,
      IReadOnlyList<ArchiveSource> sources,
      bool recursePaths,
      Func<string> getPassword,
      bool noDirEntries,
      Action<string>? reportUnreadable = null
    )
    {
      var archivePath = archiveFile.FullName;
      var lockPath = OperatingSystem.IsWindows() ? archivePath.ToUpperInvariant() : archivePath;
      var lockName = "DnZip-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lockPath)));
      using var archiveLock = new Mutex(initiallyOwned: false, lockName);
      try
      {
        archiveLock.WaitOne();
      }
      catch (AbandonedMutexException)
      {
        // Inspect the destination after taking ownership from an interrupted writer.
      }

      try
      {
        var skippedInput = false;
        void SkipUnreadable(string path)
        {
          skippedInput = true;
          reportUnreadable?.Invoke(path);
        }

        var entries = ResolveEntries(sources, recursePaths, noDirEntries, archivePath, SkipUnreadable);
        if (entries.Count == 0 && !skippedInput) return new ArchiveUpdateResult([], [], false);

        var result = WriteArchive(archiveFile, entries, getPassword(), SkipUnreadable);
        return result with { HasUnreadableInputs = skippedInput };
      }
      finally
      {
        archiveLock.ReleaseMutex();
      }
    }

    public void CreateStreamArchive(Stream input, Stream output)
    {
      var codec = CreateStringCodec();
      var buffer = new byte[81920];
      var zipStream = new ZipOutputStream(output, codec) { IsStreamOwner = false, NameTransform = null };
      var finished = false;
      try
      {
        try
        {
          zipStream.SetLevel(ZipEntryCompression.DeflateLevel);
          var entry = CreateEntry("-", DateTime.UtcNow);
          zipStream.PutNextEntry(entry);

          while (true)
          {
            int count;
            try
            {
              count = input.Read(buffer, 0, buffer.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
              throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read standard input: {e.Message}", e);
            }

            if (count == 0) break;
            zipStream.Write(buffer, 0, count);
          }

          zipStream.Finish();
          output.Flush();
          finished = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ZipException)
        {
          throw new ArchiveOperationException(ZipExitCode.WriteError, $"Cannot write ZIP archive to standard output: {e.Message}", e);
        }
      }
      finally
      {
        try
        {
          zipStream.Dispose();
        }
        catch (Exception e) when (!finished && e is (IOException or UnauthorizedAccessException or ZipException))
        {
          // Discarding an unfinished ZIP must preserve the original error.
        }
      }
    }

    private static StringCodec CreateStringCodec() =>
      StringCodec.FromCodePage(Encoding.GetEncoding("Shift_JIS").CodePage)
        .WithZipCryptoEncoding(Encoding.UTF8);

    private static ArchiveUpdateResult WriteArchive(
      FileInfo archiveFile,
      List<ArchiveSource> entries,
      string password,
      Action<string> skipUnreadable)
    {
      var archivePath = archiveFile.FullName;
      var directoryPath = archiveFile.DirectoryName!;
      if (!Directory.Exists(directoryPath) || Directory.Exists(archivePath))
      {
        throw new ArchiveOperationException(ZipExitCode.OutputError, $"Cannot create output archive '{archivePath}'. Check the output path and its parent directory.");
      }

      var codec = CreateStringCodec();
      using var existing = OpenExistingArchive(archivePath);
      var existingDirectory = existing is null ? null : ReadExistingDirectory(existing, codec);
      if (existingDirectory is not null && entries.Count == 0) return new ArchiveUpdateResult([], [], false);

      var staged = OpenTemporaryFile(directoryPath, archivePath, isOutput: true);
      var temporaryPath = staged.Name;
      try
      {
        List<string> names;
        try
        {
          using (staged)
          {
            if (existingDirectory is null)
            {
              names = WriteEntries(staged, entries, codec, password, skipUnreadable, directoryPath, archivePath);
            }
            else
            {
              using var additions = OpenTemporaryFile(directoryPath, archivePath, isOutput: false);
              names = WriteEntries(additions, entries, codec, password, skipUnreadable, directoryPath, archivePath);
              if (names.Count == 0) return new ArchiveUpdateResult([], [], false);
              existingDirectory.Merge(additions, staged, codec);
            }

            staged.Flush(flushToDisk: true);
          }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ZipException)
        {
          throw new ArchiveOperationException(ZipExitCode.WriteError, $"Cannot write ZIP archive '{archivePath}': {e.Message}", e);
        }

        PublishArchive(existing, temporaryPath, archivePath);
        return existingDirectory is null
          ? new ArchiveUpdateResult(names, [], false)
          : existingDirectory.DescribeChanges(names);
      }
      finally
      {
        try
        {
          File.Delete(temporaryPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
          throw new ArchiveOperationException(ZipExitCode.TemporaryFileError, $"Cannot remove temporary ZIP file '{temporaryPath}': {e.Message}", e);
        }
      }
    }

    private static FileStream? OpenExistingArchive(string archivePath)
    {
      try
      {
        return File.Exists(archivePath) ? File.OpenRead(archivePath) : null;
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read existing ZIP archive '{archivePath}': {e.Message}", e);
      }
    }

    private static FileStream OpenTemporaryFile(string directoryPath, string archivePath, bool isOutput)
    {
      var path = Path.Combine(directoryPath, $".dnzip-{Guid.NewGuid():N}.tmp");
      try
      {
        return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
          bufferSize: 4096, isOutput ? FileOptions.None : FileOptions.DeleteOnClose);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        if (isOutput && e is (UnauthorizedAccessException or DirectoryNotFoundException or PathTooLongException))
        {
          throw new ArchiveOperationException(ZipExitCode.OutputError, $"Cannot create output archive '{archivePath}': {e.Message}", e);
        }

        throw new ArchiveOperationException(ZipExitCode.TemporaryFileError, $"Cannot create a temporary ZIP file for '{archivePath}': {e.Message}", e);
      }
    }

    private static void PublishArchive(FileStream? existing, string temporaryPath, string archivePath)
    {
      try
      {
        if (existing is not null)
        {
          if (!OperatingSystem.IsWindows())
          {
            File.SetUnixFileMode(temporaryPath, File.GetUnixFileMode(archivePath));
          }

          existing.Dispose(); // Close the read handle before replacing the ZIP on Windows.
          File.Replace(temporaryPath, archivePath, destinationBackupFileName: null);
        }
        else
        {
          File.Move(temporaryPath, archivePath);
        }
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
      {
        throw new ArchiveOperationException(ZipExitCode.OutputError, $"Cannot create or replace output archive '{archivePath}': {e.Message}", e);
      }
    }

    private static ZipCentralDirectory ReadExistingDirectory(FileStream source, StringCodec codec)
    {
      try
      {
        return new ZipCentralDirectory(source, codec);
      }
      catch (Exception e) when (e is ZipException or EndOfStreamException or OverflowException or ArgumentOutOfRangeException)
      {
        throw new ArchiveOperationException(ZipExitCode.InvalidArchive, $"Existing output '{source.Name}' is not a valid ZIP archive.", e);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read existing ZIP archive '{source.Name}': {e.Message}", e);
      }
    }

    private static List<string> WriteEntries(
      Stream output,
      List<ArchiveSource> entries,
      StringCodec codec,
      string password,
      Action<string> skipUnreadable,
      string directoryPath,
      string archivePath)
    {
      var names = new List<string>();
      var buffer = new byte[81920];
      var compression = new ZipEntryCompression();
      using var compressedBuffer = new MemoryStream();
      var zipStream = new ZipOutputStream(output, codec) { IsStreamOwner = false, NameTransform = null };
      var finished = false;
      try
      {
        if (!string.IsNullOrEmpty(password))
        {
          zipStream.Password = password;
        }

        zipStream.SetLevel(ZipEntryCompression.DeflateLevel);
        foreach (var entry in entries)
        {
          if (entry.Source is FileInfo file)
          {
            using var input = OpenInputFile(file);
            if (input is null)
            {
              skipUnreadable(entry.InputPath);
              continue;
            }

            AddFileEntry(zipStream, input, file, entry.EntryPath, buffer, compression, compressedBuffer,
              () => OpenTemporaryFile(directoryPath, archivePath, isOutput: false));
          }
          else if (entry.Source is DirectoryInfo directory)
          {
            AddDirectoryMarkerEntry(zipStream, directory, entry.EntryPath);
          }

          names.Add(entry.EntryPath);
        }

        zipStream.Finish();
        finished = true;
        return names;
      }
      finally
      {
        try
        {
          zipStream.Dispose();
        }
        catch (Exception e) when (!finished && e is (IOException or ZipException))
        {
          // Discarding an unfinished ZIP must preserve the original error.
        }
      }
    }

    private static List<ArchiveSource> ResolveEntries(
      IReadOnlyList<ArchiveSource> sources,
      bool recursePaths,
      bool noDirEntries,
      string archivePath,
      Action<string> skipUnreadable
    )
    {
      var inputPathsByName = new Dictionary<string, (string Path, bool IsExplicit)>(StringComparer.Ordinal);
      var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
      var archiveIdentity = File.Exists(archivePath) ? FileIdentity.Read(archivePath) : null;
      var entries = new List<ArchiveSource>();
      foreach (var source in sources)
      {
        foreach (var (entry, isExplicit) in EnumerateEntries(source, recursePaths, noDirEntries, skipUnreadable))
        {
          if (entry.Source is FileInfo file
            && (string.Equals(file.FullName, archivePath, pathComparison)
              || (archiveIdentity is { } identity && FileIdentity.Read(file.FullName) == identity))) continue;

          var input = (entry.InputPath, isExplicit);
          if (inputPathsByName.TryAdd(entry.EntryPath, input))
          {
            entries.Add(entry);
            continue;
          }

          var first = inputPathsByName[entry.EntryPath];
          if (!AreSameInputPath(first.Path, entry.InputPath, first.IsExplicit && isExplicit))
          {
            throw new ArchiveOperationException(ZipExitCode.InvalidArguments,
              $"Source paths '{first.Path}' and '{entry.InputPath}' map to the same ZIP entry '{entry.EntryPath}'.");
          }

          // Keep the explicit spelling to detect conflicts with later arguments.
          if (isExplicit)
          {
            inputPathsByName[entry.EntryPath] = input;
          }
        }
      }

      return entries;
    }

    private static bool AreSameInputPath(string first, string second, bool bothExplicit)
    {
      if (bothExplicit) return string.Equals(first, second, StringComparison.Ordinal);

      // A path found during recursion can be specified with either Windows separator.
      return string.Equals(
        first.Replace(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
        second.Replace(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
        StringComparison.Ordinal);
    }

    private static IEnumerable<(ArchiveSource Entry, bool IsExplicit)> EnumerateEntries(
      ArchiveSource source,
      bool recursePaths,
      bool noDirEntries,
      Action<string> skipUnreadable,
      bool isExplicit = true
    )
    {
      if (source.Source is FileInfo)
      {
        yield return (source, isExplicit);
        yield break;
      }

      if (source.Source is not DirectoryInfo directory) yield break;

      var entryPrefix = source.EntryPath is "" or "." ? "" : source.EntryPath.TrimEnd('/') + "/";
      if (!noDirEntries && entryPrefix.Length > 0)
      {
        yield return (new ArchiveSource(directory, entryPrefix, source.InputPath), isExplicit);
      }

      if (!recursePaths) yield break;

      FileSystemInfo[] children;
      try
      {
        children = directory.GetFileSystemInfos();
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        skipUnreadable(source.InputPath);
        yield break;
      }

      var inputPrefix = source.InputPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "/";
      foreach (var file in children.OfType<FileInfo>())
      {
        yield return (new ArchiveSource(file, ZipEntry.CleanName(entryPrefix + file.Name), inputPrefix + file.Name), false);
      }

      foreach (var subDirectory in children.OfType<DirectoryInfo>())
      {
        var child = new ArchiveSource(
          subDirectory,
          ZipEntry.CleanName(entryPrefix + subDirectory.Name),
          inputPrefix + subDirectory.Name);
        foreach (var entry in EnumerateEntries(child, recursePaths, noDirEntries, skipUnreadable, isExplicit: false))
        {
          yield return entry;
        }
      }
    }

    private static FileStream? OpenInputFile(FileInfo file)
    {
      try
      {
        return File.OpenRead(file.FullName);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        return null;
      }
    }

    private static void AddFileEntry(
      ZipOutputStream zipStream,
      FileStream input,
      FileInfo file,
      string entryPath,
      byte[] buffer,
      ZipEntryCompression compression,
      MemoryStream compressedBuffer,
      Func<FileStream> openScratchFile)
    {
      ZipEntry newEntry;
      try
      {
        newEntry = CreateEntry(entryPath, file.LastWriteTimeUtc, input.Length);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read source file '{file.FullName}': {e.Message}", e);
      }

      int? bufferedSize = null;
      if (ZipEntryCompression.HasStoredSuffix(entryPath))
      {
        newEntry.CompressionMethod = CompressionMethod.Stored;
      }
      else if (newEntry.Size <= ZipEntryCompression.MaximumProbeSize)
      {
        var size = (int)newEntry.Size;
        try
        {
          input.ReadExactly(buffer.AsSpan(0, size));
          if (input.ReadByte() != -1) throw new IOException("The file grew while it was being read.");
        }
        catch (IOException e)
        {
          throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read source file '{file.FullName}': {e.Message}", e);
        }

        newEntry.CompressionMethod = compression.SelectForBufferedFile(buffer, size);
        bufferedSize = size;
      }

      if (newEntry.CompressionMethod == CompressionMethod.Deflated && zipStream.Password is null)
      {
        // Keep memory bounded while still using the native compressor for large inputs.
        const int maxBufferedFile = 16 * 1024 * 1024;
        using var scratch = newEntry.Size > maxBufferedFile ? openScratchFile() : null;
        var compressed = (Stream?)scratch ?? compressedBuffer;
        compressed.SetLength(0);
        var checksum = new Crc32();
        using (var deflate = new DeflateStream(compressed,
          new ZLibCompressionOptions { CompressionLevel = ZipEntryCompression.DeflateLevel }, leaveOpen: true))
        {
          WriteFileData(input, deflate, file, buffer, newEntry.Size, bufferedSize, checksum);
        }

        newEntry.Crc = checksum.Value;
        newEntry.CompressedSize = compressed.Length;
        compressed.Position = 0;
        zipStream.PutNextPassthroughEntry(newEntry);
        compressed.CopyTo(zipStream);
        zipStream.CloseEntry();
        return;
      }

      zipStream.PutNextEntry(newEntry);
      WriteFileData(input, zipStream, file, buffer, newEntry.Size, bufferedSize);
      zipStream.CloseEntry();
    }

    private static void WriteFileData(
      FileStream input, Stream output, FileInfo file, byte[] buffer, long size, int? bufferedSize, Crc32? checksum = null)
    {
      if (bufferedSize is { } buffered)
      {
        checksum?.Update(new ArraySegment<byte>(buffer, 0, buffered));
        output.Write(buffer, 0, buffered);
        return;
      }

      long totalRead = 0;
      while (true)
      {
        int count;
        try
        {
          count = input.Read(buffer, 0, buffer.Length);
        }
        catch (IOException e)
        {
          throw new ArchiveOperationException(ZipExitCode.ReadError, $"Cannot read source file '{file.FullName}': {e.Message}", e);
        }

        if (count == 0) break;
        totalRead += count;
        checksum?.Update(new ArraySegment<byte>(buffer, 0, count));
        output.Write(buffer, 0, count);
      }

      if (totalRead != size)
      {
        throw new ArchiveOperationException(ZipExitCode.ReadError, $"Source file '{file.FullName}' changed while it was being read.");
      }
    }

    private static void AddDirectoryMarkerEntry(ZipOutputStream zipStream, DirectoryInfo directory, string entryPath)
    {
      zipStream.PutNextEntry(CreateEntry(entryPath, directory.LastWriteTimeUtc, size: 0));
      zipStream.CloseEntry();
    }

    private static ZipEntry CreateEntry(string entryPath, DateTime lastWriteTimeUtc, long? size = null)
    {
      var entry = new ZipEntry(entryPath)
      {
        IsUnicodeText = !Ascii.IsValid(entryPath),
        DateTime = lastWriteTimeUtc.ToLocalTime()
      };
      if (size is { } entrySize)
      {
        entry.Size = entrySize;
      }

      var seconds = new DateTimeOffset(lastWriteTimeUtc).ToUnixTimeSeconds();
      if (seconds is >= int.MinValue and <= int.MaxValue)
      {
        using var extra = new ZipExtraData();
        extra.AddEntry(new ExtendedUnixData
        {
          ModificationTime = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
        });
        entry.ExtraData = extra.GetEntryData();
      }

      return entry;
    }
  }
}
