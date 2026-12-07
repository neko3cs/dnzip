using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using ICSharpCode.SharpZipLib.Core;
using ICSharpCode.SharpZipLib.Zip;

namespace DnZip
{
  public sealed class ZipArchiveService : IArchiveService
  {
    public void CreateArchive(
      FileInfo archiveFile,
      IReadOnlyList<ArchiveSource> sources,
      bool recursePaths,
      string password,
      bool noDirEntries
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
        var entries = ResolveEntries(sources, recursePaths, noDirEntries, archivePath);
        WriteArchive(archiveFile, entries, password);
      }
      finally
      {
        archiveLock.ReleaseMutex();
      }
    }

    private static void WriteArchive(FileInfo archiveFile, List<ArchiveSource> entries, string password)
    {
      var archivePath = archiveFile.FullName;
      var hasExisting = File.Exists(archivePath);
      var codec = StringCodec.FromCodePage(Encoding.GetEncoding("Shift_JIS").CodePage);
      using var existing = hasExisting ? File.OpenRead(archivePath) : null;
      var existingDirectory = existing is null ? null : ReadExistingDirectory(existing, codec);
      if (existingDirectory is not null && entries.Count == 0) return;

      var temporaryPath = Path.Combine(archiveFile.DirectoryName!, $".dnzip-{Guid.NewGuid():N}.tmp");
      var staged = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
      try
      {
        using (staged)
        {
          if (existingDirectory is null)
          {
            WriteEntries(staged, entries, codec, password);
          }
          else
          {
            var additionsPath = Path.Combine(archiveFile.DirectoryName!, $".dnzip-{Guid.NewGuid():N}.tmp");
            using var additions = new FileStream(additionsPath, FileMode.CreateNew, FileAccess.ReadWrite,
              FileShare.None, bufferSize: 4096, FileOptions.DeleteOnClose);
            WriteEntries(additions, entries, codec, password);
            existingDirectory.Merge(additions, staged, codec);
          }

          staged.Flush(flushToDisk: true);
        }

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
      finally
      {
        File.Delete(temporaryPath);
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
        throw new InvalidZipArchiveException(source.Name, e);
      }
    }

    private static void WriteEntries(Stream output, List<ArchiveSource> entries, StringCodec codec, string password)
    {
      using var zipStream = new ZipOutputStream(output, codec) { IsStreamOwner = false };

      if (!string.IsNullOrEmpty(password))
      {
        zipStream.Password = password;
      }

      zipStream.SetLevel(9);

      foreach (var entry in entries)
      {
        if (entry.Source is FileInfo file)
        {
          AddFileEntry(zipStream, file, entry.EntryPath);
        }
        else if (entry.Source is DirectoryInfo directory)
        {
          AddDirectoryMarkerEntry(zipStream, directory, entry.EntryPath);
        }
      }

      zipStream.Finish();
    }

    private static List<ArchiveSource> ResolveEntries(
      IReadOnlyList<ArchiveSource> sources,
      bool recursePaths,
      bool noDirEntries,
      string archivePath
    )
    {
      var inputPathsByName = new Dictionary<string, (string Path, bool IsExplicit)>(StringComparer.Ordinal);
      var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
      var entries = new List<ArchiveSource>();
      foreach (var source in sources)
      {
        foreach (var (entry, isExplicit) in EnumerateEntries(source, recursePaths, noDirEntries))
        {
          if (entry.Source is FileInfo && string.Equals(entry.Source.FullName, archivePath, pathComparison)) continue;

          var input = (entry.InputPath, isExplicit);
          if (inputPathsByName.TryAdd(entry.EntryPath, input))
          {
            entries.Add(entry);
            continue;
          }

          var first = inputPathsByName[entry.EntryPath];
          if (!AreSameInputPath(first.Path, entry.InputPath, first.IsExplicit && isExplicit))
          {
            throw new ArchiveEntryNameCollisionException(entry.EntryPath, first.Path, entry.InputPath);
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

      var inputPrefix = source.InputPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "/";
      foreach (var file in directory.EnumerateFiles())
      {
        yield return (new ArchiveSource(file, ZipEntry.CleanName(entryPrefix + file.Name), inputPrefix + file.Name), false);
      }

      foreach (var subDirectory in directory.EnumerateDirectories())
      {
        var child = new ArchiveSource(
          subDirectory,
          ZipEntry.CleanName(entryPrefix + subDirectory.Name),
          inputPrefix + subDirectory.Name);
        foreach (var entry in EnumerateEntries(child, recursePaths, noDirEntries, isExplicit: false))
        {
          yield return entry;
        }
      }
    }

    private static void AddFileEntry(ZipOutputStream zipStream, FileInfo file, string entryPath)
    {
      using var fsIn = File.OpenRead(file.FullName);
      var newEntry = new ZipEntry(entryPath)
      {
        DateTime = file.LastWriteTime,
        Size = fsIn.Length
      };

      zipStream.PutNextEntry(newEntry);

      var buffer = new byte[4096];
      StreamUtils.Copy(fsIn, zipStream, buffer);
      zipStream.CloseEntry();
    }

    private static void AddDirectoryMarkerEntry(ZipOutputStream zipStream, DirectoryInfo directory, string entryPath)
    {
      var dirEntry = new ZipEntry(entryPath)
      {
        DateTime = directory.LastWriteTime,
        Size = 0
      };

      zipStream.PutNextEntry(dirEntry);
      zipStream.CloseEntry();
    }
  }
}
