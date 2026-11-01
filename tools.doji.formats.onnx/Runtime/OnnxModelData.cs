using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DataType = Doji.ONNX.TensorProto.Types.DataType;

namespace Doji.ONNX
{
    /// <summary>
    /// Managed model metadata with deferred, borrowed tensor data. Use it when tensor
    /// bytes should go straight to their final storage instead of into TensorProto lists.
    /// </summary>
    public sealed class OnnxModelData
    {
        readonly Dictionary<TensorProto, OnnxTensorData> m_Lookup;
        public ModelProto Model { get; }
        /// <summary>One entry per TensorProto object in the model, including attribute and sparse tensors.</summary>
        public IReadOnlyList<OnnxTensorData> Tensors { get; }

        OnnxModelData(ModelProto model, TensorRangeCollector tensors)
        {
            Model = model;
            Tensors = tensors.Items.AsReadOnly();
            m_Lookup = tensors.Map;
        }

        /// <summary>
        /// Parses metadata and borrows <paramref name="input"/> for tensor data. Keep the
        /// input unchanged while you use tensor data. Tensor data properties on Model
        /// stay unset or empty; dims, data type, external data and other metadata are parsed.
        /// </summary>
        public static OnnxModelData Parse(ReadOnlyMemory<byte> input, int maxDepth = 100)
        {
            var tensors = new TensorRangeCollector(input);
            var reader = new ProtoSpanReader(input.Span, maxDepth, tensors);
            var model = new ModelProto();
            model.MergeFrom(ref reader, input.Length);
            return new OnnxModelData(model, tensors);
        }

        /// <inheritdoc cref="Parse(ReadOnlyMemory{byte}, int)"/>
        public static OnnxModelData Parse(byte[] input, int maxDepth = 100)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            return Parse(new ReadOnlyMemory<byte>(input), maxDepth);
        }

        /// <summary>Reads the file into one managed buffer, then parses it. Tensor data borrows that buffer.</summary>
        public static OnnxModelData Load(string path) => Parse(File.ReadAllBytes(path));

