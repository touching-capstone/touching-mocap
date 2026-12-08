// 최근 자세 기록 (#166 3D 보기 2차: 멈춤 · 되감기 · 느리게). 순수 C#
//
// 받은 자세를 시각과 함께 고리 모양 버퍼에 쌓아 두고, 원하는 시각의 자세를 앞뒤 두 프레임에서 섞어 돌려준다.
// 시각은 넣는 쪽이 정한다 (RemoteAvatar는 "기록이 흐른 시간"을 넣는다 — 멈춰 둔 동안은 흐르지 않는다).
// 오래된 것부터 덮어쓴다 (실시간 경로와 따로: 실시간은 여전히 최신 1개만 쓴다).
// 스레드: 스스로 잠그지 않는다. 쓰는 쪽(RemoteAvatar)이 같은 잠금 안에서 Add와 Sample을 부른다
using Touching.Core;

namespace Touching.Remote
{
    public sealed class PoseHistory
    {
        readonly PoseFrame[] frames;
        readonly double[] times;
        int head;      // 다음에 쓸 자리
        int count;

        public PoseHistory(int capacity)
        {
            if (capacity < 2) capacity = 2;
            frames = new PoseFrame[capacity];
            times = new double[capacity];
            for (int i = 0; i < capacity; i++) frames[i] = new PoseFrame();
        }

        public int Count => count;
        public int Capacity => frames.Length;
        /// <summary>가장 오래된 자세의 시각 (비었으면 0)</summary>
        public double Oldest => count == 0 ? 0 : times[Index(0)];
        /// <summary>가장 새 자세의 시각 (비었으면 0)</summary>
        public double Newest => count == 0 ? 0 : times[Index(count - 1)];
        /// <summary>쌓인 길이 (초)</summary>
        public double Span => count < 2 ? 0 : Newest - Oldest;

        int Index(int k) => (head - count + k + frames.Length * 2) % frames.Length;   // k = 0이 가장 오래된 것

        public void Clear() { head = 0; count = 0; }

        /// <summary>자세 하나를 쌓는다. 시각이 직전보다 앞서면(시계가 거꾸로) 버린다</summary>
        public void Add(PoseFrame f, double time)
        {
            if (f == null) return;
            if (count > 0 && time < Newest) return;
            frames[head].CopyFrom(f);
            times[head] = time;
            head = (head + 1) % frames.Length;
            if (count < frames.Length) count++;
        }

        /// <summary>그 시각의 자세 (앞뒤 두 프레임을 섞는다). 범위 밖이면 가장 가까운 끝. 비었으면 false</summary>
        public bool Sample(double time, PoseFrame into)
        {
            if (count == 0 || into == null) return false;
            if (time <= Oldest) { into.CopyFrom(frames[Index(0)]); return true; }
            if (time >= Newest) { into.CopyFrom(frames[Index(count - 1)]); return true; }
            int lo = 0, hi = count - 1;                 // times[lo] <= time < times[hi]
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (times[Index(mid)] <= time) lo = mid; else hi = mid;
            }
            PoseFrame a = frames[Index(lo)], b = frames[Index(hi)];
            double ta = times[Index(lo)], tb = times[Index(hi)];
            float w = tb > ta ? (float)((time - ta) / (tb - ta)) : 0f;
            var near = w < 0.5f ? a : b;
            into.Seq = near.Seq;
            into.Time = a.Time + (b.Time - a.Time) * w;
            into.HeldMask = near.HeldMask;
            for (int i = 0; i < into.Xyz.Length; i++) into.Xyz[i] = a.Xyz[i] + (b.Xyz[i] - a.Xyz[i]) * w;
            // 손: 두 프레임에 다 값이 있는 손만 섞는다 (방향 벡터는 쓰는 쪽이 길이를 다시 맞춘다). 아니면 가까운 쪽 그대로
            into.HandMask = near.HandMask;
            for (int side = 0; side < 2; side++)
            {
                bool both = a.HasHand(side) && b.HasHand(side);
                for (int i = side * PoseFrame.HandFloats; i < (side + 1) * PoseFrame.HandFloats; i++)
                    into.Hands[i] = both ? a.Hands[i] + (b.Hands[i] - a.Hands[i]) * w : near.Hands[i];
            }
            PoseLog.LerpExtra(a, b, w, into);   // 발 방향 · 손가락 굽힘 (12/9)
            return true;
        }
    }
}
