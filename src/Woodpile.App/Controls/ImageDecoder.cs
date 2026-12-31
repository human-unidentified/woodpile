using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Woodpile.App.Controls;

internal static class ImageDecoder
{
    public const string TooLargeMessage = "Image is too large to preview";

    public const string UnreadableMessage = "This image cannot be shown";

    /// <summary>
    /// The pixel size comes from the header, so a small file with a huge picture is never unpacked.
    /// </summary>
    public static DecodedImage Decode(byte[] content, long maxPixels)
    {
        using var data = SKData.CreateCopy(content);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return new DecodedImage(null, 0, 0, UnreadableMessage);
        }

        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if ((long)width * height > maxPixels)
        {
            return new DecodedImage(null, width, height, TooLargeMessage);
        }

        try
        {
            using var stream = new MemoryStream(content, writable: false);
            return new DecodedImage(new Bitmap(stream), width, height, null);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return new DecodedImage(null, width, height, UnreadableMessage);
        }
    }
}
