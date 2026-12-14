using System.Buffers;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.Wire;

/// <summary>
/// Direct single-pass <see cref="Utf8JsonReader"/> parsers and converters for the high-volume wire documents
/// (<see cref="FitDocument"/> / <see cref="FitModel"/> and <see cref="CatalogModel"/>). Avoids reflection property
/// dispatch, double-scanning through custom converters in async streams, per-number nullable converter boxing, and
/// repeated allocations for common strings and empty lists while preserving every value and error behaviour.
/// </summary>
internal static class WireFastConverters
{
    private const int DefaultBufferSize = 64 * 1024;
    private const int RefillThreshold = 16 * 1024;

    private const int StringBucketBits = 11;
    private const int StringBucketCount = 1 << StringBucketBits; // 2048 buckets x 2 ways = 4096 slots
    private const int StringBucketMask = StringBucketCount - 1;
    private const int MaxCachedStringLength = 80;

    private static readonly string?[] s_stringCache = new string?[StringBucketCount * 2];

    private static readonly IReadOnlyList<LlmNumber> s_tp1 = new ReadOnlyCollection<LlmNumber>([new LlmNumber("1")]);
    private static readonly IReadOnlyList<LlmNumber> s_tp12 = new ReadOnlyCollection<LlmNumber>([new LlmNumber("1"), new LlmNumber("2")]);
    private static readonly IReadOnlyList<LlmNumber> s_tp124 = new ReadOnlyCollection<LlmNumber>([new LlmNumber("1"), new LlmNumber("2"), new LlmNumber("4")]);
    private static readonly IReadOnlyList<LlmNumber> s_tp1248 = new ReadOnlyCollection<LlmNumber>([new LlmNumber("1"), new LlmNumber("2"), new LlmNumber("4"), new LlmNumber("8")]);

    private static readonly JsonReaderOptions s_readerOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    internal static readonly JsonSerializerOptions WriteFallbackOptions = CreateWriteOptions();

