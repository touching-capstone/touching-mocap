// 카메라 수 비교 재생 (11/26 실험 · 발표 영상용, B 개발 도구): 사람(정면 폰 영상) | 1대 | 2대 | 3대 를 같은 순간 · 같은 각도로
//
//   ┌ 같은 춤, 카메라 수만 다르게 ───────────────────────── A회차 · dance · 12.4초 ┐
//   │ 사람 (정면 영상) │ 1대 MediaPipe    │ 2대 [1,3]         │ 3대               │
//   │   [영상]        │  [캐릭터]        │  [캐릭터]         │  [캐릭터]         │
//   │                │  회색 = 3대 고스트 │  주황 = 채운 관절   │                  │
//   └ 시간 줄 (빨강 = 2대가 놓친 관절) ───────────────────────────────────────────┘
// 처음 skeletonOnlySec초는 스켈레톤만 → fadeSec초 동안 캐릭터가 입혀진다 → 그 뒤 캐릭터 + 옅은 스켈레톤
//
// 데이터: .venv/bin/python tools/compare_video.py <회차> <동작> --export → data/results/compare/<회차>_<동작>/ (cam3 · cam2 · cam1 CSV + meta.json)
// 메뉴 Touching > 엔진 > 비교 재생 화면 (Play 시작) 이 무대 3개와 함께 붙인다 (장면 파일에 남지 않음). 폴더를 안 정하면 가장 최근 것
// 키: Space = 멈춤 · R = 처음부터(스켈레톤부터 다시) · S = mp4용 저장 시작(정확히 30fps로 한 장씩 → data/results/frames_<이름>/) · ← → = 2초
// 저장한 장들 → mp4: .venv/bin/python tools/compare_video.py --frames data/results/frames_<이름>
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Touching.Core;
using Touching.Retarget;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Touching.View
{
    public class CompareScreen : MonoBehaviour
    {
        [Tooltip("data/results/compare/<회차>_<동작> 폴더 (저장소 기준). 비우면 가장 최근 것")]
        public string folder = "";
        public const int MaxTracks = 4;                      // 1대 · 2대 · 3대 · 4대 (칸 수는 meta.n: 3 또는 4)
        [Tooltip("[1] = 1대 · [2] = 2대 · [3] = 3대 · [4] = 4대 무대 (메뉴 · CompareRender가 넣는다)")]
        public LessonStage[] stages = new LessonStage[MaxTracks + 1];
        public float skeletonOnlySec = 2f;
        public float fadeSec = 1.5f;
        [Tooltip("보는 각도: 정면에서 돌린 도 (정면에서만 보면 1대의 깊이 틀림이 안 보인다)")]
        public float viewYaw = 35f;
        [Tooltip("떨림 거르기 (엔진 PhoneMocap과 같은 One Euro). 1 · 2 · 3대에 똑같이 적용 — 표의 숫자는 거르기 전 값")]
        public bool smooth = true;
        public float minCutoff = 2.0f;
        public float beta = 1.5f;
        [Tooltip("손으로 시간을 정한다 (창 없이 찍는 도구 CompareRender가 쓴다): 스스로 시간을 흘리지 않고 칸 크기도 바꾸지 않는다")]
        public bool manual;

        public bool IsLoaded => meta != null;
        public float Duration => meta != null ? meta.duration : 0f;
        public string MetaRound => meta != null ? meta.round : "";
        public string MetaMotion => meta != null ? meta.motion : "";
        public string Folder => folder;
        public bool HasTrack(int k) => (uint)k <= MaxTracks && tracks[k] != null;
        /// <summary>칸(대수) 수 = 기준 칸 번호. 3 또는 4</summary>
        public int Count => meta != null && meta.n >= 3 && meta.n <= MaxTracks ? meta.n : 3;

        /// <summary>이 시각의 자세를 캐릭터 3개에 넣는다 (manual일 때 CompareRender가 부른다)</summary>
        public void SetTime(float t) { time = Mathf.Clamp(t, 0f, Duration); PushPoses(); }

        /// <summary>칸 k 카메라로 본 뼈 선분들 (칸 안 비율 0~1, 위가 0). who = 어느 캐릭터의 자세 (3 = 3대 고스트를 칸 k 골반에 맞춰). 안 보이면 null</summary>
        public List<Vector4> ProjectSticks(int panel, int who)
        {
            var cam = stages[panel] != null ? stages[panel].viewCamera : null;
            var src = anims[who]; var dst = anims[panel];
            if (cam == null || src == null || dst == null) return null;
            var sh = src.GetBoneTransform(HumanBodyBones.Hips); var dh = dst.GetBoneTransform(HumanBodyBones.Hips);
            if (sh == null || dh == null) return null;
            var shift = dh.position - sh.position;
            var r = new Rect(0, 0, 1, 1);
            var list = new List<Vector4>();
            for (int i = 0; i < Sticks.Length; i += 2)
            {
                var a = src.GetBoneTransform(Sticks[i]); var b = src.GetBoneTransform(Sticks[i + 1]);
                if (a == null || b == null) continue;
                if (ToPanel(cam, r, a.position + shift, out var pa) && ToPanel(cam, r, b.position + shift, out var pb)) list.Add(new Vector4(pa.x, pa.y, pb.x, pb.y));
            }
            return list;
        }

        /// <summary>2대 칸의 COCO 5~16 관절 위치 (칸 비율) + 상태: 1 = 한 대만 보고 채움, 2 = 못 잡아 멈춤, 0 = 보통</summary>
        public List<Vector3> ProjectMarks(int panel = 2)
        {
            var cam = stages[panel] != null ? stages[panel].viewCamera : null; var an = anims[panel]; var tr = tracks[panel];
            var list = new List<Vector3>();
            if (cam == null || an == null || tr == null) return list;
            int i = Index(tr, time), fm = 0;
            if (meta.filled2_t != null && meta.filled2_t.Length > 0)
            {
                int fi = Array.BinarySearch(meta.filled2_t, time); if (fi < 0) fi = ~fi - 1;
                fm = meta.filled2_mask[Mathf.Clamp(fi, 0, meta.filled2_mask.Length - 1)];
            }
            var t3 = tracks[3]; bool[] m3 = t3 != null ? t3.miss[Index(t3, time)] : null;
            for (int k = 5; k < 17; k++)
            {
                var bone = an.GetBoneTransform(CocoBone[k]);
                if (bone == null || !ToPanel(cam, new Rect(0, 0, 1, 1), bone.position, out var p)) continue;
                int state = tr.miss[i][k] && (m3 == null || !m3[k]) ? 2 : (fm >> k & 1) != 0 ? 1 : 0;
                list.Add(new Vector3(p.x, p.y, state));
            }
            return list;
        }

        [Serializable] class Meta
        {
            public string round, motion, recording, front_video, note1, one;
            public int n; public int[] pair, triple; public float rate4, diff3_cm, angle3; public int[] filled3_mask; public float duration, rate3, rate2, diff2_cm, angle2, angle1; public double video_t0; public bool has1;
            public int[] lost2; public float[] filled2_t; public int[] filled2_mask;
        }
        sealed class Track { public float[] t; public float[][] pose; public bool[][] miss; }

        static readonly string[] Coco =
        {
            "nose", "left_eye", "right_eye", "left_ear", "right_ear", "left_shoulder", "right_shoulder", "left_elbow", "right_elbow",
            "left_wrist", "right_wrist", "left_hip", "right_hip", "left_knee", "right_knee", "left_ankle", "right_ankle",
        };
        // COCO 번호 → 캐릭터 뼈 (점 표시용)
        static readonly HumanBodyBones[] CocoBone =
        {
            HumanBodyBones.Head, HumanBodyBones.Head, HumanBodyBones.Head, HumanBodyBones.Head, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        };
        static readonly HumanBodyBones[] Sticks =
        {
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperArm, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.Neck, HumanBodyBones.Head,
        };

        static readonly Color Back = new Color32(0x0B, 0x0E, 0x16, 0xFF);
        static readonly Color Panel = new Color32(0x14, 0x19, 0x26, 0xFF);
        static readonly Color Lime = new Color32(0xC9, 0xE3, 0x8A, 0xFF);
        static readonly Color Ghost = new Color(0.55f, 0.58f, 0.65f, 0.55f);
        static readonly Color Orange = new Color32(0xE3, 0x91, 0x2B, 0xFF);
        static readonly Color Red = new Color32(0xF0, 0x4A, 0x4A, 0xFF);
        static readonly Color Dim = new Color(1f, 1f, 1f, 0.6f);

        Meta meta;
        readonly Track[] tracks = new Track[MaxTracks + 1];
        readonly Animator[] anims = new Animator[MaxTracks + 1];
        readonly PoseFrame frame = new PoseFrame();
        readonly List<double> vTime = new List<double>();
        readonly List<byte[]> vJpeg = new List<byte[]>();
        Texture2D vTex;
        int vShown = -1;
        float time, phase;
        bool play = true, capturing;
        int capIndex;
        string capDir = "", status = "";
        ushort seq;
        bool yawSet;
        GUIStyle big, head, small, center;

        void Start()
        {
            string dir = string.IsNullOrWhiteSpace(folder) ? Newest() : Resolve(folder.Trim());
            if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "meta.json")))
            {
                status = "비교 데이터가 없음 → .venv/bin/python tools/compare_video.py <회차> <동작> --export";
                return;
            }
            folder = dir;
            meta = JsonUtility.FromJson<Meta>(File.ReadAllText(Path.Combine(dir, "meta.json")));
            for (int k = 1; k <= Count; k++)
            {
                string f = Path.Combine(dir, "cam" + k + ".csv");
                if (File.Exists(f)) tracks[k] = LoadTrack(File.ReadAllText(f));
                if (tracks[k] != null && smooth) Smooth(tracks[k], minCutoff, beta);
            }
            if (!string.IsNullOrEmpty(meta.front_video) && File.Exists(meta.front_video)) LoadVideo(meta.front_video);
            for (int k = 1; k <= Count; k++)
            {
                var s = stages[k];
                if (s == null) continue;
                s.devKeys = false;
                s.UseNothing();
                s.SetView(LessonStage.View.MineOnly);
                if (s.Orbit != null) s.Orbit.inputEnabled = false;
                if (s.myAvatar != null && s.myAvatar.character != null) anims[k] = s.myAvatar.character.GetComponent<Animator>();
            }
            status = $"{meta.round}회차 · {meta.motion} · {Path.GetFileName(dir)}";
            Debug.Log("[비교 재생] " + status + " · Space 멈춤 · R 처음부터 · S mp4용 저장");
        }

        static string Root() => Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
        static string Resolve(string p) => Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(Root(), p));

        static string Newest()
        {
            string d = Path.Combine(Root(), "data", "results", "compare");
            if (!Directory.Exists(d)) return "";
            string best = ""; DateTime bt = DateTime.MinValue;
            foreach (var sub in Directory.GetDirectories(d))
            {
                var m = Path.Combine(sub, "meta.json");
                if (File.Exists(m) && File.GetLastWriteTimeUtc(m) > bt) { bt = File.GetLastWriteTimeUtc(m); best = sub; }
            }
            return best;
        }

        // CSV(t + COCO 17점) → 캐릭터용 17관절 (엔진과 같은 MocapJoints.To17: 못 잡은 관절은 직전 값 유지) + 못 잡은 표시
        static Track LoadTrack(string text)
        {
            var lines = text.Replace("\r", "").Split('\n');
            var headCols = lines[0].Split(',');
            var col = new Dictionary<string, int>();
            for (int i = 0; i < headCols.Length; i++) col[headCols[i]] = i;
            var layout = MocapJoints.Layout.FromNames(Coco);
            var t = new List<float>(); var pose = new List<float[]>(); var miss = new List<bool[]>();
            var xyz = new float[Coco.Length * 3]; var held = new bool[MocapJoints.Out];
            float[] prev = null;
            for (int r = 1; r < lines.Length; r++)
            {
                if (lines[r].Length == 0) continue;
                var v = lines[r].Split(',');
                var m = new bool[Coco.Length];
                for (int j = 0; j < Coco.Length; j++)
                    for (int ax = 0; ax < 3; ax++)
                    {
                        int c = col.TryGetValue(Coco[j] + "_" + "xyz"[ax], out var ci) ? ci : -1;
                        xyz[j * 3 + ax] = c >= 0 && c < v.Length && float.TryParse(v[c], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN;
                        if (ax == 0) m[j] = float.IsNaN(xyz[j * 3]);
                    }
                var o = new float[MocapJoints.Out * 3];
                if (!MocapJoints.To17(layout, xyz, prev, o, held)) continue;
                t.Add(float.Parse(v[0], CultureInfo.InvariantCulture));
                pose.Add(o); miss.Add(m); prev = o;
            }
            return new Track { t = t.ToArray(), pose = pose.ToArray(), miss = miss.ToArray() };
        }

        // 엔진 PhoneMocap과 같은 One Euro (Casiez 2012): 느리게 움직일 때 많이, 빠르게 움직일 때 조금만 부드럽게. 녹화 시간 순서대로 한 번 지나간다
        static void Smooth(Track tr, float minCutoff, float beta)
        {
            int n = tr.pose.Length, d = n > 0 ? tr.pose[0].Length : 0;
            var x = new float[d]; var dx = new float[d]; bool has = false;
            for (int i = 0; i < n; i++)
            {
                float dt = i > 0 ? tr.t[i] - tr.t[i - 1] : 1f / 60f;
                if (dt <= 0f || dt > 0.5f) { has = false; dt = 1f / 60f; }
                var p = tr.pose[i];
                var o = new float[d];
                for (int j = 0; j < d; j++)
                {
                    float v = p[j];
                    if (float.IsNaN(v)) { o[j] = has ? x[j] : v; continue; }
                    if (!has) { x[j] = v; dx[j] = 0f; o[j] = v; continue; }
                    float raw = (v - x[j]) / dt;
                    dx[j] += Alpha(1f, dt) * (raw - dx[j]);
                    float cutoff = minCutoff + beta * Mathf.Abs(dx[j]);
                    x[j] += Alpha(cutoff, dt) * (v - x[j]);
                    o[j] = x[j];
                }
                has = true;
                tr.pose[i] = o;
            }
        }

        static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }

        void LoadVideo(string path)
        {
            using (var br = new BinaryReader(File.OpenRead(path)))
            {
                if (br.BaseStream.Length < 4 || new string(br.ReadChars(4)) != "TVID") return;
                while (br.BaseStream.Position + 12 <= br.BaseStream.Length)
                {
                    int n = br.ReadInt32(); double t = br.ReadDouble();
                    if (n <= 0 || br.BaseStream.Position + n > br.BaseStream.Length) break;
                    vTime.Add(t); vJpeg.Add(br.ReadBytes(n));
                }
            }
            vTex = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "정면 영상" };
        }

        int Index(Track tr, float t)
        {
            int i = Array.BinarySearch(tr.t, t);
            if (i < 0) i = ~i - 1;
            return Mathf.Clamp(i, 0, tr.t.Length - 1);
        }

        void Update()
        {
            if (meta == null) return;
            var kb = Keyboard.current;
            if (kb != null && !capturing)
            {
                if (kb.spaceKey.wasPressedThisFrame) play = !play;
                if (kb.rKey.wasPressedThisFrame) { time = 0; phase = 0; }
                if (kb.leftArrowKey.wasPressedThisFrame) time = Mathf.Max(0, time - 2f);
                if (kb.rightArrowKey.wasPressedThisFrame) time = Mathf.Min(meta.duration, time + 2f);
                if (kb.sKey.wasPressedThisFrame) StartCapture();
            }
            if (manual) { ApplyYaw(); return; }
            float dt = capturing ? 1f / 30f : Time.deltaTime;
            if (play) { time += dt; phase += dt; }
            if (time > meta.duration)
            {
                if (capturing) StopCapture();
                time = 0; phase = 0;
            }

            ApplyYaw();
            PushPoses();
            UpdateVideo();

            Layout(out var panels);
            for (int k = 1; k <= Count; k++)
            {
                var s = stages[k]; if (s == null) continue;
                var r = panels[k]; var body = Body(r);
                s.Resize((int)body.width, (int)body.height);
            }
        }

        void ApplyYaw()
        {
            if (yawSet) return;
            for (int k = 1; k <= Count; k++)
                if (stages[k] != null && stages[k].Orbit != null) { stages[k].Orbit.Rotate(viewYaw / Mathf.Max(0.01f, stages[k].Orbit.rotateSpeed), 0); yawSet = true; }
        }

        void PushPoses()
        {
            for (int k = 1; k <= Count; k++)
            {
                var tr = tracks[k]; var s = stages[k];
                if (tr == null || s == null || s.myAvatar == null || tr.t.Length == 0) continue;
                int i = Index(tr, time), n = Mathf.Min(i + 1, tr.t.Length - 1);
                float span = tr.t[n] - tr.t[i], a = span > 1e-5f ? Mathf.Clamp01((time - tr.t[i]) / span) : 0f;
                var p = tr.pose[i]; var q = tr.pose[n];
                for (int j = 0; j < frame.Xyz.Length && j < p.Length; j++) frame.Xyz[j] = p[j] + (q[j] - p[j]) * a;
                frame.HeldMask = 0; frame.Seq = seq++; frame.Time = time;
                s.myAvatar.Push(frame);
            }
        }

        void UpdateVideo()
        {
            if (vJpeg.Count > 0)
            {
                double ta = meta.video_t0 + time;
                int vi = vTime.BinarySearch(ta);
                if (vi < 0) vi = ~vi - 1;
                vi = Mathf.Clamp(vi, 0, vJpeg.Count - 1);
                if (vi != vShown) { vTex.LoadImage(vJpeg[vi], false); vShown = vi; }
            }
        }

        void Layout(out Rect[] panels)
        {
            float w = Screen.width, h = Screen.height, top = h * 0.085f, bot = h * 0.14f, gap = 10f;
            int cols = Count + 1;
            float pw = (w - gap * (cols + 1)) / cols;
            panels = new Rect[cols];
            for (int i = 0; i < cols; i++) panels[i] = new Rect(gap + i * (pw + gap), top, pw, h - top - bot);
        }

        Rect Body(Rect p)
        {
            float th = p.height * 0.08f, bh = p.height * 0.09f;
            return new Rect(p.x, p.y + th, p.width, p.height - th - bh);
        }

        void Styles()
        {
            if (big != null) return;
            int s = Mathf.Max(14, Screen.height / 48);
            big = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(s * 1.5f), fontStyle = FontStyle.Bold };
            big.normal.textColor = Color.white;
            head = new GUIStyle(big) { fontSize = Mathf.RoundToInt(s * 1.1f) };
            small = new GUIStyle(GUI.skin.label) { fontSize = s, wordWrap = true };
            small.normal.textColor = Dim;
            center = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
        }

        void OnGUI()
        {
            Styles();
            Fill(new Rect(0, 0, Screen.width, Screen.height), Back);
            if (meta == null) { GUI.Label(new Rect(20, 20, Screen.width - 40, 60), status, small); return; }
            Layout(out var panels);
            float w = Screen.width, h = Screen.height;
            GUI.Label(new Rect(24, h * 0.02f, w * 0.6f, h * 0.06f), "같은 춤, 카메라 수만 다르게", big);
            var right = new GUIStyle(head) { alignment = TextAnchor.UpperRight }; right.normal.textColor = Dim;
            GUI.Label(new Rect(w * 0.5f, h * 0.025f, w * 0.5f - 24, h * 0.06f), $"{meta.round}회차 · {meta.motion} · {time:0.0}초" + (capturing ? "  ● 저장 중" : ""), right);

            float fade = Mathf.Clamp01((phase - skeletonOnlySec) / Mathf.Max(0.01f, fadeSec));   // 0 = 스켈레톤만 · 1 = 캐릭터
            string pairText = meta.pair != null && meta.pair.Length == 2 ? $"[{meta.pair[0]}, {meta.pair[1]}]" : "";
            string tripleText = meta.triple != null && meta.triple.Length == 3 ? $"[{meta.triple[0]}, {meta.triple[1]}, {meta.triple[2]}]" : "";
            int N = Count;
            var names = new string[N + 1]; var stats = new string[N + 1];
            names[0] = "사람 (정면 폰 영상)"; stats[0] = "";
            names[1] = meta.one == "mediapipe" ? "1대 · 정면 영상 + MediaPipe" : "1대 · 폰 RTMW + MotionBERT";
            stats[1] = meta.has1 ? $"{N}대와 각도 {meta.angle1:0}°" : "1대 결과 없음";
            names[2] = $"2대 {pairText}"; stats[2] = $"{N}대와 {meta.diff2_cm:0}cm · {meta.angle2:0}° · 잡은 관절 {meta.rate2:0}%";
            if (N == 4) { names[3] = $"3대 {tripleText}"; stats[3] = $"4대와 {meta.diff3_cm:0}cm · {meta.angle3:0}° · 잡은 관절 {meta.rate3:0}%"; }
            names[N] = $"{N}대 (기준)"; stats[N] = $"잡은 관절 {(N == 4 ? meta.rate4 : meta.rate3):0}%";
            for (int k = 0; k <= N; k++)
            {
                var p = panels[k]; var body = Body(p);
                Fill(p, Panel);
                GUI.Label(new Rect(p.x + 14, p.y + 6, p.width - 28, body.y - p.y), names[k], head);
                GUI.Label(new Rect(p.x + 14, body.yMax + 4, p.width - 28, p.yMax - body.yMax - 6), stats[k], small);
                if (k == 0)
                {
                    if (vTex != null && vShown >= 0) Fit(body, vTex);
                    else GUI.Label(body, "정면 영상 없음", center);
                    continue;
                }
                var s = stages[k];
                if (tracks[k] == null || s == null) { GUI.Label(body, k == 1 ? "1대 결과 없음" : "데이터 없음", center); continue; }
                if (s.Texture != null) GUI.DrawTexture(body, s.Texture, ScaleMode.StretchToFill, false);
                Fill(body, new Color(Panel.r, Panel.g, Panel.b, 1f - fade));                        // 캐릭터를 가렸다가 서서히 걷는다
                if (k != N) DrawSkeleton(body, k, N, Ghost, 7f);                                    // 기준 고스트
                DrawSkeleton(body, k, k, new Color(Lime.r, Lime.g, Lime.b, Mathf.Lerp(1f, 0.35f, fade)), Mathf.Lerp(5f, 3f, fade));
                if (k >= 2 && k < N) DrawMarks(body, k);
            }
            DrawTimeline(new Rect(24, h - h * 0.11f, w - 48, h * 0.05f));
            GUI.Label(new Rect(24, h - h * 0.045f, w - 48, h * 0.04f),
                "라임 = 결과 · 회색 = 3대(기준) · 주황 = 한 대만 본 관절을 채운 것 · 빨강 = 못 잡아 멈춘 관절   |   Space 멈춤 · R 처음부터 · S 저장", small);
        }

        // 캐릭터 뼈를 그 무대 카메라로 비춰 선으로 그린다. who = 어느 캐릭터의 자세(3이면 3대 고스트를 이 칸 캐릭터 골반에 맞춰)
        void DrawSkeleton(Rect body, int panel, int who, Color col, float width)
        {
            var cam = stages[panel] != null ? stages[panel].viewCamera : null;
            var src = anims[who]; var dst = anims[panel];
            if (cam == null || src == null || dst == null) return;
            var srcHips = src.GetBoneTransform(HumanBodyBones.Hips); var dstHips = dst.GetBoneTransform(HumanBodyBones.Hips);
            if (srcHips == null || dstHips == null) return;
            Vector3 shift = dstHips.position - srcHips.position;
            for (int i = 0; i < Sticks.Length; i += 2)
            {
                var a = src.GetBoneTransform(Sticks[i]); var b = src.GetBoneTransform(Sticks[i + 1]);
                if (a == null || b == null) continue;
                if (!ToPanel(cam, body, a.position + shift, out var pa) || !ToPanel(cam, body, b.position + shift, out var pb)) continue;
                DrawLine(pa, pb, col, width);
            }
        }

        void DrawMarks(Rect body, int panel)
        {
            foreach (var m in ProjectMarks(panel))
            {
                var p = new Vector2(body.x + m.x * body.width, body.y + m.y * body.height);
                if (m.z == 2) Fill(new Rect(p.x - 8, p.y - 8, 16, 16), Red);          // 못 잡아 멈춤
                else if (m.z == 1) Ring(p, 11, Orange);                               // 한 대만 보고 채움
            }
        }

        static bool ToPanel(Camera cam, Rect body, Vector3 world, out Vector2 p)
        {
            var v = cam.WorldToViewportPoint(world);
            p = new Vector2(body.x + v.x * body.width, body.y + (1f - v.y) * body.height);
            return v.z > 0;
        }

        void DrawTimeline(Rect r)
        {
            Fill(r, Panel);
            var lost = meta.lost2;
            if (lost != null && lost.Length > 1)
            {
                int cols = Mathf.Min(lost.Length, (int)r.width);
                for (int c = 0; c < cols; c++)
                {
                    int s0 = c * lost.Length / cols, s1 = Mathf.Max(s0 + 1, (c + 1) * lost.Length / cols), v = 0;
                    for (int i = s0; i < s1 && i < lost.Length; i++) v = Mathf.Max(v, lost[i]);
                    if (v > 0) { float hh = Mathf.Min(r.height, 4 + v * r.height / 8f); Fill(new Rect(r.x + c * r.width / cols, r.yMax - hh, Mathf.Max(1, r.width / cols), hh), Red); }
                }
            }
            float x = r.x + r.width * Mathf.Clamp01(time / Mathf.Max(0.01f, meta.duration));
            Fill(new Rect(x - 1.5f, r.y - 6, 3, r.height + 12), Color.white);
            var lbl = new GUIStyle(small) { alignment = TextAnchor.LowerLeft };
            GUI.Label(new Rect(r.x, r.y - small.fontSize * 1.6f, r.width, small.fontSize * 1.5f), "시간 줄 · 빨강 = 2대가 놓친 관절 수", lbl);
        }

        void StartCapture()
        {
            capDir = Path.Combine(Root(), "data", "results", $"frames_{meta.round}_{meta.motion}");
            if (Directory.Exists(capDir)) foreach (var f in Directory.GetFiles(capDir, "*.png")) File.Delete(f);
            Directory.CreateDirectory(capDir);
            capIndex = 0; capturing = true; play = true; time = 0; phase = 0;
            Time.captureFramerate = 30;                          // 화면이 느려도 영상 시간은 정확히 30fps
            Debug.Log("[비교 재생] 저장 시작 → " + capDir);
        }

        void StopCapture()
        {
            capturing = false;
            Time.captureFramerate = 0;
            Debug.Log($"[비교 재생] {capIndex}장 저장 → mp4: .venv/bin/python tools/compare_video.py --frames \"{capDir}\"");
        }

        void LateUpdate()
        {
            if (capturing) ScreenCapture.CaptureScreenshot(Path.Combine(capDir, (capIndex++).ToString("00000") + ".png"));
        }

        static void Fit(Rect r, Texture t)
        {
            float a = (float)t.width / Mathf.Max(1, t.height), w = r.width, h = w / a;
            if (h > r.height) { h = r.height; w = h * a; }
            GUI.DrawTexture(new Rect(r.x + (r.width - w) / 2f, r.y + (r.height - h) / 2f, w, h), t, ScaleMode.StretchToFill, false);
        }

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        static void Ring(Vector2 p, float rad, Color c)
        {
            for (int i = 0; i < 16; i++)
            {
                float a0 = i * Mathf.PI / 8f, a1 = (i + 1) * Mathf.PI / 8f;
                DrawLine(p + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * rad, p + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * rad, c, 3f);
            }
        }

        static void DrawLine(Vector2 a, Vector2 b, Color c, float width)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 0.5f) return;
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - width / 2f, len, width), c);
            GUI.matrix = m;
        }
    }
}
