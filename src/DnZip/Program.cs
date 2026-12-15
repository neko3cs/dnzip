using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ConsoleAppFramework;

namespace DnZip
{
  public class Program
  {
    internal static async Task<int> Main(string[] args)
    {
      return await RunAsync(
        args,
        Console.IsOutputRedirected,
        Console.OpenStandardInput,
        Console.OpenStandardOutput);
    }

    internal static async Task<int> RunAsync(
      string[] args,
      bool isOutputRedirected,
      Func<Stream> openStandardInput,
      Func<Stream> openStandardOutput)
    {
      Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

      var command = new DnZipCommand(
        new SharpromptPasswordPrompt(),
        new ZipArchiveService()
      );

      if (args.Length == 0)
      {
        if (isOutputRedirected)
        {
          using var input = openStandardInput();
          using var output = openStandardOutput();
          return command.CompressStream(input, output);
        }

        args = ["--help"];
      }

      try
      {
        args = DnZipCommand.PrepareArguments(args);
      }
      catch (ArchiveOperationException e)
      {
        Console.Error.WriteLine($"Error: {e.Message}");
        return (int)e.ExitCode;
      }
      await ConsoleApp.RunAsync(args, command.Compress);
      // ConsoleAppFramework uses 1 for argument parsing errors.
      return Environment.ExitCode == 1 ? (int)ZipExitCode.InvalidArguments : Environment.ExitCode;
    }
  }
}
