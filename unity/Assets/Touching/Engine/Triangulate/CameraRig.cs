// 카메라 여러 대의 위치·방향 (보정 결과) — Unity와 무관한 순수 C# (#39)
//
// 값은 tools/calibrate.py가 보정용 녹화로 구해 .cameras.json에 쓴다 (형식: shared/schema/README.md 2번).
// 세계 좌표: 미터, +Y 위, +Z = 1번(정면) 카메라 쪽, 오른손 좌표계 (Joints17과 같은 규칙)
// 카메라 좌표: x 오른쪽, y 아래, z 앞 (OpenCV와 같음).  x_cam = R · X_world + t
// 렌즈 값(fx, fy, cx, cy)은 여기 두지 않고 프레임마다 Frame2D에 실려 오는 값을 쓴다 (자동 초점으로 조금씩 바뀐다)
namespace Touching.Triangulate
{
    public sealed class CameraPose
    {
        public int Cam;
        /// <summary>세계 → 카메라 회전 (행 우선 3×3)</summary>
        public readonly double[] R = new double[9];
        public readonly double[] T = new double[3];
        /// <summary>카메라 위치 (세계 좌표) = −Rᵀ t</summary>
        public readonly double[] Center = new double[3];

        public void Set(double[] r, double[] t)
        {
            System.Array.Copy(r, R, 9);
            System.Array.Copy(t, T, 3);
            for (int i = 0; i < 3; i++) Center[i] = -(R[i] * T[0] + R[3 + i] * T[1] + R[6 + i] * T[2]);
        }

        /// <summary>그림 위의 점 (u, v)를 지나는 빛의 방향 (세계 좌표, 길이 1)</summary>
        public void Ray(double u, double v, double fx, double fy, double cx, double cy, out double dx, out double dy, out double dz)
        {
            double x = (u - cx) / fx, y = (v - cy) / fy;
            double n = System.Math.Sqrt(x * x + y * y + 1.0);
            x /= n; y /= n; double z = 1.0 / n;
            dx = R[0] * x + R[3] * y + R[6] * z;   // Rᵀ · d
            dy = R[1] * x + R[4] * y + R[7] * z;
            dz = R[2] * x + R[5] * y + R[8] * z;
        }
    }

    public sealed class CameraRig
    {
        public const int MaxCams = 8;
        readonly CameraPose[] cams = new CameraPose[MaxCams];
        public int Count { get; private set; }

        public void Clear() { for (int i = 0; i < MaxCams; i++) cams[i] = null; Count = 0; }

        public bool Set(int cam, double[] r, double[] t)
        {
            if ((uint)cam >= MaxCams || r == null || t == null || r.Length < 9 || t.Length < 3) return false;
            if (cams[cam] == null) { cams[cam] = new CameraPose { Cam = cam }; Count++; }
            cams[cam].Set(r, t);
            return true;
        }

        public CameraPose Get(int cam) => (uint)cam < MaxCams ? cams[cam] : null;
    }
}
