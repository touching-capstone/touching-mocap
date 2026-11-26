// 프레임 묶기: 카메라마다 따로 도착하는 2D 프레임을 "같은 순간"으로 맞춘다 — 순수 C# (#39)
//
// 폰들은 서로 다른 순간에 찍는다 (30fps면 최대 33ms 어긋남 → 빠른 팔은 그 사이 10cm 넘게 움직인다).
// 방법: 묶을 시각 T = 카메라 3대 이상이면 "두 번째로 늦은 카메라의 최신 프레임 시각", 2대면 "늦은 쪽의 최신 시각".
//       T를 사이에 둔 앞뒤 두 프레임이 있는 카메라는 2D를 시간 비율로 섞는다(보간).
//       가장 늦은 카메라(최신이 T보다 오래됨)는 직전 두 프레임으로 T까지 이어서 짐작한다(외삽, MaxExtrap 이내). 더 벌어지면 그 순간에서 뺀다.
//       이유 (결정 0018, 11/26 측정): 예전에는 가장 늦은 카메라를 기다려서, 폰 하나가 30fps로 떨어지면 3D 전체가 30fps로 띄엄띄엄 나왔다.
//       같은 녹화로 흉내 내 보니 3D 갱신 71 → 119번/초, 간격(나쁜 1%) 39 → 23ms, 위치 차이 보통 0.1cm · 나쁜 5% 1cm 이하, 지연 6ms 줄어듦.
//       모든 시각은 Frame2D.Time(노트북 시계로 맞춘 찍은 시각)이다.
// 카메라마다 최근 History장을 들고 있다: 폰마다 지연이 달라서(와이파이·기종), 빠른 폰은 T보다 몇 장 앞서 있다.
//   (최근 2장만 들고 있으면 빠른 폰의 두 장이 모두 T보다 새것이라 섞을 수 없고, 그 순간 3D가 끊긴다 — 11/16 스튜디오에서 겪음)
// 오래된(MaxStale) 카메라는 그 순간에서 뺀다. 쌓아 두고 처리하지는 않는다: 항상 가장 최근 T 하나만 만든다.
using Touching.Core;

namespace Touching.Triangulate
{
    public sealed class FrameBundler
    {
        public const int MaxCams = CameraRig.MaxCams;
        /// <summary>카메라마다 들고 있는 최근 프레임 수 (60fps에서 약 0.27초)</summary>
        public const int History = 16;
        /// <summary>보간할 앞뒤 프레임의 최대 간격 (초). 이보다 벌어졌으면(프레임이 여러 장 빠짐) 그 카메라는 뺀다</summary>
        public double MaxGap = 0.12;
        /// <summary>최신 프레임이 이보다 오래됐으면 그 카메라는 멈춘 것으로 본다 (초)</summary>
        public double MaxStale = 0.25;
        /// <summary>T와 이만큼 가까우면 보간 없이 그대로 쓴다 (초)</summary>
        public double Snap = 0.004;
        /// <summary>가장 늦은 카메라를 기다리지 않는다 (3대 이상일 때). false면 예전처럼 가장 늦은 카메라 시각에 묶는다</summary>
        public bool DontWaitSlowest = true;
        /// <summary>늦은 카메라를 직전 두 프레임으로 이어서 짐작할 최대 시간 (초). 넘으면 그 순간에서 뺀다</summary>
        public double MaxExtrap = 0.05;
        /// <summary>마지막 Next에서 이어서 짐작(외삽)한 카메라 (비트 = 카메라 번호)</summary>
        public int ExtrapolatedMask { get; private set; }

        public sealed class View
        {
            public bool Valid;
            public float Fx, Fy, Cx, Cy;
            /// <summary>x_px, y_px, score × 133</summary>
            public readonly float[] Kp = new float[Frame2D.Keypoints * 3];
        }

        sealed class Slot
        {
            public readonly Frame2D[] Ring = new Frame2D[History];
            public int Head = -1, Count;                       // Head = 최신 프레임의 자리
            public Slot() { for (int i = 0; i < History; i++) Ring[i] = new Frame2D(); }
            public Frame2D Newest => Ring[Head];
            /// <summary>최신에서 k번째 앞 프레임 (k = 0이 최신)</summary>
            public Frame2D Back(int k) => Ring[((Head - k) % History + History) % History];
        }

        readonly Slot[] slots = new Slot[MaxCams];
        public readonly View[] Views = new View[MaxCams];
        double lastT = double.NegativeInfinity;

        public FrameBundler()
        {
            for (int i = 0; i < MaxCams; i++) { slots[i] = new Slot(); Views[i] = new View(); }
        }

        public void Reset()
        {
            for (int i = 0; i < MaxCams; i++) { slots[i].Head = -1; slots[i].Count = 0; Views[i].Valid = false; }
            lastT = double.NegativeInfinity;
        }

