// 리틀 엔디언 읽기·쓰기 (할당 없음). BitConverter는 기기 엔디언을 따르고
// SingleToInt32Bits가 일부 Unity 프로필에 없어서 직접 쓴다.
namespace Touching.Core
{
    internal static class Bin
    {
        public static void PutU16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        public static void PutU32(byte[] b, int o, uint v) { for (int k = 0; k < 4; k++) b[o + k] = (byte)(v >> (8 * k)); }
        public static void PutU64(byte[] b, int o, ulong v) { for (int k = 0; k < 8; k++) b[o + k] = (byte)(v >> (8 * k)); }
        public static void PutF32(byte[] b, int o, float f) => PutU32(b, o, new FU { F = f }.U);
        public static void PutF64(byte[] b, int o, double d) => PutU64(b, o, (ulong)System.BitConverter.DoubleToInt64Bits(d));

        public static ushort GetU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        public static uint GetU32(byte[] b, int o) { uint v = 0; for (int k = 0; k < 4; k++) v |= (uint)b[o + k] << (8 * k); return v; }
        public static ulong GetU64(byte[] b, int o) { ulong v = 0; for (int k = 0; k < 8; k++) v |= (ulong)b[o + k] << (8 * k); return v; }
        public static float GetF32(byte[] b, int o) => new FU { U = GetU32(b, o) }.F;
        public static double GetF64(byte[] b, int o) => System.BitConverter.Int64BitsToDouble((long)GetU64(b, o));

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        struct FU
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float F;
            [System.Runtime.InteropServices.FieldOffset(0)] public uint U;
        }
    }
}
