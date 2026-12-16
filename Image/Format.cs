// Port of Go's image/format.go (image format registration and decode dispatch).

using System.Collections.Concurrent;

namespace GoImage.Image;

/// <summary>
/// ErrFormat indicates that decoding encountered an unknown format.
/// </summary>
public class ErrFormatException : Exception
{
    public ErrFormatException() : base("image: unknown format") { }
}

/// <summary>
/// A format holds an image format's name, magic header and how to decode it.
/// </summary>
internal struct ImageFormat
{
    public string Name;
    public byte[] Magic;
    public Func<Stream, IImage?> Decode;
    public Func<Stream, Config> DecodeConfig;
}

/// <summary>
/// RegisterFormat registers an image format for use by Decode.
/// </summary>
public static class ImageRegistry
{
    private static readonly object _lock = new();
    // Copy-on-write snapshot: readers pick up the current array without locking.
    private static volatile ImageFormat[] _formats = Array.Empty<ImageFormat>();

    public static void RegisterFormat(string name, string magic,
        Func<Stream, IImage?> decode, Func<Stream, Config> decodeConfig)
    {
        var magicBytes = System.Text.Encoding.Latin1.GetBytes(magic);
        lock (_lock)
        {
            var old = _formats;
            var next = new ImageFormat[old.Length + 1];
            Array.Copy(old, next, old.Length);
            next[^1] = new ImageFormat
            {
                Name = name,
                Magic = magicBytes,
                Decode = decode,
                DecodeConfig = decodeConfig
            };
            _formats = next;
        }
    }

    /// <summary>
    /// Decode decodes an image that has been encoded in a registered format.
    /// </summary>
    public static (IImage? image, string formatName) Decode(Stream r)
    {
        var (f, reader) = Sniff(r);
        if (f.Decode == null!) throw new ErrFormatException();
        var m = f.Decode(reader);
        return (m, f.Name);
    }

    /// <summary>
    /// DecodeConfig decodes the color model and dimensions of an image.
    /// </summary>
    public static (Config config, string formatName) DecodeConfig(Stream r)
    {
        var (f, reader) = Sniff(r);
        if (f.DecodeConfig == null!) throw new ErrFormatException();
        var c = f.DecodeConfig(reader);
        return (c, f.Name);
    }

    private static (ImageFormat, Stream) Sniff(Stream r)
    {
        // Read the signature prefix once. For seekable streams we can rewind; for
        // forward-only streams we replay the prefix through a wrapper so that the
        // codec still sees the complete byte stream from offset 0.
        var formats = _formats;
        int maxMagic = 0;
        foreach (var f in formats)
            if (f.Magic.Length > maxMagic) maxMagic = f.Magic.Length;
        if (formats.Length == 0 || maxMagic == 0) throw new ErrFormatException();

        byte[] prefix = new byte[maxMagic];
        int prefixLen = 0;
        while (prefixLen < maxMagic)
        {
            int n = r.Read(prefix, prefixLen, maxMagic - prefixLen);
            if (n <= 0) break;
            prefixLen += n;
        }

        ImageFormat? found = null;
        foreach (var f in formats)
        {
            if (prefixLen >= f.Magic.Length && Match(f.Magic, prefix.AsSpan(0, f.Magic.Length)))
            {
                found = f;
                break;
            }
        }
        if (found == null) throw new ErrFormatException();

        Stream reader;
        if (r.CanSeek)
        {
            r.Position -= prefixLen;
            reader = r;
        }
        else
        {
            reader = new PrefixStream(prefix, prefixLen, r);
        }
        return (found.Value, reader);
    }

    private static bool Match(byte[] magic, ReadOnlySpan<byte> data)
    {
        if (magic.Length != data.Length) return false;
        for (int i = 0; i < magic.Length; i++)
        {
            // '?' wildcard matches any byte
            if (magic[i] != (byte)'?' && magic[i] != data[i]) return false;
        }
        return true;
    }

    /// <summary>
    /// Serves a buffered prefix first, then continues from the underlying
    /// forward-only stream. Used to sniff formats without seeking.
    /// </summary>
    private sealed class PrefixStream : Stream
    {
        private readonly byte[] _prefix;
        private readonly Stream _inner;
        private readonly int _prefixLen;
        private int _prefixPos;

        public PrefixStream(byte[] prefix, int prefixLen, Stream inner)
        {
            _prefix = prefix;
            _prefixLen = prefixLen;
            _inner = inner;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            if (_prefixPos < _prefixLen)
            {
                int n = Math.Min(count, _prefixLen - _prefixPos);
                Buffer.BlockCopy(_prefix, _prefixPos, buffer, offset, n);
                _prefixPos += n;
                total += n;
                offset += n;
                count -= n;
            }
            if (count > 0)
                total += _inner.Read(buffer, offset, count);
            return total;
        }

        public override int Read(Span<byte> buffer)
        {
            int total = 0;
            if (_prefixPos < _prefixLen)
            {
                int n = Math.Min(buffer.Length, _prefixLen - _prefixPos);
                _prefix.AsSpan(_prefixPos, n).CopyTo(buffer);
                _prefixPos += n;
                total += n;
                buffer = buffer.Slice(n);
            }
            if (!buffer.IsEmpty)
                total += _inner.Read(buffer);
            return total;
        }

        public override int ReadByte() =>
            _prefixPos < _prefixLen ? _prefix[_prefixPos++] : _inner.ReadByte();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
