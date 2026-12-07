using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
      var entries = ResolveEntries(sources, recursePaths, noDirEntries);
      using var fsOut = File.Create(archiveFile.FullName);
      var encoding = Encoding.GetEncoding("Shift_JIS");

      using var zipStream = new ZipOutputStream(fsOut, encoding.CodePage);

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
      zipStream.Close();
    }

    private static List<ArchiveSource> ResolveEntries(
      IReadOnlyList<ArchiveSource> sources,
      bool recursePaths,
      bool noDirEntries
    )
    {
      var inputPathsByName = new Dictionary<string, (string Path, bool IsExplicit)>(StringComparer.Ordinal);
      var entries = new List<ArchiveSource>();
      foreach (var source in sources)
      {
        foreach (var (entry, isExplicit) in EnumerateEntries(source, recursePaths, noDirEntries))
        {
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
      var newEntry = new ZipEntry(entryPath)
      {
        DateTime = file.LastWriteTime,
        Size = file.Length
      };

      zipStream.PutNextEntry(newEntry);

      var buffer = new byte[4096];
      using var fsIn = File.OpenRead(file.FullName);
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
