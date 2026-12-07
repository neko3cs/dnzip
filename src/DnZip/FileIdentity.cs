using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DnZip
{
  internal readonly record struct FileIdentity(ulong Volume, ulong FileId, ulong FileIdHigh = 0)
  {
    internal static FileIdentity? Read(string path)
    {
      if (OperatingSystem.IsWindows())
      {
        try
        {
          using var handle = File.OpenHandle(path, share: FileShare.ReadWrite | FileShare.Delete);
          return GetFileInformationByHandleEx(handle, 18, out var id, 24) ? id : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
          return null;
        }
      }

      if (OperatingSystem.IsLinux() && Statx(-100, path, 0, 0x100, out var info) == 0
        && (info.Mask & 0x100) != 0)
      {
        return new FileIdentity(((ulong)info.DeviceMajor << 32) | info.DeviceMinor, info.Inode);
      }

      return null;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
      SafeFileHandle handle, int informationClass, out FileIdentity information, uint size);

    [DllImport("libc", EntryPoint = "statx")]
    private static extern int Statx(
      int dirfd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out StatxInfo information);

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct StatxInfo
    {
      [FieldOffset(0)] internal uint Mask;
      [FieldOffset(32)] internal ulong Inode;
      [FieldOffset(136)] internal uint DeviceMajor;
      [FieldOffset(140)] internal uint DeviceMinor;
    }
  }
}
