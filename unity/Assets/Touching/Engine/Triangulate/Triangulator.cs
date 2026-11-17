// 삼각측량: 카메라 여러 대가 같은 점을 본 방향(빛)들이 가장 가깝게 만나는 3D 점 — 순수 C# (#39)
//
// 방법: 각 빛에서 점까지의 거리 제곱 × 신뢰도의 합이 가장 작은 점 (3×3 연립방정식 하나, 반복 없음).
//   Σ w (I − d dᵀ) X = Σ w (I − d dᵀ) c     (c = 카메라 위치, d = 빛의 방향)
// 평균을 내는 것이 아니다: 카메라마다 "이 선 위 어딘가"만 알고, 선들이 만나는 곳을 찾는다.
// 틀린 카메라 걸러내기: 구한 점을 각 카메라에 다시 비췄을 때 원래 2D와 maxErrorPx보다 멀면,
//   3대 이상일 때는 한 대씩 빼 보고 가장 잘 맞는 조합을 쓴다. 2대뿐이면 그 점은 버린다(못 잡음).
using System;

namespace Touching.Triangulate
{
    public sealed class Triangulator
    {
        const int Max = CameraRig.MaxCams;
        readonly double[] c = new double[Max * 3], d = new double[Max * 3], w = new double[Max], f = new double[Max];
        readonly bool[] use = new bool[Max];
        readonly int[] tag = new int[Max];
        int n;

        /// <summary>점 하나를 시작한다</summary>
        public void Begin() { n = 0; AvailMask = 0; UsedMask = 0; }

        /// <summary>더한 카메라들 (비트 = Add에 넣은 camIndex)</summary>
        public int AvailMask { get; private set; }
        /// <summary>마지막 Solve가 실제로 쓴 카메라들 (비트 = camIndex). 실패하면 0</summary>
        public int UsedMask { get; private set; }

        /// <summary>이 카메라가 본 2D를 더한다. weight = 신뢰도, camIndex = 카메라 번호(0~7, 어떤 카메라로 풀었는지 알려 줄 때 쓴다)</summary>
        public void Add(CameraPose cam, double u, double v, double fx, double fy, double cx, double cy, double weight, int camIndex = 0)
        {
            if (n >= Max || cam == null) return;
            tag[n] = camIndex & 7; AvailMask |= 1 << tag[n];
            cam.Ray(u, v, fx, fy, cx, cy, out d[n * 3], out d[n * 3 + 1], out d[n * 3 + 2]);
            c[n * 3] = cam.Center[0]; c[n * 3 + 1] = cam.Center[1]; c[n * 3 + 2] = cam.Center[2];
            w[n] = weight; f[n] = fx;
            n++;
        }

        public int Views => n;

        /// <summary>
        /// 3D 점을 구한다. 성공하면 true. errorPx = 쓴 카메라들에 다시 비췄을 때 가장 큰 차이(px), used = 쓴 카메라 수
        /// </summary>
        public bool Solve(double maxErrorPx, out double x, out double y, out double z, out double errorPx, out int used)
        {
            x = y = z = 0; errorPx = 0; used = 0; UsedMask = 0;
            if (n < 2) return false;
            for (int i = 0; i < n; i++) use[i] = true;
            if (SolveSubset(out x, out y, out z, out errorPx) && errorPx <= maxErrorPx) { used = n; UsedMask = AvailMask; return true; }
            if (n < 3) return false;

            // 한 대씩 빼 보기
            double bx = 0, by = 0, bz = 0, best = double.MaxValue;
            int bestSkip = -1;
            for (int skip = 0; skip < n; skip++)
            {
                for (int i = 0; i < n; i++) use[i] = i != skip;
                if (SolveSubset(out double tx, out double ty, out double tz, out double e) && e < best) { best = e; bx = tx; by = ty; bz = tz; bestSkip = skip; }
            }
            if (best > maxErrorPx) return false;
            x = bx; y = by; z = bz; errorPx = best; used = n - 1;
            UsedMask = AvailMask & ~(1 << tag[bestSkip]);
            return true;
        }

        /// <summary>
        /// 정한 카메라들(mask의 비트 = camIndex)만으로 다시 푼다. 오차 기준은 보지 않는다.
        /// "다른 조합으로 풀었다면 어디였나"를 알아볼 때 쓴다 (ViewSwitchBlend). 2대 미만이면 false
        /// </summary>
        public bool SolveWith(int mask, out double x, out double y, out double z, out double errorPx)
        {
            int count = 0;
            for (int i = 0; i < n; i++) { use[i] = (mask >> tag[i] & 1) != 0; if (use[i]) count++; }
            if (count < 2) { x = y = z = 0; errorPx = double.MaxValue; return false; }
            return SolveSubset(out x, out y, out z, out errorPx);
        }

        bool SolveSubset(out double x, out double y, out double z, out double errPx)
        {
            x = y = z = 0; errPx = double.MaxValue;
            double a00 = 0, a01 = 0, a02 = 0, a11 = 0, a12 = 0, a22 = 0, b0 = 0, b1 = 0, b2 = 0;
            for (int i = 0; i < n; i++)
            {
                if (!use[i]) continue;
                double dx = d[i * 3], dy = d[i * 3 + 1], dz = d[i * 3 + 2], wi = w[i];
                double m00 = 1 - dx * dx, m01 = -dx * dy, m02 = -dx * dz, m11 = 1 - dy * dy, m12 = -dy * dz, m22 = 1 - dz * dz;
                double cx = c[i * 3], cy = c[i * 3 + 1], cz = c[i * 3 + 2];
                a00 += wi * m00; a01 += wi * m01; a02 += wi * m02; a11 += wi * m11; a12 += wi * m12; a22 += wi * m22;
                b0 += wi * (m00 * cx + m01 * cy + m02 * cz);
                b1 += wi * (m01 * cx + m11 * cy + m12 * cz);
                b2 += wi * (m02 * cx + m12 * cy + m22 * cz);
            }
            // 대칭 3×3 풀기
            double c00 = a11 * a22 - a12 * a12, c01 = a02 * a12 - a01 * a22, c02 = a01 * a12 - a02 * a11;
            double det = a00 * c00 + a01 * c01 + a02 * c02;
            double scale = a00 + a11 + a22;
            if (Math.Abs(det) < 1e-9 * scale * scale * scale) return false;   // 빛들이 거의 나란함 (두 카메라가 같은 방향에서 봄)
            double c11 = a00 * a22 - a02 * a02, c12 = a01 * a02 - a00 * a12, c22 = a00 * a11 - a01 * a01;
            x = (c00 * b0 + c01 * b1 + c02 * b2) / det;
            y = (c01 * b0 + c11 * b1 + c12 * b2) / det;
            z = (c02 * b0 + c12 * b1 + c22 * b2) / det;

            double worst = 0;
            for (int i = 0; i < n; i++)
            {
                if (!use[i]) continue;
                double px = x - c[i * 3], py = y - c[i * 3 + 1], pz = z - c[i * 3 + 2];
                double depth = px * d[i * 3] + py * d[i * 3 + 1] + pz * d[i * 3 + 2];
                if (depth < 0.1) return false;                                 // 카메라 뒤
                double ox = px - depth * d[i * 3], oy = py - depth * d[i * 3 + 1], oz = pz - depth * d[i * 3 + 2];
                double e = f[i] * Math.Sqrt(ox * ox + oy * oy + oz * oz) / depth;   // 빛에서 벗어난 거리 → 그림 위 px
                if (e > worst) worst = e;
            }
            errPx = worst;
            return true;
        }
    }
}
