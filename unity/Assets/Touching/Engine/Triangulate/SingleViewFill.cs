// 한 카메라만 본 몸 관절 채우기 — 순수 C# (#141)
//
// 삼각측량은 카메라 2대 이상이 본 점만 풀 수 있다. 한 대가 가리거나 놓치면 그 관절은 비고, MocapJoints가 직전 값을 붙잡아 둔다(멈춘 관절).
// 여기서는 그 앞에서 한 번 더 시도한다:
//   한 카메라만 본 관절 = 그 카메라 시선(빛) 위 어딘가. 이웃 관절이 풀려 있고 둘 사이 뼈 길이를 알면 시선 위의 점은 둘로 줄어든다.
//   둘 중 "직전 프레임의 자세(이웃 기준 상대 위치)"에 가까운 쪽을 고른다. 직전 값이 없으면 채우지 않는다(짐작하지 않음).
//   고른 점이 직전 자세에서 Guard(m)보다 멀면 버린다 (이웃이 틀렸거나 왼·오른이 바뀐 경우를 막는다).
// 뼈 길이: 두 끝이 삼각측량으로 풀린 프레임에서 잰다 (처음 Warmup번은 평균, 이후 25% 넘게 벗어난 값은 무시하고 천천히 따라감). 좌우 평균을 쓴다.
// 녹화로 잰 효과 (이 코드 그대로, 3대 결과를 기준으로 비교. 11/16·11/23 녹화, 떨림 거르기 전):
//   2대(하나 뺌): 춤 77% → 81% 풀림, 채운 관절 오차 중앙값 5~7cm / 점프 78% → 88%, 6cm / 한 발 서기 79% → 97%, 8cm
//   3대: 바닥에 앉기 67% → 80% (3대 기준이 없는 관절이라 오차는 못 잼)
// 순서: Begin() → (관절 k마다) Offer(...) → Fill(xyz). 프레임 사이가 끊기면 ForgetPose(), 사람이 바뀌면 Reset().
using System;

namespace Touching.Triangulate
{
    public sealed class SingleViewFill
    {
        public const int Body = 17;
        // 뼈 (COCO 번호). 몸통 네 변과 코도 이웃으로 쓴다
        static readonly int[] A = { 5, 7, 6, 8, 11, 13, 12, 14, 5, 11, 5, 6, 5, 6 };
        static readonly int[] B = { 7, 9, 8, 10, 13, 15, 14, 16, 6, 12, 11, 12, 0, 0 };
        // 좌우 짝 (뼈 번호). -1 = 짝 없음
        static readonly int[] Mirror = { 2, 3, 0, 1, 6, 7, 4, 5, -1, -1, 11, 10, 13, 12 };
        const int E = 14;

        /// <summary>채운 점이 직전 자세에서 이보다 멀면 버린다 (m). 녹화로 정함: 0.3이면 나쁜 5%가 20~40cm, 0.12면 14~33cm이고 채우는 양은 거의 같다</summary>
        public double Guard = 0.12;
        /// <summary>뼈 길이를 믿기 전에 모을 프레임 수</summary>
        public int Warmup = 30;

        readonly double[] len = new double[E];
        readonly int[] cnt = new int[E];
        readonly float[] prev = new float[Body * 3];
        readonly bool[] hasPrev = new bool[Body];
        readonly bool[] tri = new bool[Body];

        readonly CameraPose[] vPose = new CameraPose[Body];
        readonly double[] vu = new double[Body], vv = new double[Body], vfx = new double[Body], vfy = new double[Body],
                          vcx = new double[Body], vcy = new double[Body], vs = new double[Body];

        /// <summary>마지막 Fill에서 채운 관절 (비트 = COCO 번호)</summary>
        public int FilledMask { get; private set; }

        public void Reset()
        {
            Array.Clear(len, 0, E); Array.Clear(cnt, 0, E); Array.Clear(hasPrev, 0, Body);
            FilledMask = 0;
        }

        /// <summary>직전 자세만 잊는다 (프레임이 오래 끊겼을 때). 뼈 길이는 둔다</summary>
        public void ForgetPose() { Array.Clear(hasPrev, 0, Body); }

        /// <summary>프레임 시작</summary>
        public void Begin()
        {
            for (int k = 0; k < Body; k++) { vPose[k] = null; vs[k] = 0; }
        }

        /// <summary>관절 k를 이 카메라가 봤다 (신뢰도 기준을 넘은 것만). 가장 믿을 만한 한 대만 남긴다</summary>
        public void Offer(int k, CameraPose pose, double u, double v, double fx, double fy, double cx, double cy, double score)
        {
            if ((uint)k >= Body || pose == null || score <= vs[k]) return;
            vPose[k] = pose; vu[k] = u; vv[k] = v; vfx[k] = fx; vfy[k] = fy; vcx[k] = cx; vcy[k] = cy; vs[k] = score;
        }

