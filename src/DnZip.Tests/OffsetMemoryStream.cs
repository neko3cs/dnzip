using System.IO;

namespace DnZip.Tests
{
  internal sealed class OffsetMemoryStream(long offset) : MemoryStream
  {
    public override long Position
    {
      get => base.Position + offset;
      set => base.Position = value - offset;
    }
  }
}
