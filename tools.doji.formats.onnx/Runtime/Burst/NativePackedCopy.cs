using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Doji.ONNX.Burst
{
    internal static class NativePackedCopy
    {
        internal static unsafe byte[] Bytes(NativeSlice<byte> bytes)
        {
            var result = new byte[bytes.Length];
            if (result.Length != 0)
                fixed (byte* destination = result)
                    UnsafeUtility.MemCpy(destination, bytes.GetUnsafeReadOnlyPtr(), bytes.Length);
            return result;
        }

        // Managed conversion only. List<T> exposes no writable span in Unity's
        // profile, so use its bulk AddRange path. This temporary array trades peak
        // memory for avoiding a managed call and safety checks for every scalar.
        internal static unsafe void Append<T>(List<T> target, NativeSlice<byte> bytes) where T : unmanaged
        {
            int size = UnsafeUtility.SizeOf<T>();
            var values = new T[bytes.Length / size];
            if (values.Length == 0) return;
            fixed (T* output = values)
            {
                if (BitConverter.IsLittleEndian)
                    UnsafeUtility.MemCpy(output, bytes.GetUnsafeReadOnlyPtr(), bytes.Length);
                else
                {
                    byte* destination = (byte*)output;
                    for (int i = 0; i < values.Length; i++)
                        for (int b = 0; b < size; b++)
                            destination[i * size + b] = bytes[i * size + size - b - 1];
                }
            }
            target.AddRange(values);
        }

        internal static unsafe void AppendVarints<T>(List<T> target, NativeSlice<byte> bytes, int count, int transform) where T : unmanaged
        {
            var values = new T[count];
            if (count == 0) return;
            fixed (T* output = values)
            {
                new DecodeVarintsJob
                {
                    Data = (byte*)bytes.GetUnsafeReadOnlyPtr(), Output = output,
                    Count = count, Size = UnsafeUtility.SizeOf<T>(), Transform = transform
                }.Run();
            }
            target.AddRange(values);
        }

        [BurstCompile(CompileSynchronously = true)]
        unsafe struct DecodeVarintsJob : IJob
        {
            [NativeDisableUnsafePtrRestriction] public byte* Data;
            [NativeDisableUnsafePtrRestriction] public void* Output;
            public int Count, Size, Transform;

            public void Execute()
            {
                byte* source = Data;
                for (int i = 0; i < Count; i++)
                {
                    uint b = *source++;
                    ulong value = b;
                    if (b >= 128)
                    {
                        value = b & 127;
                        int shift = 7;
                        do
                        {
                            b = *source++;
                            value |= (ulong)(b & 127) << shift;
                            shift += 7;
                        } while (b >= 128);
                    }
                    if (Transform == 1)
                        value = unchecked((uint)((uint)value >> 1) ^ (uint)-(int)(value & 1));
                    else if (Transform == 2)
                        value = (value >> 1) ^ unchecked((ulong)-(long)(value & 1));
                    else if (Transform == 3)
                        value = value != 0 ? 1UL : 0;
                    if (Size == 8) ((ulong*)Output)[i] = value;
                    else if (Size == 4) ((uint*)Output)[i] = (uint)value;
                    else ((byte*)Output)[i] = (byte)value;
                }
            }
        }
    }
}
