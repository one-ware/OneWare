using System.Text;

namespace OneWare.Vcd.Parser;

/// <summary>
///     Splits the definition part of a VCD file into words and counts the consumed bytes.
/// </summary>
internal sealed class VcdDefinitionReader(Stream stream)
{
    private readonly byte[] _buffer = new byte[64 * 1024];
    private int _length;
    private int _offset;
    private byte[] _word = new byte[256];

    /// <summary>
    ///     Number of bytes read, without the whitespace after the last word.
    /// </summary>
    public long Position { get; private set; }

    /// <summary>
    ///     Returns the next word, or <see langword="null" /> at the end of the file.
    /// </summary>
    public string? ReadWord()
    {
        var length = 0;

        while (true)
        {
            if (_offset == _length)
            {
                _length = stream.Read(_buffer);
                _offset = 0;
                if (_length == 0) return length > 0 ? Encoding.UTF8.GetString(_word, 0, length) : null;
            }

            var character = _buffer[_offset];
            if (character <= ' ')
            {
                if (length > 0) return Encoding.UTF8.GetString(_word, 0, length);
            }
            else
            {
                if (length == _word.Length) Array.Resize(ref _word, _word.Length * 2);
                _word[length++] = character;
            }

            _offset++;
            Position++;
        }
    }
}
