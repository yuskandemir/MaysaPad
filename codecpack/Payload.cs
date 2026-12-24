using System.IO;
using System.IO.Compression;

namespace MaysaPad.CodecPack;

public static class Payload
{
    public static void Extract(string temp)
    {
        using var asset = typeof(Payload).Assembly.GetManifestResourceStream("MaysaPad.FFmpeg.gz")
            ?? throw new InvalidDataException("The application package does not contain the decoder.");
        using var data = new GZipStream(asset, CompressionMode.Decompress);
        using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        data.CopyTo(output);
    }
}
