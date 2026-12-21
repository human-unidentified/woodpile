using System.Text;

namespace Woodpile.Platform.Processes;

public static class TextEncodings
{
    public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