        /// <summary>뼈 길이 (좌우 평균, m). 아직 모르면 0</summary>
        public double Length(int e)
        {
            double a = cnt[e] >= Warmup ? len[e] : 0;
            int m = Mirror[e];
            double b = m >= 0 && cnt[m] >= Warmup ? len[m] : 0;
            return a > 0 && b > 0 ? 0.5 * (a + b) : Math.Max(a, b);
        }

        /// <summary>xyz = 삼각측량 결과 (133점 × 3, 못 푼 점은 NaN). 앞 17점 중 채울 수 있는 것을 채운다. 반환 = 채운 수</summary>
        public int Fill(float[] xyz)
        {
            for (int k = 0; k < Body; k++) tri[k] = !float.IsNaN(xyz[k * 3]);
            Learn(xyz);

            int filled = 0, mask = 0;
            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                for (int j = 0; j < Body; j++)
                {
                    if (!float.IsNaN(xyz[j * 3]) || vPose[j] == null || !hasPrev[j]) continue;
                    for (int e = 0; e < E; e++)
                    {
                        int n = A[e] == j ? B[e] : B[e] == j ? A[e] : -1;
                        if (n < 0 || float.IsNaN(xyz[n * 3]) || !hasPrev[n]) continue;
                        double L = Length(e);
                        if (L <= 0) continue;
                        double px = xyz[n * 3] + prev[j * 3] - prev[n * 3];
                        double py = xyz[n * 3 + 1] + prev[j * 3 + 1] - prev[n * 3 + 1];
                        double pz = xyz[n * 3 + 2] + prev[j * 3 + 2] - prev[n * 3 + 2];
                        if (!OnRay(j, xyz[n * 3], xyz[n * 3 + 1], xyz[n * 3 + 2], L, px, py, pz, out double x, out double y, out double z)) continue;
                        double gx = x - px, gy = y - py, gz = z - pz;
                        if (gx * gx + gy * gy + gz * gz > Guard * Guard) continue;
                        xyz[j * 3] = (float)x; xyz[j * 3 + 1] = (float)y; xyz[j * 3 + 2] = (float)z;
                        filled++; mask |= 1 << j; changed = true;
                        break;
                    }
                }
                if (!changed) break;
            }
            FilledMask = mask;

            for (int k = 0; k < Body; k++)
            {
                hasPrev[k] = !float.IsNaN(xyz[k * 3]);
                if (hasPrev[k]) { prev[k * 3] = xyz[k * 3]; prev[k * 3 + 1] = xyz[k * 3 + 1]; prev[k * 3 + 2] = xyz[k * 3 + 2]; }
            }
            return filled;
        }

        void Learn(float[] xyz)
        {
            for (int e = 0; e < E; e++)
            {
                int a = A[e], b = B[e];
                if (!tri[a] || !tri[b]) continue;
                double dx = xyz[a * 3] - xyz[b * 3], dy = xyz[a * 3 + 1] - xyz[b * 3 + 1], dz = xyz[a * 3 + 2] - xyz[b * 3 + 2];
                double l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (l < 0.03 || l > 1.2) continue;
                if (cnt[e] < Warmup) { len[e] += (l - len[e]) / (cnt[e] + 1); cnt[e]++; }
                else if (Math.Abs(l - len[e]) < 0.25 * len[e]) len[e] += 0.02 * (l - len[e]);
            }
        }

        // 관절 j를 본 카메라의 시선 위에서, 이웃 (nx,ny,nz)와 거리 L인 점. 둘이면 (px,py,pz)에 가까운 쪽, 만나지 않으면 가장 가까운 점
        bool OnRay(int j, double nx, double ny, double nz, double L, double px, double py, double pz, out double x, out double y, out double z)
        {
            var cam = vPose[j];
            cam.Ray(vu[j], vv[j], vfx[j], vfy[j], vcx[j], vcy[j], out double dx, out double dy, out double dz);
            double cx = cam.Center[0], cy = cam.Center[1], cz = cam.Center[2];
            double wx = cx - nx, wy = cy - ny, wz = cz - nz;
            double b = dx * wx + dy * wy + dz * wz;
            double disc = b * b - (wx * wx + wy * wy + wz * wz - L * L);
            double s;
            if (disc < 0) s = Math.Max(-b, 0);
            else
            {
                double r = Math.Sqrt(disc), s1 = -b - r, s2 = -b + r;
                if (s2 <= 0) s = Math.Max(-b, 0);
                else if (s1 <= 0) s = s2;
                else
                {
                    double d1 = Dist2(cx + s1 * dx - px, cy + s1 * dy - py, cz + s1 * dz - pz);
                    double d2 = Dist2(cx + s2 * dx - px, cy + s2 * dy - py, cz + s2 * dz - pz);
                    s = d1 <= d2 ? s1 : s2;
                }
            }
            x = cx + s * dx; y = cy + s * dy; z = cz + s * dz;
            return s > 0.1;
        }

        static double Dist2(double x, double y, double z) => x * x + y * y + z * z;
    }
}
