using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ConsoleAppFramework;
using ICSharpCode.SharpZipLib.Zip;

namespace DnZip
{
  public sealed class DnZipCommand(IPasswordPrompt passwordPrompt, IArchiveService archiveService)
  {
    private readonly IPasswordPrompt _passwordPrompt = passwordPrompt;
    private readonly IArchiveService _archiveService = archiveService;

    /// <summary>
    /// Create a ZIP archive from one or more files or directories.
    /// </summary>
    /// <param name="archiveFilePath">Output path of the ZIP archive to create.</param>
    /// <param name="recursePaths">-r, Include subdirectories recursively.</param>
    /// <param name="encrypt">-e, Prompt for a password and create an encrypted ZIP archive.</param>
    /// <param name="noDirEntries">-D, Do not create entries for directories.</param>
    /// <param name="sourcePaths">One or more files or directories to archive.</param>
    public int Compress(
      [Argument] string archiveFilePath,
      bool recursePaths = false,
      bool encrypt = false,
      bool noDirEntries = false,
      [Argument] params string[] sourcePaths)
    {
      return Compress(archiveFilePath, sourcePaths, recursePaths, encrypt, noDirEntries);
    }

    internal static string[] OrderOptionsBeforePaths(string[] args)
    {
      // ConsoleAppFramework binds the remaining arguments to the positional params array.
      return args.OrderBy(arg => arg.Length > 1 && arg[0] == '-' && !char.IsDigit(arg[1]) ? 0 : 1).ToArray();
    }

    public int Compress(
      string archiveFilePath,
      string[] sourcePaths,
      bool recurse = false,
      bool encrypt = false,
      bool noDirEntries = false)
    {
      if (string.IsNullOrEmpty(archiveFilePath)) return 1;
      if (sourcePaths.Length == 0)
      {
        Console.WriteLine("Error: Specify at least one source path.");
        return 1;
      }

      var sources = ResolveSources(sourcePaths);
      if (sources is null)
      {
        return 1;
      }

      var password = string.Empty;
      if (encrypt)
      {
        if (!TryGetPassword(out password))
        {
          Console.WriteLine("Error: Password verification failed.");
          return 1;
        }
      }

      try
      {
        var outputPath = Path.HasExtension(archiveFilePath) ? archiveFilePath : archiveFilePath + ".zip";
        _archiveService.CreateArchive(new FileInfo(outputPath), sources, recurse, password, noDirEntries);
      }
      catch (ArchiveEntryNameCollisionException e)
      {
        Console.WriteLine($"Error: {e.Message}");
        return 16;
      }
      catch (InvalidZipArchiveException e)
      {
        Console.WriteLine($"Error: {e.Message}");
        return 3;
      }
      catch (Exception e)
      {
        Console.WriteLine(e);
        return 1;
      }

      return 0;
    }

    public bool TryGetPassword(out string password)
    {
      password = string.Empty;

      var pw1 = _passwordPrompt.ReadPassword("Enter password: ");
      var pw2 = _passwordPrompt.ReadPassword("Verify password: ");

      if (!pw1.Equals(pw2)) return false;

      password = pw1;
      return true;
    }

    private static List<ArchiveSource>? ResolveSources(string[] sourcePaths)
    {
      var sources = new List<ArchiveSource>(sourcePaths.Length);

      foreach (var sourcePath in sourcePaths)
      {
        if (string.IsNullOrEmpty(sourcePath))
        {
          Console.WriteLine("Error: Source path not found.");
          return null;
        }

        if (Directory.Exists(sourcePath))
        {
          var sourceDirectory = new DirectoryInfo(sourcePath);
          sources.Add(new ArchiveSource(sourceDirectory, BuildEntryPath(sourcePath), sourcePath));
          continue;
        }

        if (File.Exists(sourcePath))
        {
          var sourceFile = new FileInfo(sourcePath);
          sources.Add(new ArchiveSource(sourceFile, BuildEntryPath(sourcePath), sourcePath));
          continue;
        }

        Console.WriteLine($"Error: Source path not found: {sourcePath}");
        return null;
      }

      return sources;
    }

    private static string BuildEntryPath(string sourcePath)
    {
      var entryPath = ZipEntry.CleanName(sourcePath).AsSpan();
      while (entryPath.StartsWith("./", StringComparison.Ordinal))
      {
        entryPath = entryPath[2..].TrimStart('/');
      }

      return entryPath.TrimEnd('/').ToString();
    }
  }
}
