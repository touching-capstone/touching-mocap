// 프레임 묶기: 카메라마다 따로 도착하는 2D 프레임을 "같은 순간"으로 맞춘다 — 순수 C# (#39)
//
// 폰들은 서로 다른 순간에 찍는다 (30fps면 최대 33ms 어긋남 → 빠른 팔은 그 사이 10cm 넘게 움직인다).
// 방법: 묶을 시각 T = "가장 늦게 도착한 카메라의 최신 프레임 시각". 다른 카메라는 T를 사이에 둔 앞뒤 두 프레임에서
//       2D를 시간 비율로 섞는다(보간). 모든 시각은 Frame2D.Time(노트북 시계로 맞춘 찍은 시각)이다.
// 밀린 것은 쌓지 않는다: 카메라마다 최근 2개만 들고 있고, 오래된(MaxStale) 카메라는 그 순간에서 뺀다.
using Touching.Core;

namespace Touching.Triangulate
{
    public sealed class FrameBundler
    {
        public const int MaxCams = CameraRig.MaxCams;
        /// <summary>보간할 앞뒤 프레임의 최대 간격 (초). 이보다 벌어졌으면(프레임이 여러 장 빠짐) 그 카메라는 뺀다</summary>
        public double MaxGap = 0.12;
        /// <summary>최신 프레임이 이보다 오래됐으면 그 카메라는 멈춘 것으로 본다 (초)</summary>
        public double MaxStale = 0.25;
        /// <summary>T와 이만큼 가까우면 보간 없이 그대로 쓴다 (초)</summary>
        public double Snap = 0.004;

        public sealed class View
        {
            public bool Valid;
            public float Fx, Fy, Cx, Cy;
            /// <summary>x_px, y_px, score × 133</summary>
            public readonly float[] Kp = new float[Frame2D.Keypoints * 3];
        }

        sealed class Slot
        {
            public Frame2D A = new Frame2D(), B = new Frame2D();   // A = 앞, B = 최신
            public bool HasA, HasB;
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
            for (int i = 0; i < MaxCams; i++) { slots[i].HasA = slots[i].HasB = false; Views[i].Valid = false; }
            lastT = double.NegativeInfinity;
        }

        /// <summary>새로 받은 프레임을 넣는다. 시계를 못 맞춘 프레임은 시각을 믿을 수 없어서 쓰지 않는다</summary>
        public void Push(Frame2D f)
        {
            if (f.Cam >= MaxCams || !f.ClockSynced) return;
            var s = slots[f.Cam];
            if (s.HasB)
            {
                if (f.Time <= s.B.Time)
                {
                    if (s.B.Time - f.Time < 1.0) return;        // 늦게 온 옛 프레임
                    s.HasA = s.HasB = false;                     // 시각이 크게 뒤로 감 = 다시 틀기가 처음으로 돌아감 → 새로 시작
                    lastT = double.NegativeInfinity;
                }
                else
                {
                    var t = s.A; s.A = s.B; s.B = t;
                    s.HasA = true;
                }
            }
            s.B.CopyFrom(f);
            s.HasB = true;
        }

        /// <summary>
        /// 새로 묶을 순간이 있으면 Views를 채우고 true. now = receiver.Now (Frame2D.Time과 같은 시계).
        /// time = 묶은 시각, cams = 쓸 수 있는 카메라 수 (2 미만이면 삼각측량을 못 한다)
        /// </summary>
        public bool Next(double now, out double time, out int cams)
        {
            time = double.PositiveInfinity; cams = 0;
            for (int i = 0; i < MaxCams; i++)
            {
                var s = slots[i];
                if (s.HasB && now - s.B.Time <= MaxStale && s.B.Time < time) time = s.B.Time;
            }
            if (double.IsPositiveInfinity(time) || time <= lastT + 1e-6) return false;
            lastT = time;

            for (int i = 0; i < MaxCams; i++)
            {
                var s = slots[i];
                var v = Views[i];
                v.Valid = false;
                if (!s.HasB || now - s.B.Time > MaxStale) continue;
                var b = s.B;
                if (b.Time - time <= Snap) System.Array.Copy(b.Kp, v.Kp, v.Kp.Length);
                else if (s.HasA && s.A.Time <= time + Snap && b.Time - s.A.Time <= MaxGap)
                {
                    float k = (float)((time - s.A.Time) / (b.Time - s.A.Time));
                    if (k < 0f) k = 0f;
                    float[] pa = s.A.Kp, pb = b.Kp, o = v.Kp;
                    for (int p = 0; p < Frame2D.Keypoints; p++)
                    {
                        int q = p * 3;
                        o[q] = pa[q] + (pb[q] - pa[q]) * k;
                        o[q + 1] = pa[q + 1] + (pb[q + 1] - pa[q + 1]) * k;
                        o[q + 2] = pa[q + 2] < pb[q + 2] ? pa[q + 2] : pb[q + 2];   // 신뢰도는 둘 중 낮은 쪽
                    }
                }
                else continue;
                v.Fx = b.Fx; v.Fy = b.Fy; v.Cx = b.Cx; v.Cy = b.Cy;
                v.Valid = true;
                cams++;
            }
            return true;
        }
    }
}
