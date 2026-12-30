using Microsoft.IO;

namespace Plus.Communication.Flash;

public static class PlusMemoryStream
{
    public static readonly RecyclableMemoryStreamManager Manager = new(
        blockSize: 16 * 1024,
        largeBufferMultiple: 64 * 1024,
        maximumBufferSize: 8 * 1024 * 1024,
        useExponentialLargeBuffer: true,
        maximumSmallPoolFreeBytes: 8 * 1024 * 1024,
        maximumLargePoolFreeBytes: 16 * 1024 * 1024);

    public static RecyclableMemoryStream GetStream() => (Manager.GetStream() as RecyclableMemoryStream)!;
    public static RecyclableMemoryStream GetStream(ReadOnlySpan<byte> buffer) => (Manager.GetStream(buffer) as RecyclableMemoryStream)!;
}
