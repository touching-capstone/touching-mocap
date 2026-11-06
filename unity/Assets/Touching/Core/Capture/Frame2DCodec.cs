// Frame2D ↔ 바이트 (폰 → 노트북 UDP). 한 패킷 = 한 프레임, 1300바이트 이하.
//
// 형식 (리틀 엔디언, 총 709바이트)
//   [0]      'F' (0x46)         2D 프레임 패킷 표시
//   [1]      Version
//   [2]      Cam      byte
//   [3]      Flags    byte      bit0 = 사람 찾음, bit1 = 시계 맞춤 완료
//   [4..5]   Session  ushort
//   [6..9]   Seq      uint
//   [10..17] Time     double    초, 노트북 시계
//   [18..19] ClockErr ushort    0.1ms 단위
//   [20..21] Process  ushort    0.1ms 단위
//   [22..23] Width    ushort    px
//   [24..25] Height   ushort    px
//   [26..41] fx, fy, cx, cy float × 4 (px)
//   [42..43] 관절 수  ushort (=133)
//   [44..]   133 × (x ushort, y ushort, score byte)
//            x = round(x_px / Width × 65535), y도 같음 (화면 밖은 가장자리로 자름)
//            score = round(score × 255) (0~1로 자름)
// float 133×3을 그대로 보내면 1640바이트라 패킷 한도를 넘는다 → 좌표 16비트(1920px에서 0.03px), 신뢰도 8비트.
namespace Touching.Core
{
    public static class Frame2DCodec
    {
        public const byte Magic = 0x46;
        public const byte Version = 1;
        const int Header = 44;
        const int PerPoint = 5;
        public const int Size = Header + Frame2D.Keypoints * PerPoint;

        const byte FlagPerson = 1, FlagSynced = 2;

        public static byte[] Encode(Frame2D f)
        {
            var b = new byte[Size];
            Encode(f, b);
            return b;
        }

        public static void Encode(Frame2D f, byte[] b)
        {
            if (b.Length < Size) throw new System.ArgumentException("버퍼가 작습니다: " + b.Length + " < " + Size);
            if (f.Width <= 0 || f.Height <= 0) throw new System.ArgumentException("해상도가 없습니다");
            b[0] = Magic;
            b[1] = Version;
            b[2] = f.Cam;
            b[3] = (byte)((f.PersonFound ? FlagPerson : 0) | (f.ClockSynced ? FlagSynced : 0));
            Bin.PutU16(b, 4, f.Session);
            Bin.PutU32(b, 6, f.Seq);
            Bin.PutF64(b, 10, f.Time);
            Bin.PutU16(b, 18, Tenth(f.ClockErrMs));
            Bin.PutU16(b, 20, Tenth(f.ProcessMs));
            Bin.PutU16(b, 22, f.Width);
            Bin.PutU16(b, 24, f.Height);
            Bin.PutF32(b, 26, f.Fx);
            Bin.PutF32(b, 30, f.Fy);
            Bin.PutF32(b, 34, f.Cx);
            Bin.PutF32(b, 38, f.Cy);
            Bin.PutU16(b, 42, Frame2D.Keypoints);
            float sx = 65535f / f.Width, sy = 65535f / f.Height;
            for (int i = 0; i < Frame2D.Keypoints; i++)
            {
                int o = Header + i * PerPoint;
                Bin.PutU16(b, o, Quant(f.Kp[i * 3] * sx, 65535));
                Bin.PutU16(b, o + 2, Quant(f.Kp[i * 3 + 1] * sy, 65535));
                b[o + 4] = (byte)Quant(f.Kp[i * 3 + 2] * 255f, 255);
            }
        }

        /// <summary>2D 프레임 패킷이 아니거나 버전·크기가 다르면 false (시계 패킷 등과 같은 포트로 와도 안전)</summary>
        public static bool TryDecode(byte[] b, int length, Frame2D into)
        {
            if (b == null || length < Size || b[0] != Magic || b[1] != Version) return false;
            if (Bin.GetU16(b, 42) != Frame2D.Keypoints) return false;
            int w = Bin.GetU16(b, 22), h = Bin.GetU16(b, 24);
            if (w == 0 || h == 0) return false;
            into.Cam = b[2];
            into.PersonFound = (b[3] & FlagPerson) != 0;
            into.ClockSynced = (b[3] & FlagSynced) != 0;
            into.Session = Bin.GetU16(b, 4);
            into.Seq = Bin.GetU32(b, 6);
            into.Time = Bin.GetF64(b, 10);
            into.ClockErrMs = Bin.GetU16(b, 18) * 0.1f;
            into.ProcessMs = Bin.GetU16(b, 20) * 0.1f;
            into.Width = w;
            into.Height = h;
            into.Fx = Bin.GetF32(b, 26);
            into.Fy = Bin.GetF32(b, 30);
            into.Cx = Bin.GetF32(b, 34);
            into.Cy = Bin.GetF32(b, 38);
            float sx = w / 65535f, sy = h / 65535f;
            for (int i = 0; i < Frame2D.Keypoints; i++)
            {
                int o = Header + i * PerPoint;
                into.Kp[i * 3] = Bin.GetU16(b, o) * sx;
                into.Kp[i * 3 + 1] = Bin.GetU16(b, o + 2) * sy;
                into.Kp[i * 3 + 2] = b[o + 4] / 255f;
            }
            return true;
        }

        /// <summary>a가 b보다 나중 프레임인가 (uint 넘어감 고려)</summary>
        public static bool IsNewer(uint a, uint b) => (int)(a - b) > 0;

        static int Tenth(float ms) => Quant(ms * 10f, 65535);

        static int Quant(float v, int max)
        {
            if (!(v > 0)) return 0; // NaN·음수 → 0
            if (v >= max) return max;
            return (int)(v + 0.5f);
        }
    }
}
