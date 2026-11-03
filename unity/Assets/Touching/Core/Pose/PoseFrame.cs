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
        }
    }
}
