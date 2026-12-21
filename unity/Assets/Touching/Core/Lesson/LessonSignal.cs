// 레슨 신호 (결정 0020, #70): "멈춤 · 되감기 · 느리게"와 "이 관절 봐"를 상대 화면에도 똑같이 보이게 한다.
// 사건이 아니라 **지금 상태**를 보낸다 → 한두 개 잃어버려도 다음 것이 오면 맞춰진다. 바뀔 때 바로 + 주기적으로 다시 보낸다.
// 자세(PoseCodec, 첫 바이트 'T')와 섞여도 구분된다: 첫 바이트가 'S'.
//
// 형식 (리틀 엔디언, 총 60바이트. Version 2 = 체크포인트 추가, 결정 0023. Version 3 = 시도 번호 · 음악 자리 · 준비 1초(음수 자리), 수정안 5.
//       Version 4 = 강사가 돌리고 확대한 시점을 학생 화면도 따라감, 12/14 안무가 피드백)
//   [0]      'S' (0x53)     레슨 신호 표시
//   [1]      Version        형식 버전 — 바꾸면 양쪽 앱을 같이 업데이트
//   [2..3]   Seq   ushort   보내는 쪽에서 1씩 증가. 받는 쪽은 순서가 뒤집힌 것을 버린다
//   [4]      Flags          bit0 = 돌려 보는 중(실시간 아님) · bit1 = 재생 중(아니면 멈춤) · bit2 = 가리키는 중
//                           bit3 = 체크포인트를 남기는 중(시작 ~ 정지 사이) · bit4 = 체크포인트를 보는 중
//   [5]      PointWho       0 = 보내는 사람의 캐릭터 · 1 = 받는 사람의 캐릭터
//   [6]      PointJoint     Joints17 번호 (0~16)
//   [7]      0              남겨 둔 자리
//   [8..11]  Speed float    재생 속도 (1 = 그대로, 0.5 = 느리게)
//   [12..15] Behind float   가장 새 기록에서 몇 초 앞을 보고 있는가 (돌려 보는 중일 때)
//   [16..17] CheckpointNo ushort   남기는 중이면 그 번호, 보는 중이면 보는 번호 (1부터)
//   [18..19] Attempt ushort        보는 중: 시도 번호 (1부터, 끝까지 추고 다시 재생할 때마다 1씩)
//   [20..23] CheckpointPos float   보는 중: 체크포인트 시작부터 몇 초 자리인가 (재생 전 준비 시간이면 음수, -5까지)
//                                  남기는 중: 음악이 몇 초 자리에서 시작했나 (MusicStart)
//   [24..27] LoopFrom float        보는 중: 되풀이하는 구간의 시작 (초)
//   [28..31] LoopTo float          보는 중: 되풀이하는 구간의 끝 (0 = 체크포인트 끝까지)
//   [32]     ViewFlags      bit0 = 시점 값이 들어 있음 · bit1 = 보낸 사람이 거울 모드
//   [33..35] 0              남겨 둔 자리
//   [36..39] ViewYaw float   처음 각도에서 돌린 각도 (도, 오른쪽 +)
//   [40..43] ViewPitch float 위아래 각도 (도)
//   [44..47] ViewDist float  카메라 거리 ÷ 처음 거리 (1 = 그대로, 작을수록 확대)
//   [48..59] ViewPan xyz     확대하며 옮겨 간 "보는 곳" (미터, 캐릭터 기준 월드 방향)
// 체크포인트를 보는 중에는 bit0(돌려 보는 중)은 0이고, bit1(재생 중) · Speed를 같이 쓴다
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
        /// <summary>체크포인트를 남기는 중인가 (강사가 시작을 누르고 아직 정지를 안 누름)</summary>
        public bool Marking;
        /// <summary>체크포인트를 보는 중인가 (그 구간을 되풀이). 이때 Review는 false, Playing · Speed를 같이 쓴다</summary>
        public bool InCheckpoint;
        public int CheckpointNo;
        /// <summary>체크포인트 시작부터 몇 초 자리인가</summary>
        public float CheckpointPos;
        /// <summary>보는 중: 시도 번호 (1부터)</summary>
        public int Attempt;
        /// <summary>남기는 중: 음악이 몇 초 자리에서 시작했나</summary>
        public float MusicStart;
        /// <summary>되풀이하는 구간 (초). LoopTo가 0이면 체크포인트 끝까지</summary>
        public float LoopFrom, LoopTo;
        /// <summary>시점 (Version 4): 강사가 돌리고 확대한 3D 보기. 받는 쪽은 바뀔 때만 따라간다</summary>
        public bool HasView, ViewMirror;
        public float ViewYaw, ViewPitch, ViewDist = 1f, PanX, PanY, PanZ;

        public void CopyFrom(LessonSignal o)
        {
            Seq = o.Seq; Review = o.Review; Playing = o.Playing; Speed = o.Speed; Behind = o.Behind;
            Pointing = o.Pointing; PointAtReceiver = o.PointAtReceiver; PointJoint = o.PointJoint;
            Marking = o.Marking; InCheckpoint = o.InCheckpoint; CheckpointNo = o.CheckpointNo; CheckpointPos = o.CheckpointPos;
            Attempt = o.Attempt; MusicStart = o.MusicStart;
            LoopFrom = o.LoopFrom; LoopTo = o.LoopTo;
            HasView = o.HasView; ViewMirror = o.ViewMirror; ViewYaw = o.ViewYaw; ViewPitch = o.ViewPitch; ViewDist = o.ViewDist;
            PanX = o.PanX; PanY = o.PanY; PanZ = o.PanZ;
        }

        /// <summary>시점이 (거의) 같은가</summary>
        public bool SameView(LessonSignal o)
        {
            if (o == null || HasView != o.HasView) return false;
            if (!HasView) return true;
            return ViewMirror == o.ViewMirror && System.Math.Abs(ViewYaw - o.ViewYaw) < 0.5f && System.Math.Abs(ViewPitch - o.ViewPitch) < 0.5f
                && System.Math.Abs(ViewDist - o.ViewDist) < 0.01f && System.Math.Abs(PanX - o.PanX) < 0.01f && System.Math.Abs(PanY - o.PanY) < 0.01f && System.Math.Abs(PanZ - o.PanZ) < 0.01f;
        }

        /// <summary>Seq를 뺀 내용이 같은가 (바뀌었을 때만 바로 보내려고)</summary>
        public bool SameState(LessonSignal o, float behindTolerance = 0.05f) => SameView(o) && SameLesson(o, behindTolerance);

        /// <summary>시점을 뺀 내용이 같은가</summary>
        public bool SameLesson(LessonSignal o, float behindTolerance = 0.05f)
        {
            if (o == null || Review != o.Review || Pointing != o.Pointing) return false;
            if (Pointing && (PointAtReceiver != o.PointAtReceiver || PointJoint != o.PointJoint)) return false;
            if (Marking != o.Marking || InCheckpoint != o.InCheckpoint) return false;
            if ((Marking || InCheckpoint) && CheckpointNo != o.CheckpointNo) return false;
            if (Marking && System.Math.Abs(MusicStart - o.MusicStart) > 0.01f) return false;
            if (InCheckpoint && Attempt != o.Attempt) return false;
            if (InCheckpoint)
            {
                if (Playing != o.Playing || System.Math.Abs(Speed - o.Speed) > 0.001f) return false;
                if (System.Math.Abs(LoopFrom - o.LoopFrom) > 0.01f || System.Math.Abs(LoopTo - o.LoopTo) > 0.01f) return false;
                return Playing || System.Math.Abs(CheckpointPos - o.CheckpointPos) <= behindTolerance;   // 재생 중에는 자리가 계속 변한다 → 주기 전송에 맡긴다
            }
            if (!Review) return true;
            if (Playing != o.Playing || System.Math.Abs(Speed - o.Speed) > 0.001f) return false;
            return Playing || System.Math.Abs(Behind - o.Behind) <= behindTolerance;   // 재생 중에는 Behind가 계속 변한다 → 주기 전송에 맡긴다
        }
    }

    public static class LessonSignalCodec
    {
        public const byte Magic = 0x53;
        public const byte Version = 4;
        public const int Size = 60;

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
            bool cp = s.InCheckpoint, review = s.Review && !cp;
            b[4] = (byte)((review ? 1 : 0) | ((review || cp) && s.Playing ? 2 : 0) | (s.Pointing ? 4 : 0) | (s.Marking ? 8 : 0) | (cp ? 16 : 0));
            b[5] = (byte)(s.PointAtReceiver ? 1 : 0);
            b[6] = (byte)(s.PointJoint < 0 || s.PointJoint >= Joints17.Count ? 0 : s.PointJoint);
            b[7] = 0;
            PutF(b, 8, s.Speed);
            PutF(b, 12, s.Behind < 0f ? 0f : s.Behind);
            int no = s.Marking || cp ? s.CheckpointNo : 0;
            int at = cp ? System.Math.Max(0, System.Math.Min(65535, s.Attempt)) : 0;
            b[16] = (byte)no; b[17] = (byte)(no >> 8); b[18] = (byte)at; b[19] = (byte)(at >> 8);
            float pos = cp ? System.Math.Max(-5f, s.CheckpointPos) : s.Marking ? System.Math.Max(0f, s.MusicStart) : 0f;
            PutF(b, 20, pos);
            PutF(b, 24, cp && s.LoopFrom > 0f ? s.LoopFrom : 0f);
            PutF(b, 28, cp && s.LoopTo > 0f ? s.LoopTo : 0f);
            b[32] = (byte)((s.HasView ? 1 : 0) | (s.HasView && s.ViewMirror ? 2 : 0)); b[33] = b[34] = b[35] = 0;
            PutF(b, 36, s.HasView ? s.ViewYaw : 0f); PutF(b, 40, s.HasView ? s.ViewPitch : 0f); PutF(b, 44, s.HasView ? s.ViewDist : 1f);
            PutF(b, 48, s.HasView ? s.PanX : 0f); PutF(b, 52, s.HasView ? s.PanY : 0f); PutF(b, 56, s.HasView ? s.PanZ : 0f);
        }

        /// <summary>레슨 신호가 아니거나 버전 · 크기 · 값이 이상하면 false (다른 데이터 패킷과 섞여도 안전)</summary>
        public static bool TryDecode(byte[] b, int length, LessonSignal into)
        {
            if (b == null || into == null || length < Size || b[0] != Magic || b[1] != Version) return false;
            if (b[6] >= Joints17.Count || b[5] > 1) return false;
            float speed = GetF(b, 8), behind = GetF(b, 12);
            if (float.IsNaN(speed) || float.IsNaN(behind) || speed <= 0f || speed > 16f || behind < 0f || behind > 3600f) return false;
            float pos = GetF(b, 20), from = GetF(b, 24), to = GetF(b, 28);
            if (float.IsNaN(pos) || float.IsNaN(from) || float.IsNaN(to) || pos < -5f || pos > 36000f || from < 0f || to < 0f || to > 3600f) return false;
            if ((b[4] & 1) != 0 && (b[4] & 16) != 0) return false;           // 돌려 보기와 체크포인트 보기는 같이 못 한다
            into.Seq = (ushort)(b[2] | (b[3] << 8));
            into.Review = (b[4] & 1) != 0;
            into.InCheckpoint = (b[4] & 16) != 0;
            into.Marking = (b[4] & 8) != 0;
            into.CheckpointNo = b[16] | (b[17] << 8);
            into.CheckpointPos = into.InCheckpoint ? pos : 0f; into.LoopFrom = from; into.LoopTo = to;
            into.MusicStart = into.Marking && !into.InCheckpoint ? pos : 0f;
            into.Attempt = into.InCheckpoint ? b[18] | (b[19] << 8) : 0;
            into.Playing = (into.Review || into.InCheckpoint) && (b[4] & 2) != 0;
            into.Pointing = (b[4] & 4) != 0;
            into.PointAtReceiver = b[5] == 1;
            into.PointJoint = b[6];
            into.Speed = speed;
            into.Behind = behind;
            float yaw = GetF(b, 36), pitch = GetF(b, 40), dist = GetF(b, 44), px = GetF(b, 48), py = GetF(b, 52), pz = GetF(b, 56);
            bool view = (b[32] & 1) != 0 && !float.IsNaN(yaw + pitch + dist + px + py + pz) && dist > 0f && dist < 100f
                && System.Math.Abs(px) < 10f && System.Math.Abs(py) < 10f && System.Math.Abs(pz) < 10f && System.Math.Abs(yaw) < 1e6f && System.Math.Abs(pitch) <= 90f;
            into.HasView = view; into.ViewMirror = view && (b[32] & 2) != 0;
            into.ViewYaw = view ? yaw : 0f; into.ViewPitch = view ? pitch : 0f; into.ViewDist = view ? dist : 1f;
            into.PanX = view ? px : 0f; into.PanY = view ? py : 0f; into.PanZ = view ? pz : 0f;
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
