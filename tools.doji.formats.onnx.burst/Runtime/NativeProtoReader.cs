using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Doji.ONNX.Burst
{
    internal enum NativeParseError
    {
        None, TruncatedValue, InvalidVarint, InvalidTag, UnsupportedWireType,
        InvalidLength, InvalidPackedLength, RecursionLimit, InvalidMessage
    }

    internal struct NativeFieldRecord
    {
        public uint Tag;
        public int Offset;
        public int Length;
        public int Next;
        // 0/1/5: scalar; 2: bytes; 8: message; 16 + wire type: packed.
        public int Encoding;
        public ulong Value;
    }

    // Only wire primitives live here. Schema dispatch is generated in OnnxNative.cs.
    internal unsafe struct NativeProtoReader
    {
        public byte* Data;
        public int Position;
        public int Limit;
        public int ChildEnd;
        public NativeParseError Error;
        // The job checks container ownership once at entry. All record indices
        // below are produced by this parser; bypass repeated container checks.
        public UnsafeList<NativeFieldRecord>* Fields;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Fail(NativeParseError error)
        {
            if (Error == NativeParseError.None) Error = error;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong Varint()
        {
            if (Position >= Limit) { Fail(NativeParseError.TruncatedValue); return 0; }
            uint first = Data[Position++];
            if (first < 128) return first;
            return VarintSlow(first);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        ulong VarintSlow(uint first)
        {
            ulong value = first & 127;
            for (int shift = 7; shift <= 63; shift += 7)
            {
                if (Position >= Limit) { Fail(NativeParseError.TruncatedValue); return 0; }
                uint b = Data[Position++];
                if (shift == 63 && b > 1) { Fail(NativeParseError.InvalidVarint); return 0; }
                value |= (ulong)(b & 127) << shift;
                if (b < 128) return value;
            }
            Fail(NativeParseError.InvalidVarint);
            return 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint Tag()
        {
            ulong tag = Varint();
            if (tag > uint.MaxValue || (tag >> 3) == 0) Fail(NativeParseError.InvalidTag);
            return (uint)tag;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong Fixed(int size)
        {
            if (Limit - Position < size) { Fail(NativeParseError.TruncatedValue); return 0; }
            // Byte assembly permits unaligned loads and handles little-endian
            // protobuf independently of the machine's byte order.
            byte* p = Data + Position;
            ulong value = (uint)(p[0] | p[1] << 8 | p[2] << 16 | p[3] << 24);
            if (size == 8)
                value |= (ulong)(uint)(p[4] | p[5] << 8 | p[6] << 16 | p[7] << 24) << 32;
            Position += size;
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        int Length()
        {
            ulong length = Varint();
            if (length > (ulong)(Limit - Position)) { Fail(NativeParseError.InvalidLength); return 0; }
            return (int)length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void Add(uint tag, int offset, int length, int encoding, ulong value = 0)
        {
            if (Error != NativeParseError.None) return;
            Fields->Add(new NativeFieldRecord
            {
                Tag = tag, Offset = offset, Length = length, Encoding = encoding,
                Value = value, Next = Fields->Length + 1
            });
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ReadScalar(uint tag, int wire)
        {
            int offset = Position;
            ulong value = wire == 0 ? Varint() : Fixed(wire == 1 ? 8 : 4);
            Add(tag, offset, Position - offset, wire, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ReadBytes(uint tag)
        {
            int length = Length();
            Add(tag, Position, length, 2);
            Position += length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ReadMessage(uint tag)
        {
            int length = Length();
            Add(tag, Position, length, 8);
            ChildEnd = Position + length;
        }

        public void ReadPacked(uint tag, int wire)
        {
            int length = Length();
            if (Error != NativeParseError.None) return;
            int start = Position;
            int end = start + length;
            int count;
            if (wire == 0)
            {
                count = CountPackedVarints(end);
            }
            else
            {
                int size = wire == 1 ? 8 : 4;
                if (length % size != 0) { Fail(NativeParseError.InvalidPackedLength); return; }
                count = length / size;
                Position = end;
            }
            Add(tag, start, length, 16 + wire, (ulong)count);
        }

        // Validate/count eight bytes at a time without decoding values twice.
        // A complete varint inside a block has at most eight bytes. Only a run
        // crossing a block boundary can violate the ten-byte/uint64 limits.
        int CountPackedVarints(int end)
        {
            const ulong highBits = 0x8080808080808080UL;
            int count = 0, pending = 0;
            while (end - Position >= 8)
            {
                ulong bytes;
                UnsafeUtility.MemCpy(&bytes, Data + Position, 8);
                ulong high = bytes & highBits;
                if (high == 0)
                {
                    if (pending == 9 && Data[Position] > 1) { Fail(NativeParseError.InvalidVarint); return 0; }
                    pending = 0;
                    count += 8;
                }
                else if (high == highBits)
                {
                    pending += 8;
                    if (pending > 9) { Fail(NativeParseError.InvalidVarint); return 0; }
                }
                else
                {
                    // Byte order is irrelevant for the population sum. Inspect
                    // boundary bytes directly so validation is endian independent.
                    int leading = 0;
                    while (Data[Position + leading] >= 128) leading++;
                    int run = pending + leading;
                    if (run > 9 || (run == 9 && Data[Position + leading] > 1))
                    { Fail(NativeParseError.InvalidVarint); return 0; }
                    pending = 0;
                    while (Data[Position + 7 - pending] >= 128) pending++;
                    // Each byte contributes zero or one; no carry can overflow a byte.
                    count += (int)(unchecked(((~high & highBits) >> 7) * 0x0101010101010101UL) >> 56);
                }
                Position += 8;
            }
            while (Position < end)
            {
                uint b = Data[Position++];
                if (b >= 128)
                {
                    if (++pending > 9) { Fail(NativeParseError.InvalidVarint); return 0; }
                }
                else
                {
                    if (pending == 9 && b > 1) { Fail(NativeParseError.InvalidVarint); return 0; }
                    pending = 0;
                    count++;
                }
            }
            if (pending != 0) Fail(NativeParseError.TruncatedValue);
            return count;
        }

        public void Skip(int wire)
        {
            switch (wire)
            {
                case 0: Varint(); break;
                case 1: SkipFixed(8); break;
                case 2:
                    int length = Length();
                    Position += length;
                    break;
                case 5: SkipFixed(4); break;
                default: Fail(NativeParseError.UnsupportedWireType); break;
            }
        }

        void SkipFixed(int size)
        {
            if (Limit - Position < size) Fail(NativeParseError.TruncatedValue);
            else Position += size;
        }
    }
}
