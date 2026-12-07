namespace DnZip
{
  internal enum ZipExitCode
  {
    Success = 0,
    InvalidArchive = 3,
    TemporaryFileError = 10,
    ReadError = 11,
    NothingToDo = 12,
    WriteError = 14,
    OutputError = 15,
    InvalidArguments = 16,
    UnreadableInputs = 18
  }
}
