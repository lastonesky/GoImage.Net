// Port of Go's image/color Model and Palette.

namespace GoImage.Color;

/// <summary>
/// IModel can convert any IColor to one from its own color model.
/// The conversion may be lossy.
/// </summary>
public interface IModel
{
    IColor Convert(IColor c);
}

/// <summary>
/// ModelFunc returns a IModel that invokes f to implement the conversion.
/// </summary>
public class ModelFunc : IModel
{
    private readonly Func<IColor, IColor> _f;
    public ModelFunc(Func<IColor, IColor> f) { _f = f; }
    public IColor Convert(IColor c) => _f(c);
}

/// <summary>
/// Standard color models.
/// </summary>
public static class ColorModels
{
    public static readonly IModel RGBAModel = new ModelFunc(RGBAModelConvert);
    public static readonly IModel RGBA64Model = new ModelFunc(RGBA64ModelConvert);
    public static readonly IModel NRGBAModel = new ModelFunc(NRGBAModelConvert);
    public static readonly IModel NRGBA64Model = new ModelFunc(NRGBA64ModelConvert);
    public static readonly IModel AlphaModel = new ModelFunc(AlphaModelConvert);
    public static readonly IModel Alpha16Model = new ModelFunc(Alpha16ModelConvert);
    public static readonly IModel GrayModel = new ModelFunc(GrayModelConvert);
    public static readonly IModel Gray16Model = new ModelFunc(Gray16ModelConvert);

    private static IColor RGBAModelConvert(IColor c)
    {
        if (c is RGBA rgba) return rgba;
        var (r, g, b, a) = c.GetRGBA();
        return new RGBA((byte)(r >> 8), (byte)(g >> 8), (byte)(b >> 8), (byte)(a >> 8));
    }

    private static IColor RGBA64ModelConvert(IColor c)
    {
        if (c is RGBA64 rgba64) return rgba64;
        var (r, g, b, a) = c.GetRGBA();
        return new RGBA64((ushort)r, (ushort)g, (ushort)b, (ushort)a);
    }

    private static IColor NRGBAModelConvert(IColor c)
    {
        if (c is NRGBA nrgba) return nrgba;
        var (r, g, b, a) = c.GetRGBA();
        if (a == 0xffff)
            return new NRGBA((byte)(r >> 8), (byte)(g >> 8), (byte)(b >> 8), 0xff);
        if (a == 0)
            return new NRGBA(0, 0, 0, 0);
        r = (r * 0xffff) / a;
        g = (g * 0xffff) / a;
        b = (b * 0xffff) / a;
        return new NRGBA((byte)(r >> 8), (byte)(g >> 8), (byte)(b >> 8), (byte)(a >> 8));
    }

    private static IColor NRGBA64ModelConvert(IColor c)
    {
        if (c is NRGBA64 nrgba64) return nrgba64;
        var (r, g, b, a) = c.GetRGBA();
        if (a == 0xffff)
            return new NRGBA64((ushort)r, (ushort)g, (ushort)b, 0xffff);
        if (a == 0)
            return new NRGBA64(0, 0, 0, 0);
        r = (r * 0xffff) / a;
        g = (g * 0xffff) / a;
        b = (b * 0xffff) / a;
        return new NRGBA64((ushort)r, (ushort)g, (ushort)b, (ushort)a);
    }

    private static IColor AlphaModelConvert(IColor c)
    {
        if (c is Alpha alpha) return alpha;
        var (_, _, _, a) = c.GetRGBA();
        return new Alpha((byte)(a >> 8));
    }

    private static IColor Alpha16ModelConvert(IColor c)
    {
        if (c is Alpha16 alpha16) return alpha16;
        var (_, _, _, a) = c.GetRGBA();
        return new Alpha16((ushort)a);
    }

    private static IColor GrayModelConvert(IColor c)
    {
        if (c is Gray gray) return gray;
        var (r, g, b, _) = c.GetRGBA();
        // These coefficients (0.299, 0.587, 0.114) are the same as JFIF spec.
        uint y = (19595 * r + 38470 * g + 7471 * b + (1 << 15)) >> 24;
        return new Gray((byte)y);
    }

