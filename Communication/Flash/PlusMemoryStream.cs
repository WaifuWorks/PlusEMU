using Microsoft.IO;

namespace Plus.Communication.Flash;

public static class PlusMemoryStream
{
    public static readonly RecyclableMemoryStreamManager Manager = new();

    // The id only labels diagnostic events. A random id per stream would cost a system call for every packet.
    public static RecyclableMemoryStream GetStream() => (Manager.GetStream(Guid.Empty) as RecyclableMemoryStream)!;
    public static RecyclableMemoryStream GetStream(ReadOnlySpan<byte> buffer) => (Manager.GetStream(Guid.Empty, null, buffer) as RecyclableMemoryStream)!;
}
