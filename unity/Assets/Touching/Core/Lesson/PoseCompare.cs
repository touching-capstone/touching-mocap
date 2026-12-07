// 두 자세에서 "다른 곳" 찾기 (결정 0023). 순수 C#
//
// 관절 위치가 아니라 **뼈가 향하는 방향**을 비교한다 → 키 · 팔 길이 · 서 있는 자리가 달라도 같은 동작이면 같다고 본다.
// 두 사람이 서로 다른 방에서 다른 쪽을 보고 서 있을 수 있으므로, 비교 전에 몸이 향한 방향(위에서 본 각도)을 맞춘다.
// 박자는 맞추지 않는다: 같은 순간의 두 자세를 넣는 것은 부르는 쪽 일이다
using System;

namespace Touching.Core
{
    public static class PoseCompare
    {
        public const int Bones = 15;
        /// <summary>뼈 k = 관절 BoneA[k] → BoneB[k]. 순서: 척추 2 · 목 · 왼팔 3 · 오른팔 3 · 왼다리 3 · 오른다리 3</summary>
        public static readonly int[] BoneA = { 0, 1, 2, 2, 5, 6, 2, 8, 9, 0, 11, 12, 0, 14, 15 };
        public static readonly int[] BoneB = { 1, 2, 3, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        /// <summary>이 각도(도) 넘게 다르면 "다른 곳" (시작값 — 실제 수업 기록으로 확정 전)</summary>
        public const float DefaultThresholdDeg = 15f;

        /// <summary>몸이 향한 방향: 위에서 봤을 때 "오른쪽 → 왼쪽" 선의 각도(라디안). 어깨와 골반 선을 더해서 쓴다</summary>
        public static float BodyYaw(float[] p)
        {
            float x = (p[Joints17.LShoulder * 3] - p[Joints17.RShoulder * 3]) + (p[Joints17.LHip * 3] - p[Joints17.RHip * 3]);
            float z = (p[Joints17.LShoulder * 3 + 2] - p[Joints17.RShoulder * 3 + 2]) + (p[Joints17.LHip * 3 + 2] - p[Joints17.RHip * 3 + 2]);
            return (float)Math.Atan2(z, x);
        }

        /// <summary>뼈 하나의 방향이 몇 도 다른가. yaw = student를 위에서 봤을 때 이만큼 돌려서 teacher와 같은 쪽을 보게 한다 (0이면 그대로)</summary>
        public static float Angle(float[] student, float[] teacher, int bone, float yaw = 0f)
        {
            int a = BoneA[bone] * 3, b = BoneB[bone] * 3;
            float sx = student[b] - student[a], sy = student[b + 1] - student[a + 1], sz = student[b + 2] - student[a + 2];
            float tx = teacher[b] - teacher[a], ty = teacher[b + 1] - teacher[a + 1], tz = teacher[b + 2] - teacher[a + 2];
            if (yaw != 0f)
            {
                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                float rx = c * sx - s * sz, rz = s * sx + c * sz;
                sx = rx; sz = rz;
            }
            double ls = Math.Sqrt(sx * sx + sy * sy + sz * sz), lt = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            if (ls < 1e-5 || lt < 1e-5) return 0f;                // 길이 0 = 못 잡은 관절 → 다르다고 하지 않는다
            double d = (sx * tx + sy * ty + sz * tz) / (ls * lt);
            return (float)(Math.Acos(d > 1 ? 1 : d < -1 ? -1 : d) * 180.0 / Math.PI);
        }

        /// <summary>
        /// 다른 뼈를 비트로 돌려준다 (비트 k = 뼈 k). count = 다른 뼈 수, worstDeg = 가장 많이 다른 각도.
        /// alignYaw = 두 사람이 다른 쪽을 보고 있어도 몸 방향을 맞춘 뒤 비교한다.
        /// skipHeld* = 그 사람의 "못 잡아 직전 값을 쓴 관절"(PoseFrame.HeldMask)에 닿은 뼈는 비교하지 않는다
        /// </summary>
        public static ushort DiffMask(float[] student, float[] teacher, float thresholdDeg, out int count, out float worstDeg,
            bool alignYaw = true, uint skipHeldStudent = 0, uint skipHeldTeacher = 0)
        {
            count = 0; worstDeg = 0f;
            if (student == null || teacher == null) return 0;
            float yaw = alignYaw ? BodyYaw(teacher) - BodyYaw(student) : 0f;
            uint skip = skipHeldStudent | skipHeldTeacher;
            ushort mask = 0;
            for (int k = 0; k < Bones; k++)
            {
                if ((skip & ((1u << BoneA[k]) | (1u << BoneB[k]))) != 0) continue;
                float deg = Angle(student, teacher, k, yaw);
                if (deg > worstDeg) worstDeg = deg;
                if (deg > thresholdDeg) { mask |= (ushort)(1 << k); count++; }
            }
            return mask;
        }
    }
}