    private static IColor Gray16ModelConvert(IColor c)
    {
        if (c is Gray16 gray16) return gray16;
        var (r, g, b, _) = c.GetRGBA();
        uint y = (19595 * r + 38470 * g + 7471 * b + (1 << 15)) >> 16;
        return new Gray16((ushort)y);
    }
}

/// <summary>
/// Palette is a palette of colors.
/// </summary>
public class Palette : List<IColor>, IModel
{
    private byte[]? _cache;
    private int _cacheVersion = -1;
    private bool _cacheIsOpaque;
    private int _version;

    public Palette() : base() { }
    public Palette(IEnumerable<IColor> collection) : base(collection) { }

    // Hide the mutating List members so the lookup cache can be invalidated.
    // All mutations in this codebase go through the concrete Palette type.
    public new IColor this[int index]
    {
        get => base[index];
        set { base[index] = value; _version++; }
    }
    public new void Add(IColor item) { base.Add(item); _version++; }
    public new void AddRange(IEnumerable<IColor> collection) { base.AddRange(collection); _version++; }
    public new void Insert(int index, IColor item) { base.Insert(index, item); _version++; }
    public new void InsertRange(int index, IEnumerable<IColor> collection) { base.InsertRange(index, collection); _version++; }
    public new bool Remove(IColor item) { bool r = base.Remove(item); if (r) _version++; return r; }
    public new int RemoveAll(Predicate<IColor> match) { int n = base.RemoveAll(match); if (n > 0) _version++; return n; }
    public new void RemoveAt(int index) { base.RemoveAt(index); _version++; }
    public new void RemoveRange(int index, int count) { base.RemoveRange(index, count); _version++; }
    public new void Clear() { base.Clear(); _version++; }
    public new void Reverse() { base.Reverse(); _version++; }
    public new void Sort() { base.Sort(); _version++; }
    public new void Sort(IComparer<IColor>? comparer) { base.Sort(comparer); _version++; }
    public new void Sort(Comparison<IColor> comparison) { base.Sort(comparison); _version++; }
    public new void Sort(int index, int count, IComparer<IColor>? comparer) { base.Sort(index, count, comparer); _version++; }

    /// <summary>
    /// Invalidates the internal color lookup cache. Call this if the palette is
    /// mutated through a base <see cref="List{IColor}"/> or interface reference.
    /// </summary>
    public void InvalidateCache() => _version++;

    public IColor Convert(IColor c)
    {
        if (Count == 0) return StandardColors.Transparent;
        return this[Index(c)];
    }

    /// <summary>
    /// Index of the closest palette color. Typed overload avoids boxing the
    /// Color.RGBA struct on the per-pixel quantization path.
    /// </summary>
    public int Index(RGBA c)
    {
        uint r = c.R; r |= r << 8;
        uint g = c.G; g |= g << 8;
        uint b = c.B; b |= b << 8;
        uint a = c.A; a |= a << 8;
        return IndexCore(r, g, b, a);
    }

    public int Index(IColor c)
    {
        var (cr, cg, cb, ca) = c.GetRGBA();
        return IndexCore(cr, cg, cb, ca);
    }

    private int IndexCore(uint cr, uint cg, uint cb, uint ca)
    {
        // The 15-bit LUT assumes fully opaque entries and ignores alpha, so it is
        // only valid when every palette color is opaque. Transparent palettes (GIF)
        // must use the exact linear search that accounts for alpha.
        if (Count > 0 && Count <= 256)
        {
            // _cacheVersion starts at -1 so the first lookup always builds the
            // cache state, even when the palette is not opaque (in which case
            // no LUT is allocated and the opaque check must not be repeated on
            // every subsequent lookup).
            if (_cacheVersion != _version)
                RebuildCache();
            if (_cacheIsOpaque)
            {
                int ci = ((int)(cr >> 11) << 10) | ((int)(cg >> 11) << 5) | (int)(cb >> 11);
                return _cache![ci];
            }
        }

        return IndexLinear(cr, cg, cb, ca);
    }

