using System;
using System.IO;
using System.Text;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Doji.ONNX.Burst
{
    /// <summary>
    /// Owns a validated field index. Parse borrows input; Load owns it. Keep the
    /// model and input alive and unchanged while using views. Dispose a borrowed
    /// model before its caller-owned input.
    /// </summary>
    internal struct NativeOnnxModel : IDisposable
    {
        NativeList<NativeFieldRecord> m_Fields;
        NativeArray<byte> m_Data;
        bool m_OwnsData;
        public bool WasBurstCompiled { get; private set; }
        public int FieldCount => m_Fields.Length - 1;
        public NativeOnnxMessage Root => new NativeOnnxMessage(m_Data, m_Fields.AsArray(), 0);

        /// <summary>
        /// Parses a ModelProto without copying strings, bytes or fixed-width packed
        /// data. Packed varints are validated. Input is borrowed, never disposed.
        /// The allocator owns only the field index; no per-message allocations occur.
        /// </summary>
        public static NativeOnnxModel Parse(NativeArray<byte> data, Allocator allocator,
            int initialFieldCapacity = 256, int maxDepth = 100)
        {
            if (!data.IsCreated) throw new ArgumentException("Input must be created.", nameof(data));
            if (initialFieldCapacity < 1) throw new ArgumentOutOfRangeException(nameof(initialFieldCapacity));
            if (maxDepth < 1 || maxDepth > 256) throw new ArgumentOutOfRangeException(nameof(maxDepth));
            var fields = new NativeList<NativeFieldRecord>(initialFieldCapacity, allocator);
            try
            {
                using var result = new NativeArray<int>(3, Allocator.TempJob);
                new ParseJob { Data = data, Fields = fields, Result = result, MaxDepth = maxDepth }.Run();
                if (result[0] != 0)
                    throw new InvalidDataException($"Invalid ONNX protobuf at byte {result[1]}: {(NativeParseError)result[0]}.");
                return new NativeOnnxModel { m_Data = data, m_Fields = fields, WasBurstCompiled = result[2] != 0 };
            }
            catch
            {
                fields.Dispose();
                throw;
            }
        }

        /// <summary>Copies managed input to native memory, parses, then creates the original managed model.</summary>
        public static ModelProto Deserialize(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            using var input = new NativeArray<byte>(data, Allocator.TempJob);
            using var model = Parse(input, Allocator.TempJob);
            return model.ToManaged();
        }

        /// <summary>Loads a file into owned native memory with bounded read buffers, then parses it.</summary>
        public static unsafe NativeOnnxModel Load(string path, Allocator allocator,
            int initialFieldCapacity = 256, int maxDepth = 100)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > int.MaxValue)
                throw new InvalidDataException("Native ONNX input exceeds the NativeArray size limit.");
            var input = new NativeArray<byte>((int)stream.Length, allocator, NativeArrayOptions.UninitializedMemory);
            try
            {
                byte* destination = (byte*)input.GetUnsafePtr();
                int offset = 0;
                while (offset < input.Length)
                {
                    // Bound any intermediate buffer used by a Stream.Read(Span)
                    // adapter on Mono. Never create another full-sized input array.
                    int count = Math.Min(1024 * 1024, input.Length - offset);
                    int read = stream.Read(new Span<byte>(destination + offset, count));
                    if (read == 0) throw new EndOfStreamException();
                    offset += read;
                }
                var model = Parse(input, allocator, initialFieldCapacity, maxDepth);
                model.m_OwnsData = true;
                return model;
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (m_Fields.IsCreated) m_Fields.Dispose();
            if (m_OwnsData && m_Data.IsCreated) m_Data.Dispose();
            m_Fields = default;
            m_Data = default;
            m_OwnsData = false;
        }

        struct Frame { public int End, Type, Record; }

        [BurstCompile(CompileSynchronously = true)]
        unsafe struct ParseJob : IJob
        {
            [ReadOnly] public NativeArray<byte> Data;
            public NativeList<NativeFieldRecord> Fields;
            public NativeArray<int> Result;
            public int MaxDepth;

            public void Execute()
            {
                int compiled = 1;
                ManagedExecution(ref compiled);
                var reader = new NativeProtoReader
                {
                    Data = (byte*)Data.GetUnsafeReadOnlyPtr(), Limit = Data.Length, Fields = Fields.GetUnsafeList()
                };
                reader.Fields->Add(new NativeFieldRecord { Length = Data.Length, Encoding = 8 });
                // Explicit bounded stack: recursive ONNX graphs/types cannot overflow
                // the native stack, and Burst need not compile recursive methods.
                Frame* stack = stackalloc Frame[256];
                stack[0] = new Frame { End = Data.Length, Type = NativeOnnxSchema.ModelType, Record = 0 };
                int depth = 1;
                while (depth > 0 && reader.Error == NativeParseError.None)
                {
                    Frame frame = stack[depth - 1];
                    reader.Limit = frame.End;
                    if (reader.Position == frame.End)
                    {
                        reader.Fields->Ptr[frame.Record].Next = reader.Fields->Length;
                        depth--;
                        continue;
                    }
                    uint tag = reader.Tag();
                    if (reader.Error != NativeParseError.None) break;
                    int child = NativeOnnxSchema.ReadField(ref reader, frame.Type, tag);
                    if (child >= 0 && reader.Error == NativeParseError.None)
                    {
                        if (depth == MaxDepth) { reader.Fail(NativeParseError.RecursionLimit); break; }
                        stack[depth++] = new Frame { End = reader.ChildEnd, Type = child, Record = reader.Fields->Length - 1 };
                    }
                }
                Result[0] = (int)reader.Error;
                Result[1] = reader.Position;
                Result[2] = compiled;
            }

            [BurstDiscard]
            static void ManagedExecution(ref int compiled) => compiled = 0;
        }
    }

    /// <summary>A borrowed, allocation-free view over a message's known fields in wire order.</summary>
    internal readonly struct NativeOnnxMessage
    {
        readonly NativeArray<byte> m_Data;
        readonly NativeArray<NativeFieldRecord> m_Fields;
        readonly int m_Index;
        internal NativeOnnxMessage(NativeArray<byte> data, NativeArray<NativeFieldRecord> fields, int index)
        { m_Data = data; m_Fields = fields; m_Index = index; }
        public Enumerator GetEnumerator() => new Enumerator(m_Data, m_Fields, m_Index);

        public struct Enumerator
        {
            readonly NativeArray<byte> m_Data;
            readonly NativeArray<NativeFieldRecord> m_Fields;
            readonly int m_End;
            int m_Next;
            int m_Current;
            internal Enumerator(NativeArray<byte> data, NativeArray<NativeFieldRecord> fields, int index)
            {
                m_Data = data; m_Fields = fields; m_End = fields[index].Next;
                m_Next = index + 1; m_Current = -1;
            }
            public NativeOnnxField Current => new NativeOnnxField(m_Data, m_Fields, m_Current);
            public bool MoveNext()
            {
                if (m_Next >= m_End) return false;
                m_Current = m_Next;
                m_Next = m_Fields[m_Current].Next;
                return true;
            }
        }
    }

    /// <summary>A known field. Duplicate occurrences remain in wire order for protobuf merge semantics.</summary>
    internal readonly struct NativeOnnxField
    {
        readonly NativeArray<byte> m_Data;
        readonly NativeArray<NativeFieldRecord> m_Fields;
        readonly int m_Index;
        NativeFieldRecord Record => m_Fields[m_Index];
        internal NativeOnnxField(NativeArray<byte> data, NativeArray<NativeFieldRecord> fields, int index)
        { m_Data = data; m_Fields = fields; m_Index = index; }
        public int Number => (int)(Record.Tag >> 3);
        public int WireType => (int)(Record.Tag & 7);
        public bool IsPacked => Record.Encoding >= 16;
        public ulong UnsignedValue => Record.Value;
        public NativeOnnxMessage Message
        {
            get
            {
                if (Record.Encoding != 8) throw new InvalidOperationException("Field is not a message.");
                return new NativeOnnxMessage(m_Data, m_Fields, m_Index);
            }
        }
        /// <summary>Returns payload bytes for a string, bytes or packed field without copying.</summary>
        public NativeSlice<byte> GetBytes()
        {
            var record = Record;
            if (record.Encoding != 2 && record.Encoding < 16)
                throw new InvalidOperationException("Field has no byte payload.");
            return new NativeSlice<byte>(m_Data, record.Offset, record.Length);
        }
        public unsafe string GetString()
        {
            var bytes = GetBytes();
            return Encoding.UTF8.GetString((byte*)bytes.GetUnsafeReadOnlyPtr(), bytes.Length);
        }
        public NativePackedReader GetPackedReader()
        {
            var record = Record;
            if (!IsPacked) throw new InvalidOperationException("Field is not packed.");
            return new NativePackedReader(m_Data, record.Offset, record.Length, record.Encoding - 16);
        }
    }

    /// <summary>Reads validated packed values as raw bits, with no allocation or boxing.</summary>
    internal struct NativePackedReader
    {
        readonly NativeArray<byte> m_Data;
        readonly int m_End;
        readonly int m_Wire;
        int m_Position;
        public ulong Value { get; private set; }
        internal NativePackedReader(NativeArray<byte> data, int offset, int length, int wire)
        { m_Data = data; m_Position = offset; m_End = offset + length; m_Wire = wire; Value = 0; }
        public bool MoveNext()
        {
            if (m_Position >= m_End) return false;
            ulong value = 0;
            if (m_Wire == 0)
            {
                int shift = 0;
                byte b;
                do
                {
                    b = m_Data[m_Position++];
                    value |= (ulong)(b & 127) << shift;
                    shift += 7;
                } while (b >= 128);
            }
            else
            {
                int size = m_Wire == 1 ? 8 : 4;
                for (int i = 0; i < size; i++) value |= (ulong)m_Data[m_Position++] << (8 * i);
            }
            Value = value;
            return true;
        }
    }
}
