using System.Text;

namespace AcClient.Core.Net;

internal static class Text
{
    static Text() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>AC strings are Windows-1252 ("ANSI") unless stated otherwise.</summary>
    public static Encoding Encoding { get; } = InitEncoding();

    private static Encoding InitEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    /// <summary>Bytes needed to bring <paramref name="length"/> up to a multiple of 4.</summary>
    public static int Pad(int length) => (4 - (length & 3)) & 3;
}
