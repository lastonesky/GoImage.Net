// Port of Go's image/gif/writer.go (GIF image encoder).
// Copyright 2013 The Go Authors. All rights reserved.
// Use of this source code is governed by a BSD-style
// license that can be found in the LICENSE file.

using GoImage.Color;
using GoImage.Image;
using GoImage.Draw;
using System.Buffers.Binary;

namespace GoImage.Gif;

public static class GifWriter
{
    public static void Encode(Stream w, IImage img)
    {
        var palette = new WuQuantizer().Quantize(img, 256);
        EncodeWithPalette(w, img, palette);
    }

    /// <summary>
    /// Encode writes the image to w in GIF format using the caller-supplied
    /// palette (must contain 1–256 entries; padded/truncated to 256).
    /// </summary>
    public static void Encode(Stream w, IImage img, Palette palette)
    {
        EncodeWithPalette(w, img, palette);
    }

    private static readonly byte[] GifHeader = System.Text.Encoding.ASCII.GetBytes("GIF89a");

    private static void EncodeWithPalette(Stream w, IImage img, Palette palette)
    {
        var b = img.Bounds();
        int width = b.Dx();
        int height = b.Dy();

        // The GIF global color table is always 256 entries: pad or truncate.
        if (palette.Count != 256)
        {
            var normalized = new Palette();
            int n = Math.Min(palette.Count, 256);
            for (int i = 0; i < n; i++)
                normalized.Add(palette[i]);
            while (normalized.Count < 256)
                normalized.Add(new GoImage.Color.RGBA(0, 0, 0, 255));
            palette = normalized;
        }

        // Header + Logical Screen Descriptor + Global Color Table in one write.
        byte[] header = new byte[13 + 768];
        GifHeader.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8, 2), (ushort)height);
        header[10] = 0x80 | 7; // Has global palette, 256 colors (2^(7+1))
        header[11] = 0; // Background color index
        header[12] = 0; // Pixel aspect ratio
        for (int i = 0; i < 256; i++)
        {
            var (r, g, b1, _) = palette[i].GetRGBA();
            int o = 13 + i * 3;
            header[o] = (byte)(r >> 8);
            header[o + 1] = (byte)(g >> 8);
            header[o + 2] = (byte)(b1 >> 8);
        }
        w.Write(header, 0, header.Length);

        // Quantize image to palette
        var paletted = Paletted.NewPaletted(b, palette);
        Drawer.Draw(paletted, b, img, b.Min, Op.Src);

        // Image Descriptor
        w.WriteByte(0x2C);
        byte[] id = new byte[9];
        BinaryPrimitives.WriteUInt16LittleEndian(id.AsSpan(0, 2), (ushort)b.Min.X);
        BinaryPrimitives.WriteUInt16LittleEndian(id.AsSpan(2, 2), (ushort)b.Min.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(id.AsSpan(4, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(id.AsSpan(6, 2), (ushort)height);
        id[8] = 0; // No local palette
        w.Write(id);

        // Image Data (LZW)
        WriteLZWData(w, paletted);

        // Trailer
        w.WriteByte(0x3B);
    }

    private static void WriteLZWData(Stream w, Paletted p)
    {
        int litWidth = 8;
        w.WriteByte((byte)litWidth);
        var encoder = new LzwEncoder(litWidth);
        encoder.Encode(w, p.Pix);
    }

    private class LzwEncoder
    {
        private readonly int _litWidth;
        private readonly int _clearCode;
        private readonly int _eofCode;
        private int _codeSize;
        private int _nextCode;
        private int _maxCode;

        // key = (ent << 8) | c occupies 20 bits (ent up to 12 bits, c 8 bits).
        // Packing key and nextCode into a single int overflows and arithmetic
        // right-shift sign-extends, corrupting lookups. Keep them separate:
        // _hashKey stores key+1 (0 means empty), _hashVal stores the code.
        private const int HashSize = 5003; // Prime size for hashing
        private readonly int[] _hashKey = new int[HashSize];
        private readonly int[] _hashVal = new int[HashSize];

        public LzwEncoder(int litWidth)
        {
            _litWidth = litWidth;
            _clearCode = 1 << litWidth;
            _eofCode = _clearCode + 1;
            Reset();
        }

        private void Reset()
        {
            _codeSize = _litWidth + 1;
            _nextCode = _eofCode + 1;
            _maxCode = (1 << _codeSize);
            Array.Clear(_hashKey);
        }

        public void Encode(Stream w, byte[] data)
        {
            using var bw = new BitWriter(w);
            bw.WriteBits(_clearCode, _codeSize);

            if (data.Length > 0)
            {
                int ent = data[0];
                for (int i = 1; i < data.Length; i++)
                {
                    int c = data[i];
                    int key = (ent << 8) | c;
                    int hash = (key % HashSize);
                    int offset = 1;

                    int nextEnt = -1;
                    while (_hashKey[hash] != 0)
                    {
                        if (_hashKey[hash] - 1 == key)
                        {
                            nextEnt = _hashVal[hash];
                            break;
                        }
                        hash = (hash + offset) % HashSize;
                    }

                    if (nextEnt != -1)
                    {
                        ent = nextEnt;
                    }
                    else
                    {
                        bw.WriteBits(ent, _codeSize);
                        
                        if (_nextCode < 4096)
                        {
                            _hashKey[hash] = key + 1;
                            _hashVal[hash] = _nextCode;
                            _nextCode++;
                            
                            if (_nextCode > _maxCode && _codeSize < 12)
                            {
                                _codeSize++;
                                _maxCode = (1 << _codeSize);
                            }
                        }
                        
                        if (_nextCode == 4096)
                        {
                            bw.WriteBits(_clearCode, _codeSize);
                            Reset();
                        }
                        
                        ent = c;
                    }
                }
                bw.WriteBits(ent, _codeSize);
            }

            bw.WriteBits(_eofCode, _codeSize);
            bw.Flush();
        }
    }

    private class BitWriter : IDisposable
    {
        private readonly Stream _w;
        private readonly byte[] _block = new byte[256];
        private int _blockLen = 0;
        private ulong _bits = 0;
        private int _nBits = 0;

        public BitWriter(Stream w) => _w = w;

        public void WriteBits(int bits, int size)
        {
            _bits |= (ulong)bits << _nBits;
            _nBits += size;
            while (_nBits >= 8)
            {
                WriteByte((byte)_bits);
                _bits >>= 8;
                _nBits -= 8;
            }
        }

        private void WriteByte(byte b)
        {
            _block[_blockLen++] = b;
            if (_blockLen == 255) FlushBlock();
        }

        private void FlushBlock()
        {
            if (_blockLen > 0)
            {
                _w.WriteByte((byte)_blockLen);
                _w.Write(_block, 0, _blockLen);
                _blockLen = 0;
            }
        }

        public void Flush()
        {
            if (_nBits > 0)
            {
                WriteByte((byte)_bits);
            }
            FlushBlock();
            _w.WriteByte(0); // Terminating block
        }

        public void Dispose() { }
    }
}