    private static JsonSerializerOptions CreateWriteOptions()
    {
        var opts = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = false,
            DefaultBufferSize = DefaultBufferSize,
            AllowTrailingCommas = false,
            ReadCommentHandling = JsonCommentHandling.Disallow,
        };
        opts.MakeReadOnly(populateMissingResolver: true);
        return opts;
    }

    /// <summary>Single-pass buffered streaming parser for <see cref="FitDocument"/>.</summary>
    internal static async ValueTask<FitDocument> ReadFitDocumentAsync(Stream stream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(DefaultBufferSize);
        var start = 0;
        var end = 0;
        var eof = false;
        var bomChecked = false;
        var state = new JsonReaderState(s_readerOptions);

        try
        {
            // Fill initial buffer (strip UTF-8 BOM if present).
            (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, DefaultBufferSize, ct).ConfigureAwait(false);
            if (!bomChecked)
            {
                bomChecked = true;
                if (end - start >= 3 && buffer[start] == 0xEF && buffer[start + 1] == 0xBB && buffer[start + 2] == 0xBF)
                    start += 3;
            }

            // Read root token: null or StartObject.
            while (true)
            {
                var reader = new Utf8JsonReader(buffer.AsSpan(start, end - start), eof, state);
                if (!reader.Read())
                {
                    if (eof) throw new JsonException("The input does not contain any JSON tokens.");
                    (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, (end - start) + RefillThreshold, ct).ConfigureAwait(false);
                    continue;
                }

                if (reader.TokenType == JsonTokenType.Null)
                {
                    start += (int)reader.BytesConsumed;
                    state = reader.CurrentState;
                    await EnsureNoTrailingTokensAsync(stream, buffer, start, end, eof, state, ct).ConfigureAwait(false);
                    throw new LlmFitFormatException("the document is null");
                }

                if (reader.TokenType != JsonTokenType.StartObject)
                    throw new JsonException($"Expected StartObject, got {reader.TokenType}.");

                start += (int)reader.BytesConsumed;
                state = reader.CurrentState;
                break;
            }

            SystemSpecs? system = null;
            List<FitModel>? models = null;

            // Read top-level object properties.
            while (true)
            {
                if (!eof && end - start < RefillThreshold)
                    (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, DefaultBufferSize, ct).ConfigureAwait(false);

                var step = ReadRootPropertyStep(buffer.AsSpan(start, end - start), eof, ref state, out var consumed, ref system, ref models, out var inModelsArray);
                start += consumed;

                if (step == StepResult.EndObject)
                    break;

                if (step == StepResult.NeedMoreData)
                {
                    if (eof) throw new JsonException("Unexpected end of JSON inside FitDocument.");
                    var need = Math.Max(DefaultBufferSize, (end - start) + RefillThreshold);
                    (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, need, ct).ConfigureAwait(false);
                    continue;
                }

                if (inModelsArray)
                {
                    models = [];
                    var doneArray = false;
                    while (!doneArray)
                    {
                        if (!eof && end - start < RefillThreshold)
                            (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, DefaultBufferSize, ct).ConfigureAwait(false);

                        var batch = ReadFitModelsBatch(buffer.AsSpan(start, end - start), eof, ref state, out var batchConsumed, models);
                        start += batchConsumed;
                        if (batch == StepResult.EndArray)
                        {
                            doneArray = true;
                        }
                        else if (batch == StepResult.NeedMoreData)
                        {
                            if (eof) throw new JsonException("Unexpected end of JSON inside models array.");
                            var need = Math.Max(DefaultBufferSize, (end - start) + RefillThreshold);
                            (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, need, ct).ConfigureAwait(false);
                        }
                    }
                }
            }

            await EnsureNoTrailingTokensAsync(stream, buffer, start, end, eof, state, ct).ConfigureAwait(false);

            var doc = new FitDocument { System = system, Models = models };
            if (doc.Models is null) throw new LlmFitFormatException("there is no \"models\" list");
            if (NullRows.Find(doc) is { } at) throw new LlmFitFormatException($"the output holds an empty entry at {at}");
            return doc;
        }
        catch (JsonException ex) when (ex.GetType() != typeof(JsonException))
        {
            throw new JsonException(ex.Message, ex.Path, ex.LineNumber, ex.BytePositionInLine, ex);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Single-pass buffered streaming parser for <see cref="LlmFitParsers.Catalog"/>.</summary>
    internal static async ValueTask<IReadOnlyList<CatalogModel>> ReadCatalogAsync(Stream stream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(DefaultBufferSize);
        var start = 0;
        var end = 0;
        var eof = false;
        var state = new JsonReaderState(s_readerOptions);

        try
        {
            (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, DefaultBufferSize, ct).ConfigureAwait(false);
            if (end - start >= 3 && buffer[start] == 0xEF && buffer[start + 1] == 0xBB && buffer[start + 2] == 0xBF)
                start += 3;

            while (true)
            {
                var reader = new Utf8JsonReader(buffer.AsSpan(start, end - start), eof, state);
                if (!reader.Read())
                {
                    if (eof) throw new JsonException("The input does not contain any JSON tokens.");
                    (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, (end - start) + RefillThreshold, ct).ConfigureAwait(false);
                    continue;
                }

                if (reader.TokenType != JsonTokenType.StartArray)
                    throw new JsonException($"Expected StartArray, got {reader.TokenType}.");

                start += (int)reader.BytesConsumed;
                state = reader.CurrentState;
                break;
            }

            var rows = new List<CatalogModel>();
            var done = false;
            while (!done)
            {
                if (!eof && end - start < RefillThreshold)
                    (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, DefaultBufferSize, ct).ConfigureAwait(false);

                var batch = ReadCatalogBatch(buffer.AsSpan(start, end - start), eof, ref state, out var batchConsumed, rows);
                start += batchConsumed;
                if (batch == StepResult.EndArray)
                {
                    done = true;
                }
                else if (batch == StepResult.NeedMoreData)
                {
                    if (eof) throw new JsonException("Unexpected end of JSON inside catalog array.");
                    var need = Math.Max(DefaultBufferSize, (end - start) + RefillThreshold);
                    (buffer, start, end, eof) = await FillBufferAsync(stream, buffer, start, end, eof, need, ct).ConfigureAwait(false);
                }
            }

            await EnsureNoTrailingTokensAsync(stream, buffer, start, end, eof, state, ct).ConfigureAwait(false);
            return rows;
        }
        catch (JsonException ex) when (ex.GetType() != typeof(JsonException))
        {
            throw new JsonException(ex.Message, ex.Path, ex.LineNumber, ex.BytePositionInLine, ex);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private enum StepResult { Continue, NeedMoreData, EndObject, EndArray }

    private static StepResult ReadRootPropertyStep(
        ReadOnlySpan<byte> span,
        bool isFinalBlock,
        ref JsonReaderState state,
        out int consumed,
        ref SystemSpecs? system,
        ref List<FitModel>? models,
        out bool enteredModelsArray)
    {
        enteredModelsArray = false;
        var reader = new Utf8JsonReader(span, isFinalBlock, state);
        var savedConsumed = 0;
        var savedState = state;

        if (!reader.Read())
        {
            consumed = savedConsumed;
            state = savedState;
            return StepResult.NeedMoreData;
        }

        if (reader.TokenType == JsonTokenType.EndObject)
        {
            consumed = (int)reader.BytesConsumed;
            state = reader.CurrentState;
            return StepResult.EndObject;
        }

        if (reader.TokenType != JsonTokenType.PropertyName)
            throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

        var prop = ReadPropertyNameUtf8(ref reader);
        var isModels = prop.SequenceEqual("models"u8);
        var isSystem = !isModels && prop.SequenceEqual("system"u8);

        if (!reader.Read())
        {
            consumed = savedConsumed;
            state = savedState;
            return StepResult.NeedMoreData;
        }

        if (isModels)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                models = null;
                consumed = (int)reader.BytesConsumed;
                state = reader.CurrentState;
                return StepResult.Continue;
            }
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException($"Expected array or null for \"models\", got {reader.TokenType}.");

            enteredModelsArray = true;
            consumed = (int)reader.BytesConsumed;
            state = reader.CurrentState;
            return StepResult.Continue;
        }

        if (isSystem)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                system = null;
                consumed = (int)reader.BytesConsumed;
                state = reader.CurrentState;
                return StepResult.Continue;
            }
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException($"Expected object or null for \"system\", got {reader.TokenType}.");

            var peek = reader;
            if (!peek.TrySkip())
            {
                consumed = savedConsumed;
                state = savedState;
                return StepResult.NeedMoreData;
            }

            system = JsonSerializer.Deserialize<SystemSpecs>(ref reader, LlmFitParsers.Options);
            consumed = (int)reader.BytesConsumed;
            state = reader.CurrentState;
            return StepResult.Continue;
        }

        if (!reader.TrySkip())
        {
            consumed = savedConsumed;
            state = savedState;
            return StepResult.NeedMoreData;
        }

        consumed = (int)reader.BytesConsumed;
        state = reader.CurrentState;
        return StepResult.Continue;
    }

    private static StepResult ReadFitModelsBatch(
        ReadOnlySpan<byte> span,
        bool isFinalBlock,
        ref JsonReaderState state,
        out int consumed,
        List<FitModel> models)
    {
        var reader = new Utf8JsonReader(span, isFinalBlock, state);
        while (true)
        {
            var savedConsumed = (int)reader.BytesConsumed;
            var savedState = reader.CurrentState;

            if (!reader.Read())
            {
                consumed = savedConsumed;
                state = savedState;
                return StepResult.NeedMoreData;
            }

            if (reader.TokenType == JsonTokenType.EndArray)
            {
                consumed = (int)reader.BytesConsumed;
                state = reader.CurrentState;
                return StepResult.EndArray;
            }

            if (reader.TokenType == JsonTokenType.Null)
            {
                models.Add(null!);
                continue;
            }

            if (TryReadFitModel(ref reader, out var model))
            {
                models.Add(model);
                continue;
            }

            consumed = savedConsumed;
            state = savedState;
            return StepResult.NeedMoreData;
        }
    }

    private static StepResult ReadCatalogBatch(
        ReadOnlySpan<byte> span,
        bool isFinalBlock,
        ref JsonReaderState state,
        out int consumed,
        List<CatalogModel> rows)
    {
        var reader = new Utf8JsonReader(span, isFinalBlock, state);
        while (true)
        {
            var savedConsumed = (int)reader.BytesConsumed;
            var savedState = reader.CurrentState;

            if (!reader.Read())
            {
                consumed = savedConsumed;
                state = savedState;
                return StepResult.NeedMoreData;
            }

            if (reader.TokenType == JsonTokenType.EndArray)
            {
                consumed = (int)reader.BytesConsumed;
                state = reader.CurrentState;
                return StepResult.EndArray;
            }

            if (reader.TokenType == JsonTokenType.Null)
                throw new LlmFitFormatException("the list holds a null entry");

            if (TryReadCatalogModel(ref reader, out var row))
            {
                if (NullRows.FindInCatalogRow(row, rows.Count) is { } at)
                    throw new LlmFitFormatException($"the output holds an empty entry at {at}");
                rows.Add(row);
                continue;
            }

            consumed = savedConsumed;
            state = savedState;
            return StepResult.NeedMoreData;
        }
    }

    private static async ValueTask EnsureNoTrailingTokensAsync(
        Stream stream,
        byte[] buffer,
        int start,
        int end,
        bool eof,
        JsonReaderState state,
        CancellationToken ct)
    {
        while (true)
        {
            if (TryCheckTrailing(buffer.AsSpan(start, end - start), eof, ref state, out var consumed))
                return;
            start += consumed;
            if (eof) return;
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                eof = true;
                start = 0;
                end = 0;
            }
            else
            {
                start = 0;
                end = read;
            }
        }
    }

    private static bool TryCheckTrailing(ReadOnlySpan<byte> span, bool isFinalBlock, ref JsonReaderState state, out int consumed)
    {
        var reader = new Utf8JsonReader(span, isFinalBlock, state);
        if (reader.Read())
            throw new JsonException($"Unexpected trailing JSON token {reader.TokenType}.");
        consumed = (int)reader.BytesConsumed;
        state = reader.CurrentState;
        return isFinalBlock;
    }

    private static async ValueTask<(byte[] Buffer, int Start, int End, bool Eof)> FillBufferAsync(
        Stream stream,
        byte[] buffer,
        int start,
        int end,
        bool eof,
        int minBytes,
        CancellationToken ct)
    {
        if (eof) return (buffer, start, end, true);

        var remaining = end - start;
        if (remaining >= minBytes) return (buffer, start, end, false);

        if (start > 0)
        {
            if (remaining > 0)
                Buffer.BlockCopy(buffer, start, buffer, 0, remaining);
            start = 0;
            end = remaining;
        }

        if (buffer.Length < minBytes)
        {
            var newSize = buffer.Length * 2;
            while (newSize < minBytes) newSize *= 2;
            var next = ArrayPool<byte>.Shared.Rent(newSize);
            if (end > 0)
                Buffer.BlockCopy(buffer, 0, next, 0, end);
            ArrayPool<byte>.Shared.Return(buffer);
            buffer = next;
        }

        while (end < buffer.Length && end < minBytes)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(end, buffer.Length - end), ct).ConfigureAwait(false);
            if (n == 0)
            {
                eof = true;
                break;
            }
            end += n;
        }

        return (buffer, start, end, eof);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<byte> ReadPropertyNameUtf8(ref Utf8JsonReader reader) =>
        !reader.ValueIsEscaped && !reader.HasValueSequence
            ? reader.ValueSpan
            : Encoding.UTF8.GetBytes(reader.GetString()!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? ReadNullableString(ref Utf8JsonReader reader, bool reuseCommon)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException($"Expected string or null, got {reader.TokenType}.");
        return reuseCommon ? ReadCommonString(ref reader) : reader.GetString();
    }

    private static string ReadCommonString(ref Utf8JsonReader reader)
    {
        if (reader.ValueIsEscaped || reader.HasValueSequence)
            return reader.GetString()!;

        var utf8 = reader.ValueSpan;
        if (utf8.Length == 0)
            return string.Empty;

        if (utf8.Length > MaxCachedStringLength)
            return reader.GetString()!;

        var slot0 = ((int)HashUtf8(utf8) & StringBucketMask) << 1;
        var s0 = Volatile.Read(ref s_stringCache[slot0]);
        if (s0 is not null && Ascii.Equals(utf8, s0))
            return s0;
        var s1 = Volatile.Read(ref s_stringCache[slot0 | 1]);
        if (s1 is not null && Ascii.Equals(utf8, s1))
            return s1;

        if (!Ascii.IsValid(utf8))
            return reader.GetString()!;

        var created = Encoding.ASCII.GetString(utf8);
        if (s0 is null)
            Volatile.Write(ref s_stringCache[slot0], created);
        else if (s1 is null)
            Volatile.Write(ref s_stringCache[slot0 | 1], created);
        else
        {
            Volatile.Write(ref s_stringCache[slot0 | 1], s0);
            Volatile.Write(ref s_stringCache[slot0], created);
        }
        return created;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashUtf8(ReadOnlySpan<byte> bytes)
    {
        var h = 2166136261u;
        for (var i = 0; i < bytes.Length; i++)
            h = (h ^ bytes[i]) * 16777619u;
        return h ^ (h >> 16);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool? ReadNullableBool(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        _ => throw new JsonException($"Expected boolean or null, got {reader.TokenType}."),
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static LlmNumber? ReadNullableNumber(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Null ? null : LlmNumber.ReadToken(ref reader);

    private static bool TryReadStringList(ref Utf8JsonReader reader, bool reuseCommon, out IReadOnlyList<string>? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException($"Expected array or null, got {reader.TokenType}.");

        result = null;
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.EndArray)
        {
            result = Array.Empty<string>();
            return true;
        }

        var list = new List<string?>();
        while (reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(ReadNullableString(ref reader, reuseCommon));
            if (!reader.Read()) return false;
        }
        result = list!;
        return true;
    }

    private static bool TryReadSupportsTpList(ref Utf8JsonReader reader, out IReadOnlyList<LlmNumber>? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException($"Expected array or null, got {reader.TokenType}.");

        result = null;
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.EndArray)
        {
            result = Array.Empty<LlmNumber>();
            return true;
        }

        var first = LlmNumber.ReadToken(ref reader);
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.EndArray)
        {
            result = first.Text == "1" ? s_tp1 : new[] { first };
            return true;
        }

        var second = LlmNumber.ReadToken(ref reader);
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.EndArray)
        {
            result = first.Text == "1" && second.Text == "2" ? s_tp12 : new[] { first, second };
            return true;
        }

        var third = LlmNumber.ReadToken(ref reader);
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.EndArray)
        {
            result = first.Text == "1" && second.Text == "2" && third.Text == "4" ? s_tp124 : new[] { first, second, third };
            return true;
        }

        var fourth = LlmNumber.ReadToken(ref reader);
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.EndArray)
        {
            result = first.Text == "1" && second.Text == "2" && third.Text == "4" && fourth.Text == "8"
                ? s_tp1248
                : new[] { first, second, third, fourth };
            return true;
        }

        var list = new List<LlmNumber>(8) { first, second, third, fourth };
        while (reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(LlmNumber.ReadToken(ref reader));
            if (!reader.Read()) return false;
        }
        result = list;
        return true;
    }

    private static bool TryReadGgufSourceList(ref Utf8JsonReader reader, out IReadOnlyList<GgufSource>? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException($"Expected array or null, got {reader.TokenType}.");

        result = null;
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.EndArray)
        {
            result = Array.Empty<GgufSource>();
            return true;
        }

        var list = new List<GgufSource?>();
        while (reader.TokenType != JsonTokenType.EndArray)
        {
            if (!TryReadGgufSource(ref reader, out var item)) return false;
            list.Add(item);
            if (!reader.Read()) return false;
        }
        result = list!;
        return true;
    }

    private static bool TryReadGgufSource(ref Utf8JsonReader reader, out GgufSource? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected object or null, got {reader.TokenType}.");

        result = null;
        string? repo = null;
        string? provider = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                result = new GgufSource { Repo = repo, Provider = provider };
                return true;
            }
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

            var name = ReadPropertyNameUtf8(ref reader);
            if (!reader.Read()) return false;

            if (name.SequenceEqual("repo"u8)) repo = ReadNullableString(ref reader, reuseCommon: false);
            else if (name.SequenceEqual("provider"u8)) provider = ReadNullableString(ref reader, reuseCommon: true);
            else if (!reader.TrySkip()) return false;
        }
        return false;
    }

    private static bool TryReadScoreComponents(ref Utf8JsonReader reader, out ScoreComponents? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected object or null, got {reader.TokenType}.");

        result = null;
        LlmNumber? quality = null, speed = null, fit = null, context = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                result = new ScoreComponents { Quality = quality, Speed = speed, Fit = fit, Context = context };
                return true;
            }
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

            var name = ReadPropertyNameUtf8(ref reader);
            if (!reader.Read()) return false;

            if (name.SequenceEqual("context"u8)) context = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("fit"u8)) fit = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("quality"u8)) quality = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("speed"u8)) speed = ReadNullableNumber(ref reader);
            else if (!reader.TrySkip()) return false;
        }
        return false;
    }

    private static bool TryReadEstimateBasis(ref Utf8JsonReader reader, out EstimateBasis? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected object or null, got {reader.TokenType}.");

        result = null;
        string? method = null;
        LlmNumber? gpuBw = null, ddrBw = null, efficiency = null, assumedCtx = null, localCal = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                result = new EstimateBasis
                {
                    Method = method,
                    GpuBandwidthGbps = gpuBw,
                    DdrBandwidthGbps = ddrBw,
                    Efficiency = efficiency,
                    AssumedContext = assumedCtx,
                    LocalCalibration = localCal,
                };
                return true;
            }
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

            var name = ReadPropertyNameUtf8(ref reader);
            if (!reader.Read()) return false;

            if (name.SequenceEqual("assumed_context"u8)) assumedCtx = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("ddr_bandwidth_gbps"u8)) ddrBw = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("efficiency"u8)) efficiency = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("gpu_bandwidth_gbps"u8)) gpuBw = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("local_calibration"u8)) localCal = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("method"u8)) method = ReadNullableString(ref reader, reuseCommon: true);
            else if (!reader.TrySkip()) return false;
        }
        return false;
    }

    private static bool TryReadMeasuredTps(ref Utf8JsonReader reader, out MeasuredTps? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected object or null, got {reader.TokenType}.");

        result = null;
        LlmNumber? tokS = null, sampleCount = null;
        string? hardwareLabel = null, source = null, matchGrade = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                result = new MeasuredTps
                {
                    TokS = tokS,
                    SampleCount = sampleCount,
                    HardwareLabel = hardwareLabel,
                    Source = source,
                    MatchGrade = matchGrade,
                };
                return true;
            }
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

            var name = ReadPropertyNameUtf8(ref reader);
            if (!reader.Read()) return false;

            if (name.SequenceEqual("tok_s"u8)) tokS = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("sample_count"u8)) sampleCount = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("hardware_label"u8)) hardwareLabel = ReadNullableString(ref reader, reuseCommon: true);
            else if (name.SequenceEqual("source"u8)) source = ReadNullableString(ref reader, reuseCommon: true);
            else if (name.SequenceEqual("match_grade"u8)) matchGrade = ReadNullableString(ref reader, reuseCommon: true);
            else if (!reader.TrySkip()) return false;
        }
        return false;
    }

    private static bool TryReadLayoutRefusal(ref Utf8JsonReader reader, out LayoutRefusal? result)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            result = null;
            return true;
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected object or null, got {reader.TokenType}.");

        result = null;
        string? reason = null, requires = null, message = null;
        LlmNumber? tpSize = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                result = new LayoutRefusal
                {
                    Reason = reason,
                    TpSize = tpSize,
                    Requires = requires,
                    Message = message,
                };
                return true;
            }
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

            var name = ReadPropertyNameUtf8(ref reader);
            if (!reader.Read()) return false;

            if (name.SequenceEqual("reason"u8)) reason = ReadNullableString(ref reader, reuseCommon: true);
            else if (name.SequenceEqual("tp_size"u8)) tpSize = ReadNullableNumber(ref reader);
            else if (name.SequenceEqual("requires"u8)) requires = ReadNullableString(ref reader, reuseCommon: true);
            else if (name.SequenceEqual("message"u8)) message = ReadNullableString(ref reader, reuseCommon: true);
            else if (!reader.TrySkip()) return false;
        }
        return false;
    }

    private static bool TryReadFitModel(ref Utf8JsonReader reader, out FitModel model)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected StartObject, got {reader.TokenType}.");

        model = null!;
        string? name = null, provider = null, parameterCount = null, useCase = null, category = null, releaseDate = null;
        string? fitLevel = null, fitLabel = null, runMode = null, runModeLabel = null, runtime = null, runtimeLabel = null;
        string? bestQuant = null, quantization = null, format = null, license = null, ollamaName = null;
        string? estimateConfidence = null, estimateConfidenceLabel = null, verifyCommand = null, llamaCppCommand = null;
        LlmNumber? paramsB = null, contextLength = null, usableContext = null, effectiveContextLength = null;
        LlmNumber? score = null, estimatedTps = null, memoryRequiredGb = null, memoryAvailableGb = null;
        LlmNumber? moeOffloadedGb = null, totalMemoryGb = null, utilizationPct = null, diskSizeGb = null;
        LlmNumber? prefillTps = null, ttftMs = null, tpSize = null, ppSize = null;
        bool? isMoe = null, installed = null, runnable = null;
        ScoreComponents? scoreComponents = null;
        EstimateBasis? estimateBasis = null;
        MeasuredTps? measuredTps = null;
        LayoutRefusal? layoutRefusal = null;
        IReadOnlyList<string>? notes = null, capabilities = null, capabilityIds = null;
        IReadOnlyList<GgufSource>? ggufSources = null;
        IReadOnlyList<LlmNumber>? supportsTp = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                model = new FitModel
                {
                    Name = name,
                    Provider = provider,
                    ParameterCount = parameterCount,
                    ParamsB = paramsB,
                    ContextLength = contextLength,
                    UsableContext = usableContext,
                    EffectiveContextLength = effectiveContextLength,
                    UseCase = useCase,
                    Category = category,
                    ReleaseDate = releaseDate,
                    IsMoe = isMoe,
                    FitLevel = fitLevel,
                    FitLabel = fitLabel,
                    RunMode = runMode,
                    RunModeLabel = runModeLabel,
                    Score = score,
                    ScoreComponents = scoreComponents,
                    EstimatedTps = estimatedTps,
                    Runtime = runtime,
                    RuntimeLabel = runtimeLabel,
                    BestQuant = bestQuant,
                    Quantization = quantization,
                    Format = format,
                    MemoryRequiredGb = memoryRequiredGb,
                    MemoryAvailableGb = memoryAvailableGb,
                    MoeOffloadedGb = moeOffloadedGb,
                    TotalMemoryGb = totalMemoryGb,
                    UtilizationPct = utilizationPct,
                    Notes = notes,
                    GgufSources = ggufSources,
                    Capabilities = capabilities,
                    CapabilityIds = capabilityIds,
                    License = license,
                    SupportsTp = supportsTp,
                    Installed = installed,
                    DiskSizeGb = diskSizeGb,
                    OllamaName = ollamaName,
                    EstimateBasis = estimateBasis,
                    EstimateConfidence = estimateConfidence,
                    EstimateConfidenceLabel = estimateConfidenceLabel,
                    VerifyCommand = verifyCommand,
                    MeasuredTps = measuredTps,
                    PrefillTps = prefillTps,
                    TtftMs = ttftMs,
                    TpSize = tpSize,
                    PpSize = ppSize,
                    LayoutRefusal = layoutRefusal,
                    Runnable = runnable,
                    LlamaCppCommand = llamaCppCommand,
                };
                return true;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

            var prop = ReadPropertyNameUtf8(ref reader);
            if (!reader.Read()) return false;

            switch (prop.Length)
            {
                case 4:
                    if (prop.SequenceEqual("name"u8)) name = ReadNullableString(ref reader, reuseCommon: false);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 5:
                    if (prop.SequenceEqual("score"u8)) score = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("notes"u8)) { if (!TryReadStringList(ref reader, reuseCommon: true, out notes)) return false; }
                    else if (!reader.TrySkip()) return false;
                    break;
                case 6:
                    if (prop.SequenceEqual("format"u8)) format = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("is_moe"u8)) isMoe = ReadNullableBool(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 7:
                    if (prop.SequenceEqual("runtime"u8)) runtime = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("license"u8)) license = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("tp_size"u8)) tpSize = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("pp_size"u8)) ppSize = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("ttft_ms"u8)) ttftMs = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 8:
                    if (prop.SequenceEqual("provider"u8)) provider = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("category"u8)) category = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("params_b"u8)) paramsB = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("run_mode"u8)) runMode = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("use_case"u8)) useCase = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("runnable"u8)) runnable = ReadNullableBool(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 9:
                    if (prop.SequenceEqual("fit_level"u8)) fitLevel = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("fit_label"u8)) fitLabel = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("installed"u8)) installed = ReadNullableBool(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 10:
                    if (prop.SequenceEqual("best_quant"u8)) bestQuant = ReadNullableString(ref reader, reuseCommon: true);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 11:
                    if (prop.SequenceEqual("supports_tp"u8)) { if (!TryReadSupportsTpList(ref reader, out supportsTp)) return false; }
                    else if (prop.SequenceEqual("ollama_name"u8)) ollamaName = ReadNullableString(ref reader, reuseCommon: false);
                    else if (prop.SequenceEqual("prefill_tps"u8)) prefillTps = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 12:
                    if (prop.SequenceEqual("quantization"u8)) quantization = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("capabilities"u8)) { if (!TryReadStringList(ref reader, reuseCommon: true, out capabilities)) return false; }
                    else if (prop.SequenceEqual("release_date"u8)) releaseDate = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("gguf_sources"u8)) { if (!TryReadGgufSourceList(ref reader, out ggufSources)) return false; }
                    else if (prop.SequenceEqual("disk_size_gb"u8)) diskSizeGb = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("measured_tps"u8)) { if (!TryReadMeasuredTps(ref reader, out measuredTps)) return false; }
                    else if (!reader.TrySkip()) return false;
                    break;
                case 13:
                    if (prop.SequenceEqual("estimated_tps"u8)) estimatedTps = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("runtime_label"u8)) runtimeLabel = ReadNullableString(ref reader, reuseCommon: true);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 14:
                    if (prop.SequenceEqual("context_length"u8)) contextLength = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("usable_context"u8)) usableContext = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("run_mode_label"u8)) runModeLabel = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("capability_ids"u8)) { if (!TryReadStringList(ref reader, reuseCommon: true, out capabilityIds)) return false; }
                    else if (prop.SequenceEqual("estimate_basis"u8)) { if (!TryReadEstimateBasis(ref reader, out estimateBasis)) return false; }
                    else if (prop.SequenceEqual("verify_command"u8)) verifyCommand = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("layout_refusal"u8)) { if (!TryReadLayoutRefusal(ref reader, out layoutRefusal)) return false; }
                    else if (!reader.TrySkip()) return false;
                    break;
                case 15:
                    if (prop.SequenceEqual("parameter_count"u8)) parameterCount = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("utilization_pct"u8)) utilizationPct = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("total_memory_gb"u8)) totalMemoryGb = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 16:
                    if (prop.SequenceEqual("score_components"u8)) { if (!TryReadScoreComponents(ref reader, out scoreComponents)) return false; }
                    else if (prop.SequenceEqual("moe_offloaded_gb"u8)) moeOffloadedGb = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("llamacpp_command"u8)) llamaCppCommand = ReadNullableString(ref reader, reuseCommon: false);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 18:
                    if (prop.SequenceEqual("memory_required_gb"u8)) memoryRequiredGb = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 19:
                    if (prop.SequenceEqual("memory_available_gb"u8)) memoryAvailableGb = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("estimate_confidence"u8)) estimateConfidence = ReadNullableString(ref reader, reuseCommon: true);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 24:
                    if (prop.SequenceEqual("effective_context_length"u8)) effectiveContextLength = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 25:
                    if (prop.SequenceEqual("estimate_confidence_label"u8)) estimateConfidenceLabel = ReadNullableString(ref reader, reuseCommon: true);
                    else if (!reader.TrySkip()) return false;
                    break;
                default:
                    if (!reader.TrySkip()) return false;
                    break;
            }
        }

        return false;
    }

    private static bool TryReadCatalogModel(ref Utf8JsonReader reader, out CatalogModel model)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected StartObject, got {reader.TokenType}.");

        model = null!;
        string? name = null, provider = null, parameterCount = null, quantization = null, useCase = null;
        string? releaseDate = null, format = null, license = null, architecture = null;
        LlmNumber? parametersRaw = null, minRamGb = null, recommendedRamGb = null, minVramGb = null;
        LlmNumber? contextLength = null, numExperts = null, activeExperts = null, activeParameters = null;
        LlmNumber? numAttentionHeads = null, numKeyValueHeads = null, numHiddenLayers = null, headDim = null;
        LlmNumber? hiddenSize = null, moeIntermediateSize = null, vocabSize = null, sharedExpertIntermediateSize = null;
        bool? isMoe = null;
        JsonElement? attentionLayout = null;
        IReadOnlyList<GgufSource>? ggufSources = null;
        IReadOnlyList<string>? capabilities = null, languages = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                model = new CatalogModel
                {
                    Name = name,
                    Provider = provider,
                    ParameterCount = parameterCount,
                    ParametersRaw = parametersRaw,
                    MinRamGb = minRamGb,
                    RecommendedRamGb = recommendedRamGb,
                    MinVramGb = minVramGb,
                    Quantization = quantization,
                    ContextLength = contextLength,
                    UseCase = useCase,
                    IsMoe = isMoe,
                    NumExperts = numExperts,
                    ActiveExperts = activeExperts,
                    ActiveParameters = activeParameters,
                    ReleaseDate = releaseDate,
                    GgufSources = ggufSources,
                    Capabilities = capabilities,
                    Format = format,
                    NumAttentionHeads = numAttentionHeads,
                    NumKeyValueHeads = numKeyValueHeads,
                    NumHiddenLayers = numHiddenLayers,
                    HeadDim = headDim,
                    AttentionLayout = attentionLayout,
                    License = license,
                    HiddenSize = hiddenSize,
                    MoeIntermediateSize = moeIntermediateSize,
                    VocabSize = vocabSize,
                    SharedExpertIntermediateSize = sharedExpertIntermediateSize,
                    Architecture = architecture,
                    Languages = languages,
                };
                return true;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected PropertyName, got {reader.TokenType}.");

            var prop = ReadPropertyNameUtf8(ref reader);
            if (!reader.Read()) return false;

            switch (prop.Length)
            {
                case 4:
                    if (prop.SequenceEqual("name"u8)) name = ReadNullableString(ref reader, reuseCommon: false);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 6:
                    if (prop.SequenceEqual("format"u8)) format = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("is_moe"u8)) isMoe = ReadNullableBool(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 7:
                    if (prop.SequenceEqual("license"u8)) license = ReadNullableString(ref reader, reuseCommon: true);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 8:
                    if (prop.SequenceEqual("provider"u8)) provider = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("use_case"u8)) useCase = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("head_dim"u8)) headDim = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 9:
                    if (prop.SequenceEqual("languages"u8)) { if (!TryReadStringList(ref reader, reuseCommon: true, out languages)) return false; }
                    else if (!reader.TrySkip()) return false;
                    break;
                case 10:
                    if (prop.SequenceEqual("min_ram_gb"u8)) minRamGb = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("vocab_size"u8)) vocabSize = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 11:
                    if (prop.SequenceEqual("min_vram_gb"u8)) minVramGb = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("num_experts"u8)) numExperts = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("hidden_size"u8)) hiddenSize = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 12:
                    if (prop.SequenceEqual("quantization"u8)) quantization = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("release_date"u8)) releaseDate = ReadNullableString(ref reader, reuseCommon: true);
                    else if (prop.SequenceEqual("gguf_sources"u8)) { if (!TryReadGgufSourceList(ref reader, out ggufSources)) return false; }
                    else if (prop.SequenceEqual("capabilities"u8)) { if (!TryReadStringList(ref reader, reuseCommon: true, out capabilities)) return false; }
                    else if (prop.SequenceEqual("architecture"u8)) architecture = ReadNullableString(ref reader, reuseCommon: true);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 14:
                    if (prop.SequenceEqual("parameters_raw"u8)) parametersRaw = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("context_length"u8)) contextLength = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("active_experts"u8)) activeExperts = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 15:
                    if (prop.SequenceEqual("parameter_count"u8)) parameterCount = ReadNullableString(ref reader, reuseCommon: true);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 16:
                    if (prop.SequenceEqual("attention_layout"u8))
                    {
                        if (reader.TokenType == JsonTokenType.Null)
                        {
                            attentionLayout = null;
                        }
                        else
                        {
                            var peek = reader;
                            if (!peek.TrySkip()) return false;
                            attentionLayout = JsonElement.ParseValue(ref reader);
                        }
                    }
                    else if (!reader.TrySkip()) return false;
                    break;
                case 17:
                    if (prop.SequenceEqual("active_parameters"u8)) activeParameters = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("num_hidden_layers"u8)) numHiddenLayers = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 18:
                    if (prop.SequenceEqual("recommended_ram_gb"u8)) recommendedRamGb = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 19:
                    if (prop.SequenceEqual("num_attention_heads"u8)) numAttentionHeads = ReadNullableNumber(ref reader);
                    else if (prop.SequenceEqual("num_key_value_heads"u8)) numKeyValueHeads = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 21:
                    if (prop.SequenceEqual("moe_intermediate_size"u8)) moeIntermediateSize = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                case 31:
                    if (prop.SequenceEqual("shared_expert_intermediate_size"u8)) sharedExpertIntermediateSize = ReadNullableNumber(ref reader);
                    else if (!reader.TrySkip()) return false;
                    break;
                default:
                    if (!reader.TrySkip()) return false;
                    break;
            }
        }

        return false;
    }

    internal sealed class FitModelConverter : JsonConverter<FitModel>
    {
        public override FitModel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (!TryReadFitModel(ref reader, out var model))
                throw new JsonException("Unexpected end of JSON inside FitModel.");
            return model;
        }

        public override void Write(Utf8JsonWriter writer, FitModel value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, WriteFallbackOptions);
    }

    internal sealed class CatalogModelConverter : JsonConverter<CatalogModel>
    {
        public override CatalogModel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (!TryReadCatalogModel(ref reader, out var model))
                throw new JsonException("Unexpected end of JSON inside CatalogModel.");
            return model;
        }

        public override void Write(Utf8JsonWriter writer, CatalogModel value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, WriteFallbackOptions);
    }
}
