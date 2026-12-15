using System;
using System.Collections.Generic;
using System.IO;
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
      return Compress(DecodeOperand(archiveFilePath), Array.ConvertAll(sourcePaths, DecodeOperand),
        recursePaths, encrypt, noDirEntries);
    }

    internal static string[] PrepareArguments(string[] args)
    {
      // ConsoleAppFramework binds the remaining arguments to the positional params array.
      var options = new List<string>();
      var operands = new List<string>();
      var literalOperands = false;
      foreach (var arg in args)
      {
        if (literalOperands)
        {
          // An OS argument cannot contain NUL, so this prefix can be removed unambiguously.
          operands.Add(arg.StartsWith('-') ? "\0" + arg : arg);
        }
        else if (arg == "--")
        {
          literalOperands = true;
        }
        else if (arg.Length < 2 || arg[0] != '-')
        {
          operands.Add(arg);
        }
        else if (char.IsDigit(arg[1]))
        {
          throw new ArchiveOperationException(ZipExitCode.InvalidArguments, $"Argument '{arg}' is not recognized.");
        }
        else if (arg.Length > 2 && arg.AsSpan(1).IndexOfAnyExcept("rDe") < 0)
        {
          foreach (var option in arg.AsSpan(1))
          {
            options.Add("-" + option);
          }
        }
        else
        {
          options.Add(arg);
        }
      }

      if (operands.Count == 0 && args.Length > 0 && options.TrueForAll(IsKnownCommandOption))
      {
        throw new ArchiveOperationException(ZipExitCode.InvalidArguments, "Specify an output archive.");
      }

      return [.. options, .. operands];
    }

    private static bool IsKnownCommandOption(string option) =>
      option is "-r" or "--recurse-paths" or "-e" or "--encrypt" or "-D" or "--no-dir-entries";

    private static string DecodeOperand(string value) => value.StartsWith('\0') ? value[1..] : value;

    public int Compress(
      string archiveFilePath,
      string[] sourcePaths,
      bool recurse = false,
      bool encrypt = false,
      bool noDirEntries = false)
    {
      if (string.IsNullOrEmpty(archiveFilePath))
      {
        Console.Error.WriteLine("Error: Specify an output archive.");
        return (int)ZipExitCode.InvalidArguments;
      }

      try
      {
        var sources = ResolveSources(sourcePaths);
        if (sources.Count == 0) return ReportNothingToDo();

        var outputPath = Path.HasExtension(archiveFilePath) ? archiveFilePath : archiveFilePath + ".zip";
        FileInfo archiveFile;
        try
        {
          archiveFile = new FileInfo(outputPath);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
          throw new ArchiveOperationException(ZipExitCode.OutputError, $"Cannot create output archive '{outputPath}': {e.Message}", e);
        }

        var result = _archiveService.CreateArchive(archiveFile, sources, recurse,
          encrypt ? ReadVerifiedPassword : () => string.Empty,
          noDirEntries,
          path => Console.Error.WriteLine($"Warning: Cannot read source path: {path}"));
        foreach (var name in result.AddedEntries)
        {
          Console.WriteLine($"  adding: {name}");
        }

        foreach (var name in result.UpdatedEntries)
        {
          Console.WriteLine($"  updating: {name}");
        }

        if (result.HasUnreadableInputs) return (int)ZipExitCode.UnreadableInputs;
        if (result.AddedEntries.Count + result.UpdatedEntries.Count == 0) return ReportNothingToDo();
        return (int)ZipExitCode.Success;
      }
      catch (ArchiveOperationException e)
      {
        Console.Error.WriteLine($"Error: {e.Message}");
        return (int)e.ExitCode;
      }
      catch (Exception e)
      {
        Console.Error.WriteLine($"Error: {e.Message}");
        return (int)ZipExitCode.WriteError;
      }
    }

    public int CompressStream(Func<Stream> openInput, Func<Stream> openOutput)
    {
      try
      {
        using var input = OpenStandardStream(openInput, ZipExitCode.ReadError, "Cannot read standard input");
        using var output = OpenStandardStream(openOutput, ZipExitCode.WriteError, "Cannot write ZIP archive to standard output");
        return CompressStream(input, output);
      }
      catch (ArchiveOperationException e)
      {
        Console.Error.WriteLine($"Error: {e.Message}");
        return (int)e.ExitCode;
      }
    }

    public int CompressStream(Stream input, Stream output)
    {
      try
      {
        _archiveService.CreateStreamArchive(input, output);
        Console.Error.WriteLine("  adding: -");
        return (int)ZipExitCode.Success;
      }
      catch (ArchiveOperationException e)
      {
        Console.Error.WriteLine($"Error: {e.Message}");
        return (int)e.ExitCode;
      }
      catch (Exception e)
      {
        Console.Error.WriteLine($"Error: {e.Message}");
        return (int)ZipExitCode.WriteError;
      }
    }

    private static Stream OpenStandardStream(Func<Stream> openStream, ZipExitCode errorCode, string errorPrefix)
    {
      try
      {
        return openStream();
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        throw new ArchiveOperationException(errorCode, $"{errorPrefix}: {e.Message}", e);
      }
    }

    public bool TryGetPassword(out string password)
    {
      password = string.Empty;

      var pw1 = _passwordPrompt.ReadPassword("Enter password");
      if (string.IsNullOrEmpty(pw1)) return false;
      var pw2 = _passwordPrompt.ReadPassword("Verify password");

      if (!pw1.Equals(pw2)) return false;

      password = pw1;
      return true;
    }

    private string ReadVerifiedPassword()
    {
      try
      {
        if (TryGetPassword(out var password)) return password;
      }
      catch (Exception e) when (e is InvalidOperationException or IOException or OperationCanceledException)
      {
        throw new ArchiveOperationException(ZipExitCode.InvalidArguments, e.Message, e);
      }

      throw new ArchiveOperationException(ZipExitCode.InvalidArguments, "Password verification failed. Enter the same non-empty password twice.");
    }

    private static int ReportNothingToDo()
    {
      Console.Error.WriteLine("Error: Nothing to do. No archive entries matched.");
      return (int)ZipExitCode.NothingToDo;
    }

    private static List<ArchiveSource> ResolveSources(string[] sourcePaths)
    {
      var sources = new List<ArchiveSource>(sourcePaths.Length);

      foreach (var sourcePath in sourcePaths)
      {
        if (string.IsNullOrEmpty(sourcePath))
        {
          Console.Error.WriteLine("Warning: Source path not found: (empty path)");
          continue;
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

        Console.Error.WriteLine($"Warning: Source path not found: {sourcePath}");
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
