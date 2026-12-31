using Avalonia.Media.Imaging;

namespace Woodpile.App.Controls;

/// <summary>A picture, or why it does not show. The size is zero when it is not known.</summary>
internal sealed record DecodedImage(Bitmap? Bitmap, int Width, int Height, string? Problem);
