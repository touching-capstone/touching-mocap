using UnityEngine;
using Touching.Core;

namespace Touching.Triangulate
{
    /// <summary>
    /// 손바닥이 어느 쪽을 보는지 (12/17). 예전에는 3D로 합친 검지 · 새끼 뿌리 두 점으로 바로 구해서, 카메라 한 대가 손바닥과 손등을
    /// 헷갈리면 손목이 60분의 1초에 90도씩 돌았다 (보정용 녹화에서 한 칸에 30도 넘게 튄 칸 2~11%).
    /// 1) 손이 뻗은 방향을 축으로 손바닥이 돈 각도를 5도 칸으로 나눈다. 팔꿈치가 굽어 "몸 안쪽"을 알 때는 거기서 ±100도(사람이 돌릴 수 있는 범위) 밖에 벌점을 준다.
    ///    팔을 펴고 있으면 안쪽을 알 수 없어 벌점을 없앤다 (늘 막았더니 편 팔에서 반대로 나온 비율이 2 → 6%로 늘었다).
    /// 2) 카메라마다 손가락 뿌리 줄(새끼 → 검지)이 2D에서 어떻게 보여야 하는지 견줘 벌점을 준다. 벌점은 카메라마다 끝이 있어 한 대가 틀려도 나머지가 이긴다.
    /// 3) 앞 순간에서 가장 싸게 이어지는 각도를 고른다 (한순간만 뒤집힌 값은 무시, 계속 그러면 따라간다).
    /// 계산에 안 쓴 카메라로 견준 결과: 뒤집힘 9.4 → 5.8%, 45도 넘게 틀림 20 → 12%. 좌표는 데이터 좌표(오른손 좌표계)
    /// </summary>
    public sealed class PalmRoll
    {
        const int Half = 36, Steps = Half * 2;       // -180 ~ +175도, 한 바퀴
        const float StepDeg = 5f;
        const float Width = 0.065f, Sigma = 0.025f, Cap = 3f;   // 검지 ↔ 새끼 뿌리 폭(m) · 2D 오차(m) · 카메라 하나의 최대 벌점
        const float Trust = 0.35f, Move = 14f, MoveCost = 0.6f, MoveCap = 6f, Tau = 0.03f;
        public static float Outside = 0.5f;          // 사람이 못 돌리는 쪽의 벌점 (한 순간)
        const float MaxSpeed = 900f;                 // 손목이 도는 최대 속도 (도/초)
        static readonly float[] Cos = new float[Steps], Sin = new float[Steps];

        readonly bool right;
        readonly float[] cost = new float[Steps], best = new float[Steps], next = new float[Steps];
        Vector3 inward, u, zero, side, palm;   // 팔꿈치로 정한 몸 안쪽(아래팔에 직각) · 손 방향(축) · 0도 방향(손에 직각) · 90도 방향 · 지금 손바닥 방향
        float angle, sure, wristX, wristY, wristZ;
        bool hasAxis, hasAngle;
        int seen;

        static PalmRoll()
        {
            for (int i = 0; i < Steps; i++) { float a = (i - Half) * StepDeg * Mathf.Deg2Rad; Cos[i] = Mathf.Cos(a); Sin[i] = Mathf.Sin(a); }
        }

        public PalmRoll(bool right) { this.right = right; }
        /// <summary>몸 안쪽을 0도로 본 손바닥 각도 (-180 ~ 180)</summary>
        public float Angle => angle;

        public void Reset()
        {
            hasAxis = hasAngle = false; sure = 0f;
            for (int i = 0; i < Steps; i++) best[i] = 0f;
        }

        /// <summary>이번 순간을 시작한다. hand = 손이 뻗은 방향(모르면 0 → 아래팔 방향). 팔이 안 잡혔으면 false (그때는 Offer · Finish를 부르지 않는다)</summary>
        public bool Begin(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 hand, float dt)
        {
            Vector3 fore = wrist - elbow, upper = shoulder - elbow;
            if (!(fore.sqrMagnitude > 1e-4f) || !(upper.sqrMagnitude > 1e-4f)) return false;
            u = fore.normalized;
            Vector3 c = Vector3.Cross(upper.normalized, u) * (right ? 1f : -1f);
            float bend = c.magnitude;                // 0 = 팔을 폄 (몸 안쪽을 알 수 없다), 1 = 직각
            if (!hasAxis)
            {
                if (bend < 0.1f) return false;
                inward = c / bend; hasAxis = true;
            }
            else
            {
                inward = (inward - u * Vector3.Dot(inward, u)).normalized;   // 팔을 펴고 있는 동안은 아래팔을 따라 옮겨 간다
                float w = Mathf.Clamp01((bend - 0.25f) / 0.35f);
                sure = Mathf.Max(w, sure - dt);       // 편 뒤 1초에 걸쳐 잊는다
                if (w > 0f)
                {
                    c /= bend;
                    float k = w * (1f - Mathf.Exp(-dt / 0.08f));
                    inward = Vector3.Dot(inward, c) > -0.9f ? Vector3.Lerp(inward, c, k).normalized : c;
                }
            }
            // 손목이 꺾였으면 손가락 뿌리 줄은 아래팔이 아니라 손 방향에 직각이다 → 축을 손 방향으로 기울인다
            Vector3 arm = u;
            if (hand.sqrMagnitude > 1e-6f) u = hand.normalized;
            zero = Quaternion.FromToRotation(arm, u) * inward;
            zero = (zero - u * Vector3.Dot(zero, u)).normalized;
            side = Vector3.Cross(u, zero);
            for (int i = 0; i < Steps; i++) cost[i] = Outside * sure * Mathf.Clamp01((Mathf.Abs(i - Half) * StepDeg - 100f) / 20f);
            wristX = wrist.x; wristY = wrist.y; wristZ = wrist.z;
            seen = 0;
            return true;
        }

