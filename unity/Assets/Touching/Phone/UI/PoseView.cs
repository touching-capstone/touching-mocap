using System;
using Touching.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 17관절 뼈대를 3D로 그리는 칸 (복습 화면 "강사 동작 / 내 동작"). Stage3DView처럼 Painter2D로 그려서 가볍다.
    /// - 한 칸에 한 사람(나란히) 또는 두 사람(겹쳐 보기: 강사 = 회색 고스트, 나 = 초록)
    /// - 손가락으로 좌우로 끌면 돌려 본다 (옆·뒤 보기). 두 번 톡하면 정면
    /// - 자주 틀린 뼈일수록 진한 빨강 (Freq 0~1), 지금 틀린 뼈는 빨간 띠를 한 겹 더 (Now 비트)
    /// 자세는 Prepare로 미리 다듬어 넣는다: 골반 가운데를 (0, 바닥, 0)으로, 처음 몸 방향이 정면을 보게
    /// </summary>
    public class PoseView : VisualElement
    {
        public static readonly Color TeacherC = new Color(0.33f, 0.29f, 0.35f, 1f);     // #544A59
        public static readonly Color StudentC = new Color(0.125f, 0.5f, 0.384f, 1f);    // #208062
        static readonly Color Red = new Color(0.898f, 0.282f, 0.302f, 1f);
        static readonly Color FloorC = new Color(0.33f, 0.29f, 0.35f, 0.16f);

        static readonly int[] Dots = { Joints17.LElbow, Joints17.LWrist, Joints17.RElbow, Joints17.RWrist, Joints17.LKnee, Joints17.LAnkle, Joints17.RKnee, Joints17.RAnkle, Joints17.LShoulder, Joints17.RShoulder };

        /// <summary>강사 자세 (51개, Prepare로 다듬은 것). null이면 안 그림</summary>
        public float[] Teacher;
        /// <summary>내(수강생) 자세</summary>
        public float[] Student;
        /// <summary>강사를 흐린 고스트로 (겹쳐 보기)</summary>
        public bool TeacherGhost;
        /// <summary>뼈마다 자주 틀린 정도 0~1 (PoseCompare 뼈 순서 15개). 수강생 뼈에만 칠한다</summary>
        public float[] Freq;
        /// <summary>지금 틀린 뼈 (비트 k = 뼈 k)</summary>
        public ushort Now;
        /// <summary>끌어서 돌린 각도 (도). 0 = 정면</summary>
        public float Yaw;
        /// <summary>바닥 고리·격자</summary>
        public bool Floor = true;
        /// <summary>손가락으로 돌리기</summary>
        public bool Interactive = true;
        /// <summary>돌린 각도가 바뀌면 (나란히 보기 두 칸을 같이 돌리기)</summary>
        public event Action<float> YawChanged;
        /// <summary>칸에 다 들어가게 맞출 몸 크기 (골반 세로축에서 가장 먼 관절 거리 m, 바닥에서 가장 높은 관절 m). 0이면 예전 크기(키 1.9m)만.
        /// 구간 재생은 구간 전체의 강사·나 최댓값을 두 칸에 같이 넣는다 → 어느 방향으로 돌려도 안 잘리고, 두 칸 배율이 같아 키 비교가 맞다 (12/10)</summary>
        public float FitR, FitH;

        const float Pitch = 8f, TargetY = 0.88f, Dist = 3.4f;
        Vector3 _camPos, _camF, _camR, _camU;
        float _focal, _cx, _cy;
        int _pointer = -1;
        float _lastX, _lastTap = -10f;

        public PoseView()
        {
            pickingMode = PickingMode.Position;
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(e =>
            {
                if (!Interactive) return;
                float now = Time.unscaledTime;
                if (now - _lastTap < 0.35f) { SetYaw(0); _lastTap = -10f; return; }
                _lastTap = now;
                _pointer = e.pointerId; _lastX = e.position.x;
                this.CapturePointer(e.pointerId);
            });
            RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId != _pointer) return;
                SetYaw(Yaw - (e.position.x - _lastX) * 0.6f);     // 12/10 범관: 오른쪽으로 끌면 몸 앞면이 오른쪽으로 (몸을 잡고 돌리듯)
                _lastX = e.position.x;
            });
            RegisterCallback<PointerUpEvent>(e => { if (e.pointerId == _pointer) { _pointer = -1; this.ReleasePointer(e.pointerId); } });
            RegisterCallback<PointerCaptureOutEvent>(_ => _pointer = -1);
        }

        public void SetYaw(float deg, bool notify = true)
        {
            deg = Mathf.Repeat(deg + 180f, 360f) - 180f;
            if (Mathf.Approximately(deg, Yaw)) return;
            Yaw = deg;
            MarkDirtyRepaint();
            if (notify) YawChanged?.Invoke(deg);
        }

        /// <summary>
        /// 기록의 자세 → 그리기용. 골반 가운데(x, z)를 0으로, 바닥 높이를 0으로, faceYaw만큼 돌려 정면을 보게, mirror면 좌우를 뒤집는다(거울 모드).
        /// 거울은 x만 뒤집는다 (관절 이름은 그대로 → 왼팔의 빨간 표시는 거울 속 왼팔에)
        /// faceYaw = FaceYaw(그 사람의 처음 자세)
        /// </summary>
        /// <summary>Prepare한 자세의 크기를 r(골반 세로축에서 가장 먼 거리)·h(가장 높은 곳)에 더한다 (최댓값)</summary>
        public static void Extent(float[] p, ref float r, ref float h)
        {
            for (int j = 0; j < Joints17.Count; j++)
            {
                float x = p[j * 3], y = p[j * 3 + 1], z = p[j * 3 + 2], rj = Mathf.Sqrt(x * x + z * z);
                // 사람 몸에서 나올 수 없는 점(골반 축에서 1m 넘게 · 바닥에서 2.4m 넘게)은 잘못 잡힌 점 → 크기 재기에서 뺀다 (12/10: 이것 때문에 뼈대가 5배 작아짐)
                if (float.IsNaN(rj) || rj > 1.0f || y > 2.4f || y < -0.3f) continue;
                r = Mathf.Max(r, rj); h = Mathf.Max(h, y);
            }
        }

        public static void Prepare(float[] xyz, float floorY, float faceYaw, bool mirror, float[] into)
        {
            float rx = xyz[Joints17.Root * 3], rz = xyz[Joints17.Root * 3 + 2];
            float c = Mathf.Cos(faceYaw), s = Mathf.Sin(faceYaw);
            for (int j = 0; j < Joints17.Count; j++)
            {
                float x = xyz[j * 3] - rx, y = xyz[j * 3 + 1] - floorY, z = xyz[j * 3 + 2] - rz;
                float x2 = x * c + z * s, z2 = -x * s + z * c;
                into[j * 3] = mirror ? -x2 : x2; into[j * 3 + 1] = y; into[j * 3 + 2] = z2;
            }
        }

        /// <summary>
        /// 몸이 정면(+z, 보는 사람 쪽)을 보게 돌릴 각도. 오른쪽 → 왼쪽 선(어깨 + 골반)이 화면 오른쪽(+x)을 향하게 한다
        /// (y 위 오른손 좌표: 왼쪽 = 위 × 앞 → 왼쪽이 +x면 앞은 +z)
        /// </summary>
        public static float FaceYaw(float[] p)
        {
            float dx = p[Joints17.LShoulder * 3] - p[Joints17.RShoulder * 3] + p[Joints17.LHip * 3] - p[Joints17.RHip * 3];
            float dz = p[Joints17.LShoulder * 3 + 2] - p[Joints17.RShoulder * 3 + 2] + p[Joints17.LHip * 3 + 2] - p[Joints17.RHip * 3 + 2];
            return dx * dx + dz * dz < 1e-8f ? 0f : Mathf.Atan2(dz, dx);
        }

        void SetCamera(Rect r)
        {
            float yaw = Yaw * Mathf.Deg2Rad, pitch = Pitch * Mathf.Deg2Rad;
            var target = new Vector3(0, TargetY, 0);
            _camPos = target + Dist * new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
            _camF = (target - _camPos).normalized;
            _camR = Vector3.Cross(_camF, Vector3.up).normalized;    // 화면 오른쪽 (Stage3DView와 같은 식)
            _camU = Vector3.Cross(_camR, _camF);
            // 키 1.9m가 칸 높이의 82%에 들어가게, 좁은 칸이면 너비 기준으로 줄임
            _focal = Mathf.Min(r.height * 0.82f * Dist / 1.9f, r.width * 1.6f * Dist / 1.9f);
            // 몸 전체가 칸 안에: 가장 먼 관절이 카메라 쪽으로 와도(가까울수록 크게 보임) 칸 너비·윗부분의 94% 안
            if (FitR > 0)
            {
                float near = Mathf.Max(0.5f, Dist - FitR);
                _focal = Mathf.Min(_focal, r.width * 0.5f * 0.94f * near / FitR);
                if (FitH > TargetY) _focal = Mathf.Min(_focal, r.height * 0.5f * 0.94f * near / (FitH - TargetY));
            }
            _cx = r.x + r.width / 2f; _cy = r.y + r.height * 0.5f;
        }

        Vector3 Project(Vector3 p)
        {
            var v = p - _camPos;
            float z = Vector3.Dot(v, _camF);
            return new Vector3(_cx + _focal * Vector3.Dot(v, _camR) / z, _cy - _focal * Vector3.Dot(v, _camU) / z, z);
        }

        static Vector3 J(float[] p, int j) => new Vector3(p[j * 3], p[j * 3 + 1], p[j * 3 + 2]);

        void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.width < 4 || r.height < 4) return;
            SetCamera(r);
            var p = mgc.painter2D;
            p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Round;
            if (Floor) FloorRing(p);
            if (Teacher != null) Skeleton(p, Teacher, TeacherGhost ? new Color(TeacherC.r, TeacherC.g, TeacherC.b, 0.38f) : TeacherC, null, 0);
            if (Student != null) Skeleton(p, Student, StudentC, Freq, Now);
        }

        void FloorRing(Painter2D p)
        {
            p.strokeColor = FloorC; p.lineWidth = 1.5f;
            p.BeginPath();
            for (int i = 0; i <= 64; i++)
            {
                float a = i * 2 * Mathf.PI / 64;
                var q = Project(new Vector3(0.55f * Mathf.Cos(a), 0, 0.55f * Mathf.Sin(a)));
                if (i == 0) p.MoveTo(q); else p.LineTo(q);
            }
            p.Stroke();
        }

        void Skeleton(Painter2D p, float[] xyz, Color baseC, float[] freq, ushort now)
        {
            float w = Mathf.Clamp(_focal * 0.035f / Dist, 2.5f, 6f);
            // 지금 틀린 뼈: 뒤에 넓은 빨간 띠
            if (now != 0)
                for (int k = 0; k < PoseCompare.Bones; k++)
                    if ((now & (1 << k)) != 0) Line(p, J(xyz, PoseCompare.BoneA[k]), J(xyz, PoseCompare.BoneB[k]), new Color(Red.r, Red.g, Red.b, 0.28f), w * 3.2f);
            for (int k = 0; k < PoseCompare.Bones; k++)
            {
                var c = baseC;
                if (freq != null) c = Color.Lerp(baseC, Red, Mathf.Clamp01(freq[k] * 2.5f));
                Line(p, J(xyz, PoseCompare.BoneA[k]), J(xyz, PoseCompare.BoneB[k]), c, w);
            }
            p.fillColor = baseC;
            foreach (int j in Dots) Dot(p, Project(J(xyz, j)), w * 0.85f);
            var head = (J(xyz, Joints17.CenterHead) + J(xyz, Joints17.TopHead)) * 0.5f;
            var h = Project(head);
            if (h.z > 0.2f) { p.fillColor = baseC; Dot(p, h, _focal * 0.1f / h.z); }
        }

        void Line(Painter2D p, Vector3 a, Vector3 b, Color c, float width)
        {
            var pa = Project(a); var pb = Project(b);
            if (pa.z < 0.2f || pb.z < 0.2f) return;
            p.strokeColor = c; p.lineWidth = width;
            p.BeginPath(); p.MoveTo(pa); p.LineTo(pb); p.Stroke();
        }

        static void Dot(Painter2D p, Vector3 at, float r)
        {
            p.BeginPath();
            p.Arc(at, r, Angle.Degrees(0), Angle.Degrees(360));
            p.Fill();
        }
    }
}
