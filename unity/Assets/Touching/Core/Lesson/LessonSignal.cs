// 레슨 신호 (결정 0020, #70): "멈춤 · 되감기 · 느리게"와 "이 관절 봐"를 상대 화면에도 똑같이 보이게 한다.
// 사건이 아니라 **지금 상태**를 보낸다 → 한두 개 잃어버려도 다음 것이 오면 맞춰진다. 바뀔 때 바로 + 주기적으로 다시 보낸다.
// 자세(PoseCodec, 첫 바이트 'T')와 섞여도 구분된다: 첫 바이트가 'S'.
//
// 형식 (리틀 엔디언, 총 16바이트)
//   [0]      'S' (0x53)     레슨 신호 표시
//   [1]      Version        형식 버전 — 바꾸면 양쪽 앱을 같이 업데이트
//   [2..3]   Seq   ushort   보내는 쪽에서 1씩 증가. 받는 쪽은 순서가 뒤집힌 것을 버린다
//   [4]      Flags          bit0 = 돌려 보는 중(실시간 아님) · bit1 = 재생 중(아니면 멈춤) · bit2 = 가리키는 중
//   [5]      PointWho       0 = 보내는 사람의 캐릭터 · 1 = 받는 사람의 캐릭터
//   [6]      PointJoint     Joints17 번호 (0~16)
//   [7]      0              남겨 둔 자리
//   [8..11]  Speed float    재생 속도 (1 = 그대로, 0.5 = 느리게)
//   [12..15] Behind float   가장 새 기록에서 몇 초 앞을 보고 있는가
namespace Touching.Core
{
    public sealed class LessonSignal
    {
        public ushort Seq;
        /// <summary>기록을 돌려 보는 중인가 (false = 실시간)</summary>
        public bool Review;
        /// <summary>돌려 보는 중에 재생 중인가 (false = 멈춤)</summary>
        public bool Playing;
        public float Speed = 1f;
        /// <summary>가장 새 기록에서 몇 초 앞을 보고 있는가</summary>
        public float Behind;
        public bool Pointing;
        /// <summary>가리키는 캐릭터가 받는 사람 것인가 (false = 보내는 사람 것)</summary>
        public bool PointAtReceiver;
        /// <summary>Joints17 번호</summary>
        public int PointJoint;

        public void CopyFrom(LessonSignal o)
        {
            Seq = o.Seq; Review = o.Review; Playing = o.Playing; Speed = o.Speed; Behind = o.Behind;
            Pointing = o.Pointing; PointAtReceiver = o.PointAtReceiver; PointJoint = o.PointJoint;
        }

        /// <summary>Seq를 뺀 내용이 같은가 (바뀌었을 때만 바로 보내려고)</summary>
        public bool SameState(LessonSignal o, float behindTolerance = 0.05f)
        {
            if (o == null || Review != o.Review || Pointing != o.Pointing) return false;
            if (Pointing && (PointAtReceiver != o.PointAtReceiver || PointJoint != o.PointJoint)) return false;
            if (!Review) return true;
            if (Playing != o.Playing || System.Math.Abs(Speed - o.Speed) > 0.001f) return false;
            return Playing || System.Math.Abs(Behind - o.Behind) <= behindTolerance;   // 재생 중에는 Behind가 계속 변한다 → 주기 전송에 맡긴다
        }
    }

    public static class LessonSignalCodec
    {
        public const byte Magic = 0x53;
        public const byte Version = 1;
        public const int Size = 16;

        public static byte[] Encode(LessonSignal s)
        {
            var b = new byte[Size];
            Encode(s, b);
            return b;
        }

        public static void Encode(LessonSignal s, byte[] b)
        {
            if (b.Length < Size) throw new System.ArgumentException("버퍼가 작습니다: " + b.Length + " < " + Size);
            b[0] = Magic;
            b[1] = Version;
            b[2] = (byte)s.Seq; b[3] = (byte)(s.Seq >> 8);
            b[4] = (byte)((s.Review ? 1 : 0) | (s.Review && s.Playing ? 2 : 0) | (s.Pointing ? 4 : 0));
            b[5] = (byte)(s.PointAtReceiver ? 1 : 0);
            b[6] = (byte)(s.PointJoint < 0 || s.PointJoint >= Joints17.Count ? 0 : s.PointJoint);
            b[7] = 0;
            PutF(b, 8, s.Speed);
            PutF(b, 12, s.Behind < 0f ? 0f : s.Behind);
        }

        /// <summary>레슨 신호가 아니거나 버전 · 크기 · 값이 이상하면 false (다른 데이터 패킷과 섞여도 안전)</summary>
        public static bool TryDecode(byte[] b, int length, LessonSignal into)
        {
            if (b == null || into == null || length < Size || b[0] != Magic || b[1] != Version) return false;
            if (b[6] >= Joints17.Count || b[5] > 1) return false;
            float speed = GetF(b, 8), behind = GetF(b, 12);
            if (float.IsNaN(speed) || float.IsNaN(behind) || speed <= 0f || speed > 16f || behind < 0f || behind > 3600f) return false;
            into.Seq = (ushort)(b[2] | (b[3] << 8));
            into.Review = (b[4] & 1) != 0;
            into.Playing = into.Review && (b[4] & 2) != 0;
            into.Pointing = (b[4] & 4) != 0;
            into.PointAtReceiver = b[5] == 1;
            into.PointJoint = b[6];
            into.Speed = speed;
            into.Behind = behind;
            return true;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        struct FU
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float F;
            [System.Runtime.InteropServices.FieldOffset(0)] public uint U;
        }
        static void PutF(byte[] b, int o, float f) { var x = new FU { F = f }; for (int k = 0; k < 4; k++) b[o + k] = (byte)(x.U >> (8 * k)); }
        static float GetF(byte[] b, int o) { uint v = 0; for (int k = 0; k < 4; k++) v |= (uint)b[o + k] << (8 * k); var x = new FU { U = v }; return x.F; }
    }
}
