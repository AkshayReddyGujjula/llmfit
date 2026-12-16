using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Wire;

/// <summary>
/// A number exactly as llmfit printed it. <see cref="Text"/> is the JSON token unchanged (<c>100.0</c> stays
/// <c>100.0</c>, <c>17.98202751159668</c> keeps every digit), so a page shows llmfit's number, never a rounded or
/// reformatted one. <see cref="Value"/> is for sorting and charts only. A missing number is a null
/// <c>LlmNumber?</c>; pages show "-" for it (<see cref="Show(LlmNumber?)"/>).
/// </summary>
[JsonConverter(typeof(LlmNumberConverter))]
public readonly record struct LlmNumber
{
    // Bounded 2-way set-associative cache of short ASCII number tokens -> immutable Entry
    // (exact printed text + pre-parsed double and optional long). Keeps sizeof(LlmNumber) at 8 bytes
    // while avoiding duplicate string allocations and repeated parsing in sort/filter loops.
    private const int BucketBits = 13;
    private const int BucketCount = 1 << BucketBits; // 8192 buckets x 2 ways = 16384 slots
    private const int BucketMask = BucketCount - 1;
    private const int MaxCachedLength = 16;

    private static readonly Entry[] s_singleDigits = CreateSingleDigits();
    private static readonly Entry?[] s_cache = new Entry?[BucketCount * 2];

    private readonly Entry? _entry;

    public LlmNumber(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        _entry = FromString(text);
    }

    private LlmNumber(Entry entry) => _entry = entry;

    /// <summary>The number as llmfit printed it.</summary>
    public string Text => _entry?.Text!;

    /// <summary>The value as a double, for sorting and plotting only. Never display this.</summary>
    public double Value => _entry is { HasDouble: true } e
        ? e.DoubleValue
        : double.Parse(Text, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>The value as a whole number, for counts. Null if llmfit printed a fraction.</summary>
    public long? AsLong => _entry is { HasLong: true } e ? e.LongValue : null;

    public bool Equals(LlmNumber other) =>
        ReferenceEquals(_entry, other._entry) || string.Equals(Text, other.Text, StringComparison.Ordinal);

    public override int GetHashCode() =>
        Text is { } t ? string.GetHashCode(t, StringComparison.Ordinal) : 0;

    public override string ToString() => Text;

    /// <summary>The number as printed, or "-" when llmfit gave none.</summary>
    public static string Show(LlmNumber? n) => n?.Text ?? Missing;

    /// <summary>What a page shows for a value llmfit did not give.</summary>
    public const string Missing = "-";

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static LlmNumber ReadToken(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return !reader.HasValueSequence
                    ? FromUtf8Number(reader.ValueSpan)
                    : ReadNumberSequence(reader.ValueSequence);
            case JsonTokenType.String:
                return ReadNumberString(ref reader);
            default:
                throw new JsonException($"Expected a number, got {reader.TokenType}.");
        }
    }

    private static LlmNumber ReadNumberSequence(ReadOnlySequence<byte> seq)
    {
        if (seq.Length <= 64)
        {
            Span<byte> buf = stackalloc byte[(int)seq.Length];
            seq.CopyTo(buf);
            return FromUtf8Number(buf);
        }
        return FromUtf8Number(seq.ToArray());
    }

    private static LlmNumber ReadNumberString(ref Utf8JsonReader reader)
    {
        var s = reader.GetString();
        if (s is not null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed))
            return new LlmNumber(s.Trim());
        throw new JsonException($"Expected a number, got the string \"{s}\".");
    }

    internal static LlmNumber FromUtf8Number(ReadOnlySpan<byte> utf8)
    {
        var len = utf8.Length;
        if (len == 0)
            throw new JsonException("Expected a number, got an empty token.");

        // Fast path for single ASCII digits "0".."9" (nearly 20% of all fit numbers).
        if (len == 1)
        {
            var digit = (uint)(utf8[0] - (byte)'0');
            if (digit <= 9u)
                return new LlmNumber(s_singleDigits[digit]);
        }

        // Fast path for <= 8 byte ASCII numbers (99.99%+ of fit numbers): pack into one ulong key
        // so lookup compares a single 64-bit integer without dereferencing Entry.Text.
        if (len <= 8)
        {
            var packed = PackAscii8(utf8);
            var slot0 = (int)((packed * 0x9E3779B97F4A7C15UL) >> (64 - BucketBits)) << 1;
            var e0 = Volatile.Read(ref s_cache[slot0]);
            if (e0 is not null && e0.Packed == packed)
                return new LlmNumber(e0);
            var e1 = Volatile.Read(ref s_cache[slot0 | 1]);
            if (e1 is not null && e1.Packed == packed)
                return new LlmNumber(e1);

            var entry = CreateFromUtf8(utf8, packed);
            if (entry.HasDouble)
                StoreInCache(slot0, e0, e1, entry);
            return new LlmNumber(entry);
        }

        if (len <= MaxCachedLength)
        {
            var slot0 = ((int)HashBytes(utf8) & BucketMask) << 1;
            var e0 = Volatile.Read(ref s_cache[slot0]);
            if (e0 is not null && AsciiEquals(e0.Text, utf8))
                return new LlmNumber(e0);
            var e1 = Volatile.Read(ref s_cache[slot0 | 1]);
            if (e1 is not null && AsciiEquals(e1.Text, utf8))
                return new LlmNumber(e1);

            var entry = CreateFromUtf8(utf8, packed: 0);
            if (entry.HasDouble)
                StoreInCache(slot0, e0, e1, entry);
            return new LlmNumber(entry);
        }

        return new LlmNumber(CreateFromUtf8(utf8, packed: 0));
    }

    private static Entry CreateFromUtf8(ReadOnlySpan<byte> utf8, ulong packed)
    {
        var text = Encoding.ASCII.GetString(utf8);
        if (TryParseFastInt(utf8, out var longVal, out var isNegZero, out var hasFloatChar))
            return new Entry(text, packed, isNegZero ? -0.0 : (double)longVal, hasDouble: true, longVal, hasLong: true);

        var hasDouble = double.TryParse(utf8, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleVal);
        var hasLong = !hasFloatChar && long.TryParse(utf8, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out longVal);
        return new Entry(text, packed, doubleVal, hasDouble, longVal, hasLong);
    }

    private static Entry FromString(string text)
    {
        var len = text.Length;
        if (len == 1)
        {
            var digit = (uint)(text[0] - '0');
            if (digit <= 9u)
                return s_singleDigits[digit];
        }

        if (len <= 8 && TryPackAsciiChars8(text, out var packed))
        {
            var slot0 = (int)((packed * 0x9E3779B97F4A7C15UL) >> (64 - BucketBits)) << 1;
            var e0 = Volatile.Read(ref s_cache[slot0]);
            if (e0 is not null && e0.Packed == packed)
                return e0;
            var e1 = Volatile.Read(ref s_cache[slot0 | 1]);
            if (e1 is not null && e1.Packed == packed)
                return e1;

            var entry = CreateFromString(text, packed);
            if (entry.HasDouble)
                StoreInCache(slot0, e0, e1, entry);
            return entry;
        }

        if (len <= MaxCachedLength && TryHashAsciiChars(text, out var hash))
        {
            var slot0 = ((int)hash & BucketMask) << 1;
            var e0 = Volatile.Read(ref s_cache[slot0]);
            if (e0 is not null && string.Equals(e0.Text, text, StringComparison.Ordinal))
                return e0;
            var e1 = Volatile.Read(ref s_cache[slot0 | 1]);
            if (e1 is not null && string.Equals(e1.Text, text, StringComparison.Ordinal))
                return e1;

            var entry = CreateFromString(text, packed: 0);
            if (entry.HasDouble)
                StoreInCache(slot0, e0, e1, entry);
            return entry;
        }

        return CreateFromString(text, packed: 0);
    }

    private static Entry CreateFromString(string text, ulong packed)
    {
        var hasDouble = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleVal);
        var hasLong = long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var longVal);
        return new Entry(text, packed, doubleVal, hasDouble, longVal, hasLong);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreInCache(int slot0, Entry? e0, Entry? e1, Entry entry)
    {
        if (e0 is null)
        {
            Volatile.Write(ref s_cache[slot0], entry);
        }
        else if (e1 is null)
        {
            Volatile.Write(ref s_cache[slot0 | 1], entry);
        }
        else
        {
            Volatile.Write(ref s_cache[slot0 | 1], e0);
            Volatile.Write(ref s_cache[slot0], entry);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong PackAscii8(ReadOnlySpan<byte> utf8)
    {
        ref var src = ref MemoryMarshal.GetReference(utf8);
        return utf8.Length switch
        {
            8 => Unsafe.ReadUnaligned<ulong>(ref src),
            7 => Unsafe.ReadUnaligned<uint>(ref src)
                 | ((ulong)Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref src, 4)) << 32)
                 | ((ulong)Unsafe.Add(ref src, 6) << 48),
            6 => Unsafe.ReadUnaligned<uint>(ref src)
                 | ((ulong)Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref src, 4)) << 32),
            5 => Unsafe.ReadUnaligned<uint>(ref src)
                 | ((ulong)Unsafe.Add(ref src, 4) << 32),
            4 => Unsafe.ReadUnaligned<uint>(ref src),
            3 => Unsafe.ReadUnaligned<ushort>(ref src)
                 | ((ulong)Unsafe.Add(ref src, 2) << 16),
            2 => Unsafe.ReadUnaligned<ushort>(ref src),
            1 => src,
            _ => 0,
        };
    }

    private static bool TryPackAsciiChars8(string text, out ulong packed)
    {
        ulong v = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == 0 || c > 0x7Fu)
            {
                packed = 0;
                return false;
            }
            v |= (ulong)c << (i * 8);
        }
        packed = v;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashBytes(ReadOnlySpan<byte> bytes)
    {
        var h = 2166136261u;
        for (var i = 0; i < bytes.Length; i++)
            h = (h ^ bytes[i]) * 16777619u;
        return h ^ (h >> 16);
    }

    private static bool TryHashAsciiChars(string text, out uint hash)
    {
        var h = 2166136261u;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c > 0x7Fu)
            {
                hash = 0;
                return false;
            }
            h = (h ^ c) * 16777619u;
        }
        hash = h ^ (h >> 16);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AsciiEquals(string text, ReadOnlySpan<byte> utf8)
    {
        if (text.Length != utf8.Length) return false;
        for (var i = 0; i < utf8.Length; i++)
            if (text[i] != utf8[i]) return false;
        return true;
    }

    private static bool TryParseFastInt(ReadOnlySpan<byte> utf8, out long value, out bool isNegZero, out bool hasFloatChar)
    {
        value = 0;
        isNegZero = false;
        hasFloatChar = false;

        var start = 0;
        var neg = false;
        if (utf8[0] == (byte)'-')
        {
            neg = true;
            start = 1;
        }

        var digits = utf8.Length - start;
        if (digits <= 0 || digits > 18) return false;

        long acc = 0;
        for (var i = start; i < utf8.Length; i++)
        {
            var b = utf8[i];
            var d = (uint)(b - (byte)'0');
            if (d > 9u)
            {
                hasFloatChar = b is (byte)'.' or (byte)'e' or (byte)'E';
                return false;
            }
            acc = acc * 10 + d;
        }

        if (neg && acc == 0)
        {
            isNegZero = true;
            value = 0;
            return true;
        }

        value = neg ? -acc : acc;
        return true;
    }

    private static Entry[] CreateSingleDigits()
    {
        var entries = new Entry[10];
        for (var i = 0; i < 10; i++)
        {
            var ch = (byte)('0' + i);
            entries[i] = new Entry(((char)ch).ToString(), ch, i, hasDouble: true, i, hasLong: true);
        }
        return entries;
    }

    private sealed class Entry
    {
        public readonly string Text;
        public readonly ulong Packed;
        public readonly double DoubleValue;
        public readonly long LongValue;
        public readonly bool HasDouble;
        public readonly bool HasLong;

        public Entry(string text, ulong packed, double doubleValue, bool hasDouble, long longValue, bool hasLong)
        {
            Text = text;
            Packed = packed;
            DoubleValue = doubleValue;
            HasDouble = hasDouble;
            LongValue = longValue;
            HasLong = hasLong;
        }
    }
}

/// <summary>Reads a JSON number token as its raw text. Also accepts a numeric string (never seen from llmfit,
/// kept for tolerance). Works while the serializer streams, including tokens split across buffers.</summary>
public sealed class LlmNumberConverter : JsonConverter<LlmNumber>
{
    public override LlmNumber Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        LlmNumber.ReadToken(ref reader);

    public override void Write(Utf8JsonWriter writer, LlmNumber value, JsonSerializerOptions options) =>
        writer.WriteRawValue(value.Text, skipInputValidation: false);
}
