using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 02 로그인 화면의 "3D 무대" (Figma 184:799). 보여 주기용이라 모든 사람에게 같은 화면이다.
    /// 3D 좌표의 뼈대 두 개(나 = 초록, 강사 고스트 = 흰색)를 코드로 만든 춤 동작으로 움직이고,
    /// 원근 카메라로 투영해서 UI Toolkit 벡터(Painter2D)로 그린다 → 셰이더·렌더 텍스처 없이 선명하고 가볍다.
    /// 카메라는 천천히 좌우로 돌고, 손가락으로 끌면 돌려 볼 수 있다.
    ///
    /// 크기·위치는 Figma 무대(361×280)에 맞췄다: 처음 자세 = Figma 뼈대(Skeleton · 나) 그대로, 1m = 103px.
    /// 나중에 실제 녹화 동작이나 엔진 3D 보기로 바꿀 수 있다 (같은 자리 #hero).
    /// </summary>
    public class Stage3DView : VisualElement
    {
        // 관절 (Figma 뼈대 좌표 → 미터. 골반 가운데 x 57.8, 바닥 y 172, 1m = 103px)
        enum J { Head, Neck, Pelvis, RSh, REl, RWr, LSh, LEl, LWr, RHip, RKn, RAn, LHip, LKn, LAn, Count }
        static readonly Vector3[] Rest = BuildRest();
        static readonly int[] Bones =
        {
            (int)J.Pelvis, (int)J.Neck, (int)J.Neck, (int)J.Head,
            (int)J.RWr, (int)J.REl, (int)J.REl, (int)J.RSh, (int)J.RSh, (int)J.LSh, (int)J.LSh, (int)J.LEl, (int)J.LEl, (int)J.LWr,
            (int)J.RAn, (int)J.RKn, (int)J.RKn, (int)J.RHip, (int)J.RHip, (int)J.LHip, (int)J.LHip, (int)J.LKn, (int)J.LKn, (int)J.LAn,
        };
        static readonly int[] Dots = { (int)J.REl, (int)J.RWr, (int)J.LEl, (int)J.LWr, (int)J.RKn, (int)J.RAn, (int)J.LKn, (int)J.LAn, (int)J.RSh, (int)J.LSh };

        static Vector3 P(float px, float py, float z = 0) => new Vector3((px - 57.8f) / 103f, (172f - py) / 103f, z);
        static Vector3[] BuildRest()
        {
            var r = new Vector3[(int)J.Count];
            r[(int)J.Head] = P(56.30f, 10.91f); r[(int)J.Neck] = P(57.67f, 30.61f); r[(int)J.Pelvis] = P(57.67f, 83.41f);
            r[(int)J.RSh] = P(42.47f, 33.31f); r[(int)J.REl] = P(23.27f, 51.11f, 0.10f); r[(int)J.RWr] = P(4.07f, 59.41f, 0.18f);
            r[(int)J.LSh] = P(73.97f, 34.51f); r[(int)J.LEl] = P(80.97f, 66.01f, 0.05f); r[(int)J.LWr] = P(93.37f, 91.71f, 0.10f);
            r[(int)J.RHip] = P(49.77f, 82.21f); r[(int)J.RKn] = P(40.27f, 126.21f, 0.06f); r[(int)J.RAn] = P(47.87f, 163.91f);
            r[(int)J.LHip] = P(65.87f, 84.71f); r[(int)J.LKn] = P(60.77f, 130.61f, 0.04f); r[(int)J.LAn] = P(67.97f, 170.81f);
            return r;
        }

        // 카메라 (Figma 무대 모양에 맞춘 값)
        const float Pitch = 5f, Dist = 4.8f, TargetY = 0.86f, Focal = 480f, CenterX = 181f, CenterY = 139f;
        const float GridZ0 = -1.4f, GridZ1 = 2.6f, GridStep = 0.4f, GridX = 4.8f;
        const float RingZ = 0.55f, RingOuter = 1.12f, RingInner = 0.74f, ArcRadius = 0.62f;
        const float Beat = 0.8f;                 // 춤 박자 (Hz)
        const float GhostLag = 0.25f;            // 강사 고스트가 앞서는 시간 (초)
        static readonly Vector3 GhostOffset = new Vector3(0.10f, -0.02f, -0.12f);

        static readonly Color Green = new Color32(0xBC, 0xD7, 0x7A, 0xFF);
        static readonly Color Ghost = new Color(1, 1, 1, 0.26f);
        static readonly Color GridColor = new Color(1, 1, 1, 0.086f);
        static readonly Color RingColor = new Color(0xBC / 255f, 0xD7 / 255f, 0x7A / 255f, 0.55f);
        static readonly Color RingInnerColor = new Color(1, 1, 1, 0.16f);
        static readonly Color ArcColor = new Color(0xBC / 255f, 0xD7 / 255f, 0x7A / 255f, 0.7f);

        readonly Vector3[] _me = new Vector3[(int)J.Count], _ghost = new Vector3[(int)J.Count];
        float _dragYaw, _lastX;
        bool _dragging;

        // 카메라 (매 그리기마다 계산)
        Vector3 _camPos, _camR, _camU, _camF;

        public Stage3DView()
        {
            pickingMode = PickingMode.Position;
            style.position = Position.Absolute;
            style.left = 0; style.top = 0; style.right = 0; style.bottom = 0;
            generateVisualContent += Draw;
            schedule.Execute(MarkDirtyRepaint).Every(16);      // 약 60fps
            RegisterCallback<PointerDownEvent>(e => { _dragging = true; _lastX = e.position.x; this.CapturePointer(e.pointerId); });
            RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_dragging) return;
                _dragYaw -= (e.position.x - _lastX) * 0.6f;     // 끄는 만큼 돌림 (1px = 0.6°). 카메라를 반대로 돌려야 사람이 손가락을 따라 돎 (11/21 폰 확인)
                _lastX = e.position.x;
            });
            RegisterCallback<PointerUpEvent>(e => { _dragging = false; this.ReleasePointer(e.pointerId); });
        }

        /// <summary>코드로 만든 춤: 무게 이동·살짝 튀기·몸통 비틀기·팔 휘두르기·무릎 굽히기 (t = 0이면 Figma 자세 그대로)</summary>
        static void Pose(float t, Vector3[] j)
        {
            float w = 2 * Mathf.PI * Beat;
            float s = Mathf.Sin(w * t), bounce = (1 - Mathf.Cos(2 * w * t)) / 2;
            var root = new Vector3(0.04f * s, -0.03f * bounce, 0);
            var pelvis = Rest[(int)J.Pelvis];
            var twist = Quaternion.AngleAxis(-10f * s, Vector3.up);
            for (int i = 0; i < (int)J.Count; i++) j[i] = Rest[i];
            foreach (var k in new[] { J.Head, J.Neck, J.RSh, J.REl, J.RWr, J.LSh, J.LEl, J.LWr })
                j[(int)k] = pelvis + twist * (Rest[(int)k] - pelvis);
            foreach (var k in new[] { J.Head, J.Neck, J.RSh, J.REl, J.RWr, J.LSh, J.LEl, J.LWr, J.Pelvis, J.RHip, J.LHip })
                j[(int)k] += root;
            Swing(j, J.RSh, J.REl, J.RWr, -18f * s, -30f * s);
            Swing(j, J.LSh, J.LEl, J.LWr, 14f * s, 12f * s);
            j[(int)J.RKn] += new Vector3(root.x * 0.5f, root.y * 0.6f, 0.09f * bounce);
            j[(int)J.LKn] += new Vector3(root.x * 0.5f, root.y * 0.6f, 0.09f * bounce);
        }

        static void Swing(Vector3[] j, J sh, J el, J wr, float aroundZ, float aroundY)
        {
            var q = Quaternion.AngleAxis(aroundY, Vector3.up) * Quaternion.AngleAxis(aroundZ, Vector3.forward);
            var o = j[(int)sh];
            j[(int)el] = o + q * (j[(int)el] - o);
            j[(int)wr] = o + q * (j[(int)wr] - o);
        }

        void SetCamera(float yawDeg)
        {
            float yaw = yawDeg * Mathf.Deg2Rad, pitch = Pitch * Mathf.Deg2Rad;
            var target = new Vector3(0, TargetY, 0);
            _camPos = target + Dist * new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
            _camF = (target - _camPos).normalized;
            _camR = Cross(_camF, Vector3.up).normalized;
            _camU = Cross(_camR, _camF);
        }

        static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        /// <summary>3D → 무대 좌표 (px). z = 카메라까지 거리 (앞쪽이 +)</summary>
        Vector3 Project(Vector3 p)
        {
            var v = p - _camPos;
            float z = Vector3.Dot(v, _camF);
            return new Vector3(CenterX + Focal * Vector3.Dot(v, _camR) / z, CenterY - Focal * Vector3.Dot(v, _camU) / z, z);
        }

        void Draw(MeshGenerationContext mgc)
        {
            float t = Time.realtimeSinceStartup;
            SetCamera(15f * Mathf.Sin(2 * Mathf.PI * t / 9f) + _dragYaw);   // 9초에 한 번 좌우로 천천히
            Pose(t - GhostLag, _ghost);
            Pose(t, _me);

            var p = mgc.painter2D;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            // 바닥 격자
            for (int i = -12; i <= 12; i++) Line(p, new Vector3(i * GridStep, 0, GridZ0), new Vector3(i * GridStep, 0, GridZ1), GridColor, 1f);
            for (float z = GridZ0; z <= GridZ1 + 1e-4f; z += GridStep) Line(p, new Vector3(-GridX, 0, z), new Vector3(GridX, 0, z), GridColor, 1f);

            // 바닥 고리
            Ring(p, RingOuter, RingColor, 2.8f);
            Ring(p, RingInner, RingInnerColor, 2f);

            // 강사 고스트 → 나
            Skeleton(p, _ghost, GhostOffset, Ghost);
            Skeleton(p, _me, Vector3.zero, Green);

            // 팔 휘두르는 방향 (어깨 높이의 호 + 화살표)
            MotionArc(p);
        }

        void Line(Painter2D p, Vector3 a, Vector3 b, Color c, float width)
        {
            var pa = Project(a); var pb = Project(b);
            if (pa.z < 0.2f || pb.z < 0.2f) return;
            p.strokeColor = c; p.lineWidth = width;
            p.BeginPath(); p.MoveTo(pa); p.LineTo(pb); p.Stroke();
        }

        void Ring(Painter2D p, float r, Color c, float width)
        {
            p.strokeColor = c; p.lineWidth = width;
            p.BeginPath();
            for (int i = 0; i <= 96; i++)
            {
                float a = i * 2 * Mathf.PI / 96;
                var q = Project(new Vector3(r * Mathf.Cos(a), 0, RingZ + r * Mathf.Sin(a)));
                if (i == 0) p.MoveTo(q); else p.LineTo(q);
            }
            p.Stroke();
        }

        void Skeleton(Painter2D p, Vector3[] j, Vector3 offset, Color c)
        {
            for (int i = 0; i < Bones.Length; i += 2) Line(p, j[Bones[i]] + offset, j[Bones[i + 1]] + offset, c, 4.96f);
            p.fillColor = c;
            foreach (int k in Dots) Dot(p, Project(j[k] + offset), 4.03f);
            var head = Project(j[(int)J.Head] + offset);
            Dot(p, head, 10.9f * Dist / head.z);               // 머리는 멀어지면 작아짐
        }

        static void Dot(Painter2D p, Vector3 at, float r)
        {
            p.BeginPath();
            p.Arc(at, r, Angle.Degrees(0), Angle.Degrees(360));
            p.Fill();
        }

        void MotionArc(Painter2D p)
        {
            var c0 = _me[(int)J.Neck] + new Vector3(0, -0.12f, 0);
            p.strokeColor = ArcColor; p.lineWidth = 2f;
            p.BeginPath();
            Vector3 last = Vector3.zero, prev = Vector3.zero;
            for (int i = 0; i <= 40; i++)
            {
                float a = (200f + i * 140f / 40f) * Mathf.Deg2Rad;      // 몸 뒤쪽 반원 → 가운데가 위로 휜 호
                var q = Project(c0 + new Vector3(ArcRadius * Mathf.Cos(a), -0.35f * ArcRadius * Mathf.Sin(a) * 0.5f, ArcRadius * Mathf.Sin(a)));
                if (i == 0) p.MoveTo(q); else p.LineTo(q);
                prev = last; last = q;
            }
            p.Stroke();
            // 화살표 끝
            var dir = ((Vector2)(last - prev)).normalized;
            var n = new Vector2(-dir.y, dir.x);
            p.BeginPath();
            p.MoveTo((Vector2)last - dir * 6 + n * 5); p.LineTo(last); p.LineTo((Vector2)last - dir * 6 - n * 5);
            p.Stroke();
        }
    }
}