    /// <summary>
    /// Recomputes opacity and, for opaque palettes of at most 256 entries,
    /// rebuilds the 15-bit RGB lookup table. Kept out of the per-pixel path so
    /// the stack-allocated palette snapshot is not part of that method's frame.
    /// </summary>
    private void RebuildCache()
    {
        int n = Count;
        bool opaque = true;
        for (int i = 0; i < n; i++)
        {
            var (_, _, _, pa) = base[i].GetRGBA();
            if (pa != 0xffff) { opaque = false; break; }
        }
        _cacheIsOpaque = opaque;
        if (opaque)
        {
            if (_cache == null || _cache.Length != 32768)
                _cache = new byte[32768];
            // Snapshot the palette as 16-bit RGB so the 32768-entry LUT build
            // avoids interface dispatch per entry.
            Span<uint> pr = stackalloc uint[256];
            Span<uint> pg = stackalloc uint[256];
            Span<uint> pb = stackalloc uint[256];
            for (int i = 0; i < n; i++)
            {
                var (r, g, b, _) = base[i].GetRGBA();
                pr[i] = r; pg[i] = g; pb[i] = b;
            }
            var lut = _cache!;
            for (int ci = 0; ci < 32768; ci++)
            {
                int r5 = (ci >> 10) & 0x1F;
                int g5 = (ci >> 5) & 0x1F;
                int b5 = ci & 0x1F;
                // Scale 5-bit to 16-bit
                uint r16 = (uint)((r5 << 11) | (r5 << 6) | (r5 << 1));
                uint g16 = (uint)((g5 << 11) | (g5 << 6) | (g5 << 1));
                uint b16 = (uint)((b5 << 11) | (b5 << 6) | (b5 << 1));
                int best = 0;
                uint bestSum = uint.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    uint sum = ColorUtil.SqDiff(r16, pr[i]) +
                               ColorUtil.SqDiff(g16, pg[i]) +
                               ColorUtil.SqDiff(b16, pb[i]);
                    if (sum < bestSum)
                    {
                        best = i;
                        bestSum = sum;
                        if (sum == 0) break;
                    }
                }
                lut[ci] = (byte)best;
            }
        }
        _cacheVersion = _version;
    }

    private int IndexLinear(uint cr, uint cg, uint cb, uint ca)
    {
        int ret = 0;
        uint bestSum = uint.MaxValue;
        for (int i = 0; i < Count; i++)
        {
            var (vr, vg, vb, va) = this[i].GetRGBA();
            uint sum = ColorUtil.SqDiff(cr, vr) + ColorUtil.SqDiff(cg, vg) +
                       ColorUtil.SqDiff(cb, vb) + ColorUtil.SqDiff(ca, va);
            if (sum < bestSum)
            {
                if (sum == 0) return i;
                ret = i;
                bestSum = sum;
            }
        }
        return ret;
    }

    /// <summary>
    /// Plan9 is a 256-color palette.
    /// Note: This is a simplified Plan 9 palette. Go's Plan 9 uses precisely
    /// defined colors (4×4×4 sub-cube division, 256 colors). This implementation
    /// produces visually similar but not identical results.
    /// </summary>
    public static readonly Palette Plan9 = GeneratePlan9();

    private static Palette GeneratePlan9()
    {
        var p = new Palette();
        // The Plan 9 palette is a 6x6x6 color cube with 40 additional gray levels.
        // This is a more accurate representation of the Plan 9 palette.
        for (int r = 0; r < 6; r++)
        {
            for (int g = 0; g < 6; g++)
            {
                for (int b = 0; b < 6; b++)
                {
                    p.Add(new RGBA((byte)(255 - r * 255 / 5), (byte)(255 - g * 255 / 5), (byte)(255 - b * 255 / 5), 255));
                }
            }
        }
        // Add remaining grayscale and other colors to fill 256
        for (int i = p.Count; i < 256; i++)
        {
            byte v = (byte)(255 - (i - 216) * 255 / 39);
            p.Add(new RGBA(v, v, v, 255));
        }
        return p;
    }

    /// <summary>
    /// WebSafe is the 216-color "web safe" palette.
    /// See Go's color/palette.Palette.WebSafe.
    /// </summary>
    public static readonly Palette WebSafe = GenerateWebSafe();

    private static Palette GenerateWebSafe()
    {
        var p = new Palette();
        for (int r = 0; r < 6; r++)
        {
            for (int g = 0; g < 6; g++)
            {
                for (int b = 0; b < 6; b++)
                {
                    byte vR = (byte)(r * 51);
                    byte vG = (byte)(g * 51);
                    byte vB = (byte)(b * 51);
                    p.Add(new RGBA(vR, vG, vB, 255));
                }
            }
        }
        return p;
    }
}