        /// <summary>카메라 하나가 본 손. kp = 133점 (x, y, 신뢰도)</summary>
        public void Offer(CameraPose cam, float[] kp, float fx, float fy)
        {
            int h = (right ? 112 : 91) + 5;          // 검지 뿌리. 4칸마다 중지 · 약지 · 새끼
            float s = Mathf.Min(Mathf.Min(kp[h * 3 + 2], kp[(h + 4) * 3 + 2]), Mathf.Min(kp[(h + 8) * 3 + 2], kp[(h + 12) * 3 + 2]));
            float w = Mathf.Clamp01((s - 0.3f) / 0.3f);
            if (w <= 0f) return;
            var R = cam.R;
            float z = (float)(R[6] * wristX + R[7] * wristY + R[8] * wristZ + cam.T[2]);
            if (z < 0.3f) return;
            // 뿌리 네 개에 맞춘 직선 (새끼 → 검지), 손목 거리에서의 길이 (m)
            float ex = (0.9f * (kp[h * 3] - kp[(h + 12) * 3]) + 0.3f * (kp[(h + 4) * 3] - kp[(h + 8) * 3])) * z / fx;
            float ey = (0.9f * (kp[h * 3 + 1] - kp[(h + 12) * 3 + 1]) + 0.3f * (kp[(h + 4) * 3 + 1] - kp[(h + 8) * 3 + 1])) * z / fy;
            // 각도 a의 줄 = u × 손바닥 방향 = side·cos a - zero·sin a (왼손은 반대)
            float g = right ? Width : -Width;
            float ax = g * Row(R, 0, side), ay = g * Row(R, 3, side), bx = g * Row(R, 0, zero), by = g * Row(R, 3, zero);
            const float inv = 1f / (Sigma * Sigma);
            for (int i = 0; i < Steps; i++)
            {
                float dx = ex - (ax * Cos[i] - bx * Sin[i]), dy = ey - (ay * Cos[i] - by * Sin[i]);
                cost[i] += Mathf.Min((dx * dx + dy * dy) * inv, Cap) * w * Trust;
            }
            seen++;
        }

        static float Row(double[] R, int r, Vector3 v) => (float)(R[r] * v.x + R[r + 1] * v.y + R[r + 2] * v.z);

        /// <summary>이번 순간의 손바닥 방향 (손 방향에 직각). 아직 한 번도 못 봤으면 false</summary>
        public bool Finish(float dt, out Vector3 normal)
        {
            normal = palm;
            if (seen > 0)
            {
                float move = StepDeg / (Move * Mathf.Clamp(dt * 60f, 0.5f, 4f)), low = float.MaxValue;
                float sum = 0f, sw = 0f;
                int k = 0;
                for (int i = 0; i < Steps; i++)
                {
                    float m = float.MaxValue;
                    for (int j = 0; j < Steps; j++)
                    {
                        int n = i > j ? i - j : j - i; if (n > Half) n = Steps - n;
                        float d = n * move, q = best[j] + Mathf.Min(d * d * MoveCost, MoveCap);
                        if (q < m) m = q;
                    }
                    next[i] = m + cost[i];
                    if (next[i] < low) { low = next[i]; k = i; }
                }
                for (int i = 0; i < Steps; i++) best[i] = next[i] - low;
                for (int d = -4; d <= 4; d++)        // 가장 싼 칸 둘레로 칸 사이 각도까지
                {
                    float w = Mathf.Exp(-2f * best[(k + d + Steps) % Steps]);
                    sum += w * d; sw += w;
                }
                float a = (k - Half + sum / sw) * StepDeg;
                angle = hasAngle ? Mathf.Repeat(angle + Mathf.DeltaAngle(angle, a) * (1f - Mathf.Exp(-dt / Tau)) + 180f, 360f) - 180f : a;
            }
            else if (!hasAngle) return false;
            float r = angle * Mathf.Deg2Rad;
            normal = zero * Mathf.Cos(r) + side * Mathf.Sin(r);
            // 팔꿈치 기준이 갑자기 바뀌어도 손목이 사람보다 빨리 돌지 않게
            if (hasAngle)
            {
                Vector3 was = palm - u * Vector3.Dot(palm, u);
                if (was.sqrMagnitude > 1e-4f) normal = Vector3.RotateTowards(was.normalized, normal, MaxSpeed * Mathf.Deg2Rad * dt, 0f);
                normal = (normal - u * Vector3.Dot(normal, u)).normalized;
            }
            palm = normal; hasAngle = true;
            return true;
        }
    }
}
