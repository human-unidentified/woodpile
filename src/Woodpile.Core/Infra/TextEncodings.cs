using System.Text;

namespace Woodpile.Core.Infra;

internal static class TextEncodings
{
    public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
