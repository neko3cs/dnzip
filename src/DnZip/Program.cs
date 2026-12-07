using System;
using System.Text;
using System.Threading.Tasks;
using ConsoleAppFramework;

namespace DnZip
{
  public class Program
  {
    static async Task<int> Main(string[] args)
    {
      Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
      if (args.Length == 0 && (Console.IsInputRedirected || Console.IsOutputRedirected))
      {
        Console.Error.WriteLine("Error: Specify an output archive and source paths. Use --help for usage.");
        return (int)ZipExitCode.InvalidArguments;
      }

      var command = new DnZipCommand(
        new SharpromptPasswordPrompt(),
        new ZipArchiveService()
      );

      args = DnZipCommand.OrderOptionsBeforePaths(args);
      await ConsoleApp.RunAsync(args, command.Compress);
      // ConsoleAppFramework uses 1 for argument parsing errors.
      return Environment.ExitCode == 1 ? (int)ZipExitCode.InvalidArguments : Environment.ExitCode;
    }
  }
}
