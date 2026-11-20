// 카메라 조합이 바뀔 때 3D가 뚝 끊기지 않게 넘기기 — 순수 C# (#138)
//
// 왜: 같은 점이라도 "3대로 푼 위치"와 "2대로 푼 위치"는 2~3cm 다르다 (보정·2D 인식의 작은 어긋남. 11/16 녹화로 잼).
//     그래서 카메라 한 대가 잠깐 빠졌다 돌아올 때마다 손목·발목이 몇 cm씩 튄다 (튐의 85~93%가 2대로 푼 순간).
// 방법: 조합이 바뀌는 순간 "예전 조합이라면 나왔을 위치 − 새 조합의 위치"를 구해 보정값에 더하고,
//       그 보정값을 Tau초에 걸쳐 0으로 줄인다. 결과 = 새 조합의 위치 + 보정값 → 끊김 없이 천천히 새 위치로 옮겨 간다.
//   - 3대 → 2대: 직전 프레임에 미리 풀어 둔 "그 2대만의 위치"와 직전 3대 위치의 차이 (움직임이 섞이지 않는다)
//   - 2대 → 3대, 빼는 카메라가 바뀜: 지금 프레임에서 예전 조합으로 한 번 더 푼다 (역시 움직임이 섞이지 않는다)
//   - 그 밖(예전 카메라가 지금 없음): 직전 위치와의 차이 (한 프레임치 움직임이 섞이지만 MaxStep으로 막는다)
// 차이가 MaxStep보다 크면 치우침이 아니라 진짜 다른 값이므로 넘기지 않는다.
using System;

namespace Touching.Triangulate
{
    public sealed class ViewSwitchBlend
    {
        const int Cams = CameraRig.MaxCams;

        /// <summary>보정값이 줄어드는 시간 (초). 0 이하면 아무것도 하지 않는다</summary>
        public double Tau = 0.5;
        /// <summary>이보다 큰 차이는 넘기지 않는다 (m)</summary>
        public double MaxStep = 0.12;
        /// <summary>이보다 오래 못 잡았던 점은 새로 시작한다 (초)</summary>
        public double MaxGap = 0.3;

        readonly int points;
        readonly int[] lastMask, subValid;
        readonly double[] lastTime, lastRaw, offset, sub;

        /// <summary>조합이 바뀌어 부드럽게 넘긴 횟수 (보기용)</summary>
        public int Switches { get; private set; }

        public ViewSwitchBlend(int pointCount)
        {
            points = pointCount;
            lastMask = new int[points]; subValid = new int[points];
            lastTime = new double[points]; lastRaw = new double[points * 3]; offset = new double[points * 3];
            sub = new double[points * Cams * 3];
        }

        public void Reset()
        {
            Array.Clear(lastMask, 0, points);
            Array.Clear(offset, 0, offset.Length);
            Switches = 0;
        }

        /// <summary>
        /// 점 k를 tri.Solve로 푼 바로 뒤에 부른다 (tri에 그 점의 카메라들이 그대로 들어 있어야 한다).
        /// solved = Solve 결과, time = 묶은 시각. x, y, z를 부드럽게 넘긴 값으로 바꾼다
        /// </summary>
        public void Apply(int k, Triangulator tri, bool solved, double time, ref double x, ref double y, ref double z)
        {
            if ((uint)k >= (uint)points) return;
            if (!solved || Tau <= 0) { lastMask[k] = 0; return; }

            int mask = tri.UsedMask, o = k * 3;
            double dt = time - lastTime[k];
            if (lastMask[k] == 0 || dt < 0 || dt > MaxGap)
                offset[o] = offset[o + 1] = offset[o + 2] = 0;
            else
            {
                double keep = Math.Exp(-dt / Tau);
                offset[o] *= keep; offset[o + 1] *= keep; offset[o + 2] *= keep;
                if (mask != lastMask[k])
                {
                    double cx, cy, cz;
                    int old = lastMask[k], dropped = old & ~mask;
                    if ((old & tri.AvailMask) == old && tri.SolveWith(old, out double px, out double py, out double pz, out _))
                    {
                        cx = px - x; cy = py - y; cz = pz - z;                 // 예전 조합으로 지금 풀면 나오는 위치
                    }
                    else if ((mask & old) == mask && Single(dropped, out int cam) && (subValid[k] >> cam & 1) != 0)
                    {
                        int s = (k * Cams + cam) * 3;                          // 직전 프레임: 그 카메라를 뺀 위치
                        cx = lastRaw[o] - sub[s]; cy = lastRaw[o + 1] - sub[s + 1]; cz = lastRaw[o + 2] - sub[s + 2];
                    }
                    else
                    {
                        cx = lastRaw[o] - x; cy = lastRaw[o + 1] - y; cz = lastRaw[o + 2] - z;
                    }
                    if (cx * cx + cy * cy + cz * cz <= MaxStep * MaxStep)
                    {
                        offset[o] += cx; offset[o + 1] += cy; offset[o + 2] += cz;
                        Switches++;
                    }
                }
            }

            lastMask[k] = mask; lastTime[k] = time;
            lastRaw[o] = x; lastRaw[o + 1] = y; lastRaw[o + 2] = z;

            // 다음에 한 대가 빠질 때를 대비해 "한 대씩 뺀 위치"를 미리 풀어 둔다 (3대 이상일 때만)
            subValid[k] = 0;
            if (Count(mask) >= 3)
                for (int cam = 0; cam < Cams; cam++)
                {
                    if ((mask >> cam & 1) == 0) continue;
                    if (!tri.SolveWith(mask & ~(1 << cam), out double sx, out double sy, out double sz, out _)) continue;
                    int s = (k * Cams + cam) * 3;
                    sub[s] = sx; sub[s + 1] = sy; sub[s + 2] = sz;
                    subValid[k] |= 1 << cam;
                }

            x += offset[o]; y += offset[o + 1]; z += offset[o + 2];
        }

        static int Count(int m) { int c = 0; while (m != 0) { m &= m - 1; c++; } return c; }

        static bool Single(int m, out int bit)
        {
            bit = 0;
            if (m == 0 || (m & (m - 1)) != 0) return false;
            while ((m >> bit & 1) == 0) bit++;
            return true;
        }
    }
}