        /// <summary>새로 받은 프레임을 넣는다. 시계를 못 맞춘 프레임은 시각을 믿을 수 없어서 쓰지 않는다</summary>
        public void Push(Frame2D f)
        {
            if (f.Cam >= MaxCams || !f.ClockSynced) return;
            var s = slots[f.Cam];
            if (s.Count > 0 && f.Time <= s.Newest.Time)
            {
                if (s.Newest.Time - f.Time < 1.0) return;       // 늦게 온 옛 프레임
                s.Head = -1; s.Count = 0;                        // 시각이 크게 뒤로 감 = 다시 틀기가 처음으로 돌아감 → 새로 시작
                lastT = double.NegativeInfinity;
            }
            s.Head = (s.Head + 1) % History;
            s.Ring[s.Head].CopyFrom(f);
            if (s.Count < History) s.Count++;
        }

        /// <summary>
        /// 새로 묶을 순간이 있으면 Views를 채우고 true. now = receiver.Now (Frame2D.Time과 같은 시계).
        /// time = 묶은 시각, cams = 쓸 수 있는 카메라 수 (2 미만이면 삼각측량을 못 한다)
        /// </summary>
        public bool Next(double now, out double time, out int cams)
        {
            time = double.PositiveInfinity; cams = 0;
            ExtrapolatedMask = 0;
            double lowest = double.PositiveInfinity, second = double.PositiveInfinity;
            int active = 0;
            for (int i = 0; i < MaxCams; i++)
            {
                var s = slots[i];
                if (s.Count == 0 || now - s.Newest.Time > MaxStale) continue;
                double t = s.Newest.Time;
                active++;
                if (t < lowest) { second = lowest; lowest = t; }
                else if (t < second) second = t;
            }
            time = DontWaitSlowest && active >= 3 ? second : lowest;
            if (double.IsPositiveInfinity(time) || time <= lastT + 1e-6) return false;
            lastT = time;

            for (int i = 0; i < MaxCams; i++)
            {
                var s = slots[i];
                var v = Views[i];
                v.Valid = false;
                if (s.Count == 0 || now - s.Newest.Time > MaxStale) continue;

                // T 바로 뒤(b)와 바로 앞(a) 프레임을 찾는다. 최신에서 뒤로 가며 T 이하인 첫 프레임이 a
                Frame2D a = null, b = null;
                for (int k = 0; k < s.Count; k++)
                {
                    var f = s.Back(k);
                    if (f.Time <= time + Snap) { a = f; break; }
                    b = f;
                }
                Frame2D src;
                if (a != null && b == null && time - a.Time > Snap)
                {
                    // 이 카메라의 최신이 T보다 오래됨 = 가장 늦은 카메라 → 직전 두 프레임으로 T까지 이어서 짐작
                    if (time - a.Time > MaxExtrap || s.Count < 2) continue;
                    var p0 = s.Back(1);
                    double span = a.Time - p0.Time;
                    if (span <= 1e-4 || span > MaxGap) continue;
                    float k = (float)((time - a.Time) / span);
                    float[] pa = a.Kp, pp = p0.Kp, o = v.Kp;
                    for (int p = 0; p < Frame2D.Keypoints; p++)
                    {
                        int q = p * 3;
                        o[q] = pa[q] + (pa[q] - pp[q]) * k;
                        o[q + 1] = pa[q + 1] + (pa[q + 1] - pp[q + 1]) * k;
                        o[q + 2] = pa[q + 2] < pp[q + 2] ? pa[q + 2] : pp[q + 2];
                    }
                    src = a;
                    ExtrapolatedMask |= 1 << i;
                }
                else if (a != null && (b == null || time - a.Time <= Snap))
                {
                    System.Array.Copy(a.Kp, v.Kp, v.Kp.Length);
                    src = a;
                }
                else if (a != null && b.Time - a.Time <= MaxGap)
                {
                    float k = (float)((time - a.Time) / (b.Time - a.Time));
                    float[] pa = a.Kp, pb = b.Kp, o = v.Kp;
                    for (int p = 0; p < Frame2D.Keypoints; p++)
                    {
                        int q = p * 3;
                        o[q] = pa[q] + (pb[q] - pa[q]) * k;
                        o[q + 1] = pa[q + 1] + (pb[q + 1] - pa[q + 1]) * k;
                        o[q + 2] = pa[q + 2] < pb[q + 2] ? pa[q + 2] : pb[q + 2];   // 신뢰도는 둘 중 낮은 쪽
                    }
                    src = b;
                }
                else if (a == null && b != null && b.Time - time <= Snap * 3)
                {
                    System.Array.Copy(b.Kp, v.Kp, v.Kp.Length);  // 기록이 T까지 닿지 않지만 거의 같은 순간
                    src = b;
                }
                else continue;
                v.Fx = src.Fx; v.Fy = src.Fy; v.Cx = src.Cx; v.Cy = src.Cy;
                v.Valid = true;
                cams++;
            }
            return true;
        }
    }
}
