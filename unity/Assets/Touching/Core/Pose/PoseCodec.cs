// PoseFrame ↔ 바이트 (LiveKit 데이터 패킷용). 손실 허용 전송이라 한 패킷 = 한 프레임, 1300바이트 이하.
//
// 형식 (리틀 엔디언, 총 280바이트. Version 2 = 손 값 추가, 결정 0021)
//   [0]      'T' (0x54)        터칭 패킷 표시
//   [1]      Version           형식 버전 — 바꾸면 양쪽 앱을 같이 업데이트
//   [2..3]   Seq     ushort
//   [4..11]  Time    double
//   [12..15] HeldMask uint
//   [16..17] 관절 수 ushort (=17)
//   [18..221]  x,y,z float × 17
//   [222]      HandMask  (비트 0 왼손 값 있음 · 1 오른손 값 있음 · 2 왼손 직전 값 · 3 오른손 직전 값)
//   [223]      0 (남겨 둠)
//   [224..279] 손 값 float × 14 = (손가락 방향 x,y,z · 손바닥 방향 x,y,z · 주먹 0~1) × 왼손, 오른손
// Version이 다른 패킷은 받지 않는다 (옛 222바이트 패킷은 무시)
namespace Touching.Core
{
    public static class PoseCodec
    {
        public const byte Magic = 0x54;
        public const byte Version = 2;
        const int Header = 18;
        const int HandAt = Header + Joints17.Count * 3 * 4;     // 222
        public const int Size = HandAt + 2 + PoseFrame.HandFloats * 2 * 4;

        public static byte[] Encode(PoseFrame f)
        {
            var b = new byte[Size];
            Encode(f, b);
            return b;
        }

        public static void Encode(PoseFrame f, byte[] b)
        {
            if (b.Length < Size) throw new System.ArgumentException("버퍼가 작습니다: " + b.Length + " < " + Size);
            b[0] = Magic;
            b[1] = Version;
            PutU16(b, 2, f.Seq);
            PutU64(b, 4, (ulong)System.BitConverter.DoubleToInt64Bits(f.Time));
            PutU32(b, 12, f.HeldMask);
            PutU16(b, 16, Joints17.Count);
            for (int i = 0; i < f.Xyz.Length; i++)
                PutU32(b, Header + i * 4, FloatBits(f.Xyz[i]));
            b[HandAt] = f.HandMask;
            b[HandAt + 1] = 0;
            for (int i = 0; i < f.Hands.Length; i++)
                PutU32(b, HandAt + 2 + i * 4, FloatBits(f.Hands[i]));
        }

        /// <summary>터칭 패킷이 아니거나 버전·크기가 다르면 false (다른 데이터 패킷과 섞여도 안전)</summary>
        public static bool TryDecode(byte[] b, int length, PoseFrame into)
        {
            if (b == null || length < Size || b[0] != Magic || b[1] != Version) return false;
            if (GetU16(b, 16) != Joints17.Count) return false;
            into.Seq = GetU16(b, 2);
            into.Time = System.BitConverter.Int64BitsToDouble((long)GetU64(b, 4));
            into.HeldMask = GetU32(b, 12);
            for (int i = 0; i < into.Xyz.Length; i++)
                into.Xyz[i] = BitsFloat(GetU32(b, Header + i * 4));
            into.HandMask = b[HandAt];
            for (int i = 0; i < into.Hands.Length; i++)
                into.Hands[i] = BitsFloat(GetU32(b, HandAt + 2 + i * 4));
            return true;
        }

        /// <summary>a가 b보다 나중 프레임인가 (65535 → 0 넘어감 고려)</summary>
        public static bool IsNewer(ushort a, ushort b) => (short)(a - b) > 0;

        static void PutU16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        static void PutU32(byte[] b, int o, uint v) { for (int k = 0; k < 4; k++) b[o + k] = (byte)(v >> (8 * k)); }
        static void PutU64(byte[] b, int o, ulong v) { for (int k = 0; k < 8; k++) b[o + k] = (byte)(v >> (8 * k)); }
        static ushort GetU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        static uint GetU32(byte[] b, int o) { uint v = 0; for (int k = 0; k < 4; k++) v |= (uint)b[o + k] << (8 * k); return v; }
        static ulong GetU64(byte[] b, int o) { ulong v = 0; for (int k = 0; k < 8; k++) v |= (ulong)b[o + k] << (8 * k); return v; }

        // BitConverter.SingleToInt32Bits는 일부 Unity 프로필에 없어서 union 방식 사용
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        struct FU
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float F;
            [System.Runtime.InteropServices.FieldOffset(0)] public uint U;
        }
        static uint FloatBits(float f) { var x = new FU { F = f }; return x.U; }
        static float BitsFloat(uint u) { var x = new FU { U = u }; return x.F; }
    }
}
