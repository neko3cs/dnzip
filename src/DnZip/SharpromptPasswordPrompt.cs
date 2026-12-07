using System;
using Sharprompt;

namespace DnZip
{
  public sealed class SharpromptPasswordPrompt : IPasswordPrompt
  {
    public string ReadPassword(string message)
    {
      if (Console.IsInputRedirected || Console.IsOutputRedirected)
      {
        throw new InvalidOperationException("Password input requires an interactive terminal.");
      }

      try
      {
        return Prompt.Password(message);
      }
      catch (PromptCanceledException e)
      {
        throw new ArchiveOperationException(ZipExitCode.InvalidArguments, "Password input was canceled.", e);
      }
    }
  }
}
