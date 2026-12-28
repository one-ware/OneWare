using System.Text;

namespace OneWare.Essentials.Helpers;

/// <summary>
///     Reads and writes text files without changing their encoding. Files with a byte order mark keep it, and files
///     that are not valid UTF-8 are read as Windows-1252, so saving them again does not destroy any characters.
/// </summary>
public static class TextFile
{
    /// <summary>
    ///     Encoding of new files: UTF-8 without a byte order mark.
    /// </summary>
    public static Encoding DefaultEncoding { get; } = new UTF8Encoding(false);

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    // Maps every byte to a character and back
    private static readonly Encoding LegacyEncoding =
        CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    private static readonly Encoding[] EncodingsWithPreamble =
    [
        new UTF8Encoding(true),
        // Has to be checked before UTF-16, because its preamble starts with the one of UTF-16
        new UTF32Encoding(false, true),
        new UTF32Encoding(true, true),
        new UnicodeEncoding(false, true),
        new UnicodeEncoding(true, true)
    ];

    public static TextFileContent Read(string path)
    {
        return Decode(File.ReadAllBytes(path));
    }

    public static async Task<TextFileContent> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        return Decode(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
    }

    public static void Write(string path, string text, Encoding? encoding = null)
    {
        File.WriteAllBytes(path, Encode(text, encoding ?? DefaultEncoding));
        PlatformHelper.ChmodFile(path);
    }

    public static async Task WriteAsync(string path, string text, Encoding? encoding = null,
        CancellationToken cancellationToken = default)
    {
        // Encoded before the file is opened, so a failure cannot leave an empty file
        await File.WriteAllBytesAsync(path, Encode(text, encoding ?? DefaultEncoding), cancellationToken)
            .ConfigureAwait(false);
        PlatformHelper.ChmodFile(path);
    }

    public static TextFileContent Decode(byte[] bytes)
    {
        foreach (var encoding in EncodingsWithPreamble)
        {
            var preamble = encoding.Preamble;
            if (bytes.AsSpan().StartsWith(preamble))
                return new TextFileContent(encoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length),
                    encoding);
        }

        try
        {
            return new TextFileContent(StrictUtf8.GetString(bytes), DefaultEncoding);
        }
        catch (DecoderFallbackException)
        {
            return new TextFileContent(LegacyEncoding.GetString(bytes), LegacyEncoding);
        }
    }

    public static byte[] Encode(string text, Encoding encoding)
    {
        // Characters that the old encoding does not know need UTF-8
        if (encoding.CodePage == LegacyEncoding.CodePage &&
            encoding.GetString(encoding.GetBytes(text)) != text)
            encoding = DefaultEncoding;

        var preamble = encoding.Preamble;
        var bytes = new byte[preamble.Length + encoding.GetByteCount(text)];
        preamble.CopyTo(bytes);
        encoding.GetBytes(text, bytes.AsSpan(preamble.Length));
        return bytes;
    }
}

public readonly record struct TextFileContent(string Text, Encoding Encoding);
