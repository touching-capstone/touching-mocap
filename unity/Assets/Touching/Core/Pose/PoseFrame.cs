// 한 순간의 3D 자세. 엔진이 만들고, LiveKit으로 상대에게 보내고, 리타게터가 캐릭터에 입힌다.
namespace Touching.Core
{
    public sealed class PoseFrame
    {
        /// <summary>보내는 쪽에서 1씩 증가 (0~65535 반복). 받는 쪽은 순서가 뒤집힌 프레임을 버린다.</summary>
        public ushort Seq;

        /// <summary>촬영 시각 (초, 보내는 쪽 시계 기준)</summary>
        public double Time;

        /// <summary>관절 위치 x,y,z × 17 = 51개 (미터)</summary>
        public readonly float[] Xyz = new float[Joints17.Count * 3];

        /// <summary>비트 j가 1이면 관절 j는 이번에 못 잡아 이전 값을 유지한 것 (화면에서 흐리게 표시)</summary>
        public uint HeldMask;

        /// <summary>손 한쪽의 값 개수: 손가락 방향 x,y,z · 손바닥 방향 x,y,z · 주먹(0 = 편 손 ~ 1 = 주먹)</summary>
        public const int HandFloats = 7;
        public const int LeftHand = 0, RightHand = 1;

        /// <summary>
        /// 손 값 (결정 0021): 왼손 7개 + 오른손 7개. 방향은 관절과 같은 좌표의 길이 1 벡터.
        /// 손가락 방향 = 손목 → 손가락 뿌리 쪽, 손바닥 방향 = 손바닥이 향하는 쪽 (손등의 반대)
        /// </summary>
        public readonly float[] Hands = new float[HandFloats * 2];

        /// <summary>비트 0 = 왼손 값 있음, 1 = 오른손 값 있음, 2 = 왼손은 이번에 못 잡아 직전 값, 3 = 오른손은 직전 값. 값이 없는 손은 받는 쪽이 팔을 따라가게만 둔다</summary>
        public byte HandMask;

        public bool HasHand(int side) => (HandMask & (1 << side)) != 0;
        public bool IsHandHeld(int side) => (HandMask & (4 << side)) != 0;

        public void SetHand(int side, bool has, bool held)
        {
            HandMask = (byte)(HandMask & ~(5 << side));
            if (has) HandMask |= (byte)((held ? 5 : 1) << side);
        }

        /// <summary>발 한쪽: 발끝 방향 x,y,z (발뒤꿈치 → 엄지 · 새끼발가락 가운데, 길이 1). 12/9 Version 3</summary>
        public const int FootFloats = 3;
        /// <summary>발 방향: 왼발 3개 + 오른발 3개. 비트 0/1 = FootMask</summary>
        public readonly float[] Feet = new float[FootFloats * 2];
        public byte FootMask;
        public bool HasFoot(int side) => (FootMask & (1 << side)) != 0;
        public void SetFoot(int side, bool has) { if (has) FootMask |= (byte)(1 << side); else FootMask &= (byte)~(1 << side); }

        /// <summary>손가락별 굽힘 (0 = 폄 ~ 1 = 다 굽힘): 엄지 · 검지 · 중지 · 약지 · 새끼 × 왼손, 오른손. 12/9 Version 3</summary>
        public const int Fingers5 = 5;
        public readonly float[] Fingers = new float[Fingers5 * 2];
        /// <summary>비트 0/1 = 그 손의 손가락 값 있음. 없으면 받는 쪽은 주먹 값(Hands)을 쓴다</summary>
        public byte FingerMask;
        public bool HasFingers(int side) => (FingerMask & (1 << side)) != 0;
        public void SetFingers(int side, bool has) { if (has) FingerMask |= (byte)(1 << side); else FingerMask &= (byte)~(1 << side); }

        public bool IsHeld(int joint) => (HeldMask & (1u << joint)) != 0;

        public void SetHeld(int joint, bool held)
        {
            if (held) HeldMask |= 1u << joint;
            else HeldMask &= ~(1u << joint);
        }

        public void CopyFrom(PoseFrame o)
        {
            Seq = o.Seq;
            Time = o.Time;
            HeldMask = o.HeldMask;
            System.Array.Copy(o.Xyz, Xyz, Xyz.Length);
            HandMask = o.HandMask;
            System.Array.Copy(o.Hands, Hands, Hands.Length);
            FootMask = o.FootMask;
            System.Array.Copy(o.Feet, Feet, Feet.Length);
            FingerMask = o.FingerMask;
            System.Array.Copy(o.Fingers, Fingers, Fingers.Length);
        }
    }
}