        /// <summary>Finds the data of a TensorProto from <see cref="Model"/>, for example an initializer or a Constant node value.</summary>
        public bool TryGetData(TensorProto tensor, out OnnxTensorData data)
        {
            if (tensor == null) throw new ArgumentNullException(nameof(tensor));
            return m_Lookup.TryGetValue(tensor, out data);
        }
    }

    /// <summary>A length-delimited payload excludes its prefix; scalar payloads exclude the field tag.</summary>
    public readonly struct TensorPayloadRange
    {
        public int FieldNumber { get; }
        public int WireType { get; }
        public long Offset { get; }
        public long Length { get; }
        internal TensorPayloadRange(int field, int wire, long offset, long length)
        { FieldNumber = field; WireType = wire; Offset = offset; Length = length; }
    }

    /// <summary>
    /// The deferred data of one TensorProto. Decoded data uses the raw_data layout:
    /// row-major elements, little-endian, 4-bit types packed two per byte.
    /// </summary>
    public sealed class OnnxTensorData
    {
        const int ReadChunkBytes = 1024 * 1024;
        readonly ReadOnlyMemory<byte> m_Source;
        internal readonly List<TensorPayloadRange> Ranges = new List<TensorPayloadRange>();
        public TensorProto Metadata { get; }
        /// <summary>Encoded occurrences in wire order. Most consumers use the decode methods instead.</summary>
        public IReadOnlyList<TensorPayloadRange> Payloads { get; }
        public bool IsExternal => Metadata.DataLocation == TensorProto.Types.DataLocation.External;

        internal OnnxTensorData(TensorProto tensor, ReadOnlyMemory<byte> source)
        { Metadata = tensor; m_Source = source; Payloads = Ranges.AsReadOnly(); }

        public ReadOnlyMemory<byte> GetEncodedPayload(int index)
        {
            var range = Ranges[index];
            return m_Source.Slice(checked((int)range.Offset), checked((int)range.Length));
        }

        /// <summary>
        /// Returns the raw_data bytes without a copy when the tensor stores its data
        /// only in raw_data and the input is a managed array. The segment borrows the
        /// input; do not change it. Offsets are not aligned to the element size.
        /// </summary>
        public bool TryGetRawBytes(out ArraySegment<byte> bytes)
        {
            bytes = default;
            if (IsExternal || Ranges.Count != 1 || Ranges[0].FieldNumber != 9) return false;
            return MemoryMarshal.TryGetArray(GetEncodedPayload(0), out bytes);
        }

        /// <summary>The number of bytes <see cref="DecodeTo"/> writes. Zero when the tensor has no inline data.</summary>
        public long DecodedByteLength
        {
            get
            {
                int field = InlineField();
                if (field == 0) return 0;
                if (field == 9) return Ranges[0].Length;
                int size = EncodedValueSize(field);
                long total = 0;
                foreach (var range in Ranges)
                    total += IsVarintField(field) ? CountVarints(Slice(range)) * size : range.Length;
                return total;
            }
        }

        /// <summary>
        /// Writes the inline tensor data in the raw_data layout, whatever field stores it.
        /// <paramref name="destination"/> must be exactly <see cref="DecodedByteLength"/> bytes.
        /// It can be a managed array, a NativeArray or locked GPU buffer memory.
        /// </summary>
        public void DecodeTo(Span<byte> destination)
        {
            long length = DecodedByteLength;
            if (destination.Length != length)
                throw new ArgumentException($"Destination must be {length} bytes, not {destination.Length}.", nameof(destination));
            int field = InlineField();
            if (field == 0) return;
            int size = EncodedValueSize(field);
            int written = 0;
            foreach (var range in Ranges)
            {
                ReadOnlySpan<byte> payload = Slice(range);
                if (!IsVarintField(field))
                {
                    // raw_data and fixed-width values are already little-endian on the wire.
                    payload.CopyTo(destination.Slice(written));
                    written += payload.Length;
                    continue;
                }
                int position = 0;
                while (position < payload.Length)
                {
                    ulong value = ReadVarint(payload, ref position);
                    Span<byte> target = destination.Slice(written, size);
                    switch (size)
                    {
                        case 1: target[0] = (byte)value; break;
                        case 2: BinaryPrimitives.WriteUInt16LittleEndian(target, (ushort)value); break;
                        case 4: BinaryPrimitives.WriteUInt32LittleEndian(target, (uint)value); break;
                        default: BinaryPrimitives.WriteUInt64LittleEndian(target, value); break;
                    }
                    written += size;
                }
            }
        }

        /// <summary>Describes external data without opening it. The consumer resolves location relative to the model file.</summary>
        public ExternalTensorRange GetExternalRange()
        {
            if (!IsExternal) throw new InvalidOperationException("Tensor does not use external data.");
            string location = null, offset = null, length = null;
            foreach (var pair in Metadata.ExternalData)
                switch (pair.Key)
                {
                    case "location": location = pair.Value; break;
                    case "offset": offset = pair.Value; break;
                    case "length": length = pair.Value; break;
                }
            if (string.IsNullOrEmpty(location)) throw new InvalidDataException("External tensor location is missing.");
            long start = offset == null ? 0 : ParseNonNegative(offset);
            long? size = length == null ? (long?)null : ParseNonNegative(length);
            if (size.HasValue && size.Value > long.MaxValue - start)
                throw new InvalidDataException("External tensor range overflows Int64.");
            return new ExternalTensorRange(location, start, size);
        }

        /// <summary>
        /// Reads external raw bytes into <paramref name="destination"/>, starting
        /// <paramref name="tensorByteOffset"/> bytes into the tensor. Read in chunks for
        /// tensors larger than one destination. Bytes are copied as stored, without conversion.
        /// The location must be relative and stay inside <paramref name="modelDirectory"/>.
        /// </summary>
        public void ReadExternalTo(string modelDirectory, Span<byte> destination, long tensorByteOffset = 0)
        {
            if (modelDirectory == null) throw new ArgumentNullException(nameof(modelDirectory));
            if (tensorByteOffset < 0) throw new ArgumentOutOfRangeException(nameof(tensorByteOffset));
            var range = GetExternalRange();
            string path = ResolveLocation(modelDirectory, range.Location);
            // No FileOptions.SequentialScan: on Windows it made repeat loads of cached files about 3.5x slower.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            long fileLength = stream.Length;
            if (range.Offset > fileLength) throw new InvalidDataException("External tensor starts beyond its file.");
            long available = range.Length ?? (fileLength - range.Offset);
            if (available > fileLength - range.Offset) throw new InvalidDataException("External tensor exceeds its file.");
            if (tensorByteOffset > available || destination.Length > available - tensorByteOffset)
                throw new InvalidDataException("Destination read exceeds the external tensor range.");
            stream.Position = range.Offset + tensorByteOffset;
            while (!destination.IsEmpty)
            {
                // Bound the temporary buffer some runtimes use for Stream.Read(Span).
                int read = stream.Read(destination.Slice(0, Math.Min(ReadChunkBytes, destination.Length)));
                if (read == 0) throw new EndOfStreamException("External tensor file ended early.");
                destination = destination.Slice(read);
            }
        }

        ReadOnlySpan<byte> Slice(TensorPayloadRange range) =>
            m_Source.Span.Slice(checked((int)range.Offset), checked((int)range.Length));

        // Returns the field that holds the inline data, or 0 when there is none.
        int InlineField()
        {
            if (IsExternal) throw new InvalidOperationException("Tensor uses external data; use ReadExternalTo.");
            if (Ranges.Count == 0) return 0;
            int field = Ranges[0].FieldNumber;
            for (int i = 1; i < Ranges.Count; i++)
                if (Ranges[i].FieldNumber != field)
                    throw new InvalidDataException($"Tensor '{Metadata.Name}' stores data in more than one field.");
            if (field == 6) throw new NotSupportedException("String tensors have no raw_data layout; read string_data payloads.");
            return field;
        }

        // Bytes per encoded value in the raw_data layout. Validates the data type for typed fields.
        int EncodedValueSize(int field)
        {
            var type = (DataType)Metadata.DataType;
            switch (field)
            {
                case 9:
                    if (type == DataType.String) throw new InvalidDataException("String tensors cannot use raw_data.");
                    return 1;
                case 4:
                    if (type == DataType.Float || type == DataType.Complex64) return 4;
                    break;
                case 10:
                    if (type == DataType.Double || type == DataType.Complex128) return 8;
                    break;
                case 7:
                    if (type == DataType.Int64) return 8;
                    break;
                case 11:
                    if (type == DataType.Uint32) return 4;
                    if (type == DataType.Uint64) return 8;
                    break;
                case 5:
                    switch (type)
                    {
                        case DataType.Int32: return 4;
                        case DataType.Int16: case DataType.Uint16: case DataType.Float16: case DataType.Bfloat16: return 2;
                        // One int32 holds one 8-bit value or one byte of two 4-bit values.
                        case DataType.Int8: case DataType.Uint8: case DataType.Bool:
                        case DataType.Float8e4m3fn: case DataType.Float8e4m3fnuz: case DataType.Float8e5m2:
                        case DataType.Float8e5m2fnuz: case DataType.Float8e8m0:
                        case DataType.Int4: case DataType.Uint4: case DataType.Float4e2m1: return 1;
                    }
                    break;
            }
            throw new InvalidDataException($"Tensor '{Metadata.Name}' has data type {Metadata.DataType}, which field {field} cannot store.");
        }

        static bool IsVarintField(int field) => field == 5 || field == 7 || field == 11;

        // Payloads were validated during parsing: every varint ends inside its range.
        static long CountVarints(ReadOnlySpan<byte> payload)
        {
            long count = 0;
            foreach (byte b in payload) if (b < 128) count++;
            return count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong ReadVarint(ReadOnlySpan<byte> payload, ref int position)
        {
            ulong value = 0;
            int shift = 0;
            byte b;
            do
            {
                b = payload[position++];
                value |= (ulong)(b & 127) << shift;
                shift += 7;
            } while (b >= 128);
            return value;
        }

        static long ParseNonNegative(string value)
        {
            if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long number))
                throw new InvalidDataException("Invalid external tensor offset or length.");
            return number;
        }

        static string ResolveLocation(string directory, string location)
        {
            if (Path.IsPathRooted(location)) throw new InvalidDataException("External tensor location must be relative.");
            foreach (string part in location.Split('/', '\\'))
                if (part == "..") throw new InvalidDataException("External tensor location cannot contain parent components.");
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(root, location.Replace('\\', Path.DirectorySeparatorChar)));
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!path.StartsWith(root, comparison)) throw new InvalidDataException("External tensor location escaped its directory.");
            return path;
        }
    }

    public readonly struct ExternalTensorRange
    {
        public string Location { get; }
        public long Offset { get; }
        /// <summary>Null means the external format did not specify a length.</summary>
        public long? Length { get; }
        internal ExternalTensorRange(string location, long offset, long? length)
        { Location = location; Offset = offset; Length = length; }
    }

    internal sealed class TensorRangeCollector
    {
        readonly ReadOnlyMemory<byte> m_Source;
        // Generated messages do not override Equals, so the default comparer uses identity.
        internal readonly Dictionary<TensorProto, OnnxTensorData> Map = new Dictionary<TensorProto, OnnxTensorData>();
        internal readonly List<OnnxTensorData> Items = new List<OnnxTensorData>();
        internal TensorRangeCollector(ReadOnlyMemory<byte> source) => m_Source = source;
        internal OnnxTensorData GetOrAdd(TensorProto tensor)
        {
            if (Map.TryGetValue(tensor, out var data)) return data;
            data = new OnnxTensorData(tensor, m_Source); Map.Add(tensor, data); Items.Add(data);
            return data;
        }
        internal void Capture(TensorProto tensor, TensorPayloadRange range)
        {
            var data = GetOrAdd(tensor);
            // raw_data is singular; other payload fields append packed/unpacked occurrences.
            if (range.FieldNumber == 9) data.Ranges.RemoveAll(item => item.FieldNumber == 9);
            data.Ranges.Add(range);
        }
    }
}
