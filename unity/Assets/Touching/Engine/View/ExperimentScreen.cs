// 실험 녹화 화면 (11/26 카메라 수 실험 · 데모 영상용, B 개발 도구) — 화면 녹화(⌘⇧5)로 찍기 좋게 한 화면에 모은다
//
//   ┌ 회차 · 폰 자리 · 녹화 ───────────────┬ 폰 1 영상 ┐
//   │                                    ├ 폰 2 영상 ┤   폰 영상이 없으면 그 폰이 잡은 2D 관절(막대 인형)
//   │   3D 캐릭터 (드래그 = 돌리기)          ├ 폰 3 영상 ┤
//   └ 카메라 · 몸 17점 · 채움 · 유지 · fps ─┴──────────┘
//
// 메뉴 Touching > 엔진 > 실험 녹화 화면 (Play 시작) 이 붙인다 (장면 파일에 남지 않음). Sandbox_B에서 쓰는 것을 권한다
// 키: Tab = 단추 숨기기(녹화용 깔끔한 화면) · 드래그 = 3D 돌리기 · 휠 = 확대 · R = 처음 각도
// 녹화 이름은 "<회차>_<동작>" (예: A_dance) → tools/camera_count.py가 이 이름으로 찾는다
// 폰 영상은 PhoneVideoReceiver가 카메라마다 마지막 한 장만 들고 있다 (결정 0009).
// 예외 (11/26 실험, 팀 동의): 녹화 중에는 정면 폰(1번) 영상을 <녹화 이름>.front.vid로 같이 저장한다 → 1대(MediaPipe) 비교용.
//   형식: "TVID" + [길이 4][찍은 시각 8][JPEG] 반복 (리틀 엔디언, 시각 = 녹화와 같은 노트북 시계). data/ 아래라 git 제외. tools/front_video.py로 mp4
// 폰 칸의 "3D에 씀 / 뺌" = 그 폰을 3D 계산에서만 뺀다 (PhoneMocap.skipCams). 연결 · 녹화는 그대로 → 녹화는 늘 연결된 폰이 다 남는다
//
// E 실험 모드 (12/4 카메라 위치 · 방향 실험, docs/experiments/2026-12-04-camera-position.md) — 기본으로 켜짐, 위 줄 [A~D]로 옛 회차
//   회차 EV 모두 세로 · EF 정면만 가로 · EH 모두 가로 · ES 정면만 세로 · EC 확인 촬영(폰 칸의 목표 방향을 눌러 바꾼다)
//   동작 보정 · bounce · step · reach · iso · wave. 녹화는 21초(보정 30초)에 저절로 멈추고 다음 칸으로 넘어간다
//   폰 칸: 목표 방향 · 지금 방향(2D 관절에서 사람이 선 축으로 짐작) · 화면 밖 비율. 3D 칸 왼쪽 위: 진행판(data/recordings에 있으면 ✓)
using System.Collections.Generic;
using System.IO;
using System.Net;
using Touching.Core;
using Touching.Sources;
using Touching.Triangulate;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Touching.View
{
    public class ExperimentScreen : MonoBehaviour
    {
        public LessonStage stage;
        [Tooltip("지금 회차 (A · B · C)")]
        public string round = "A";
        [Tooltip("단추 보이기 (Tab)")]
        public bool controls = true;

        [Tooltip("12/4 카메라 위치 · 방향 실험 모드 (끄면 옛 회차 A~D)")]
        public bool eExperiment = true;

        const int Cams = 4;                                  // 가장 많을 때 (D회차). 회차별 폰 수 = Layout[회차].Length
        int Phones => Layout.TryGetValue(round, out var l) ? l.Length : 3;
        // E 실험 자리 (Layout · Target보다 먼저 만들어져야 한다: static 필드는 적힌 순서대로 만들어진다)
        static readonly string[] ESeats = { "정면 0°", "왼옆 90°", "왼뒤 135°", "오른뒤 135°" };
        static readonly float[] ETarget = { 0f, 90f, 135f, -135f };
        static readonly Dictionary<string, string[]> Layout = new Dictionary<string, string[]>
        {
            { "A", new[] { "정면 0°", "왼뒤 145°", "오른뒤 145°" } },
            { "B", new[] { "정면 0°", "오른앞 45°", "왼앞 45°" } },
            { "C", new[] { "정면 0°", "왼옆 90°", "오른뒤 135°" } },
            { "D", new[] { "정면 0°", "왼옆 90°", "오른뒤 135°", "오른앞 45°" } },   // 4대 = C + 오른앞 (정답 기준용, 11/27)
            { "EV", ESeats }, { "EF", ESeats }, { "EH", ESeats }, { "ES", ESeats }, { "EC", ESeats },
        };
        // 회차별 목표 각도 (정면을 보는 사람 기준, 왼쪽 +). 배치 맞추기가 비교한다
        static readonly Dictionary<string, float[]> Target = new Dictionary<string, float[]>
        {
            { "A", new[] { 0f, 145f, -145f } },
            { "B", new[] { 0f, -45f, 45f } },
            { "C", new[] { 0f, 90f, -135f } },
            { "D", new[] { 0f, 90f, -135f, -45f } },
            { "EV", ETarget }, { "EF", ETarget }, { "EH", ETarget }, { "ES", ETarget }, { "EC", ETarget },
        };

        // ── E 실험 ──
        static readonly string[] ERounds = { "EV", "EF", "EH", "ES", "EC" };
        static readonly Dictionary<string, string> ETitle = new Dictionary<string, string>
            { { "EV", "모두 세로" }, { "EF", "정면만 가로" }, { "EH", "모두 가로" }, { "ES", "정면만 세로" }, { "EC", "확인 촬영" } };
        // 폰별 목표 방향 (true = 세로). EC는 현장 계산으로 고른 방향을 폰 칸에서 눌러 정한다
        static readonly Dictionary<string, bool[]> EPortrait = new Dictionary<string, bool[]>
        {
            { "EV", new[] { true, true, true, true } }, { "EF", new[] { false, true, true, true } },
            { "EH", new[] { false, false, false, false } }, { "ES", new[] { true, false, false, false } },
        };
        readonly bool[] confirmPortrait = { true, true, true, true };
        static readonly string[] EMotions = { "보정", "bounce", "step", "reach", "iso", "wave" };
        // 방향마다 동작 순서 (피로 · 익숙해짐이 한 동작에 몰리지 않게, 문서 7)
        static readonly Dictionary<string, int[]> EOrder = new Dictionary<string, int[]>
        {
            { "EV", new[] { 1, 2, 3, 4, 5 } }, { "EF", new[] { 3, 5, 1, 4, 2 } }, { "EH", new[] { 5, 4, 3, 2, 1 } },
            { "ES", new[] { 2, 4, 1, 5, 3 } }, { "EC", new[] { 1, 2, 3, 4, 5 } },
        };
        const float ESeconds = 21f, ECalibSeconds = 30f, EBeat = 0.6f;   // 100BPM → 4박 = 2.4초 × 8번
        readonly HashSet<string> done = new HashSet<string>();
        float doneAt;
        readonly int[] orientVote = new int[Cams + 1];      // + = 세로 쪽, - = 가로 쪽 (흔들림 막기)
        readonly float[] offScreen = new float[Cams + 1];   // 관절이 화면 가장자리에 걸린 프레임 비율 (약 1초 평균)
        readonly uint[] peekSeq = new uint[Cams + 1];
        bool wasRecording;
        static readonly string[] Motions = { "보정", "T", "squat", "reach", "turn", "sit", "dance", "fast" };
        static readonly int[] Bones = { 5, 7, 7, 9, 6, 8, 8, 10, 5, 6, 11, 12, 5, 11, 6, 12, 11, 13, 13, 15, 12, 14, 14, 16, 0, 5, 0, 6 };

        static readonly Color Back = new Color32(0x0B, 0x0E, 0x16, 0xFF);
        static readonly Color Panel = new Color32(0x14, 0x19, 0x26, 0xFF);
        static readonly Color Line = new Color(1f, 1f, 1f, 0.10f);
        static readonly Color Lime = new Color32(0xC9, 0xE3, 0x8A, 0xFF);
        static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);
        static readonly Color Rec = new Color32(0xF0, 0x4A, 0x4A, 0xFF);

        string motion = "dance";
        bool IsE => eExperiment && ETitle.ContainsKey(round);
        [Tooltip("배치 맞추기 모드: 보정 전에 폰 각도 · 거리 · 전신이 들어오는지 2D 관절로 짐작해 보여 준다")]
        public bool guide = false;
        [Tooltip("배치 맞추기에서 거리를 짐작할 때 쓰는 키 (cm)")]
        public float heightCm = 179f;
        [Tooltip("배치 맞추기 목표 거리 (m)")]
        public float targetDistance = 3.0f;
        string heightText = "179";
        // 폰별 짐작값 (부드럽게): 각도(왼쪽 +), 거리, 전신, 가운데
        readonly float[] gYaw = new float[Cams + 1], gDist = new float[Cams + 1], gCenter = new float[Cams + 1];
        readonly bool[] gHas = new bool[Cams + 1], gFull = new bool[Cams + 1];
        readonly float[] gSeen = new float[Cams + 1];
        float frontRatio = 0.66f, frontHip = 0.45f;   // 정면에서 본 어깨 · 골반 폭 ÷ 몸통 길이 (폰 1로 배운다)
        CameraCalibrator calib;
        PhoneReceiverView view;
        PhoneMocap mocap;
        PhoneVideoReceiver video;
        readonly Texture2D[] tex = new Texture2D[Cams + 1];
        readonly int[] lastSeq = new int[Cams + 1];
        readonly float[] lastFrameAt = new float[Cams + 1];
        readonly float[] latencyMs = new float[Cams + 1];
        readonly float[] videoFps = new float[Cams + 1];
        readonly int[] framesAt = new int[Cams + 1];
        readonly PhoneCamStatus[] st = new PhoneCamStatus[Cams + 1];
        readonly Frame2D peek = new Frame2D();
        volatile string[] allowed = new string[0];
        float secondAt, allowAt, qrAt;
        string code = "", qrIp = "";
        Texture2D qr;
        bool viewShowWas;
        readonly List<KeyValuePair<VisualElement, StyleEnum<DisplayStyle>>> hiddenUi = new List<KeyValuePair<VisualElement, StyleEnum<DisplayStyle>>>();
        GUIStyle big, big2, small, button, field, center, big2c, cellStyle;
        FileStream vidOut;
        string vidPath = "";
        int vidFrames;
        readonly byte[] vidHead = new byte[12];
        Rect stageRect;

        void Start()
        {
            if (stage == null) stage = FindFirstObjectByType<LessonStage>();
            if (stage == null) { Debug.LogError("[실험 화면] LessonStage가 없습니다"); enabled = false; return; }
            if (eExperiment) { round = "EV"; RefreshDone(); motion = NextMotion(); }
            stage.UseMocap();
            stage.SetView(LessonStage.View.MineOnly);
            view = FindFirstObjectByType<PhoneReceiverView>();
            mocap = FindFirstObjectByType<PhoneMocap>();
            code = Random.Range(1000, 10000).ToString();
            if (view != null)
            {
                view.SetConfirmCode(code);
                viewShowWas = view.showOnScreen;
                view.showOnScreen = false;           // 수신기 · 3D 상태 글씨는 이 화면 아래 줄이 대신 보여 준다
            }
            video = new PhoneVideoReceiver { Allow = IsAllowed };
            if (!video.Start()) Debug.LogWarning("[실험 화면] " + video.Status);
            HideAppUi();
            Debug.Log("[실험 화면] 확인 번호 " + code + " · Tab = 단추 숨기기 · 녹화 이름 = <회차>_<동작>");
        }

        void OnDestroy()
        {
            CloseVideo();
            video?.Dispose();
            for (int i = 0; i < tex.Length; i++) if (tex[i] != null) Destroy(tex[i]);
            if (qr != null) Destroy(qr);
            if (view != null) view.showOnScreen = viewShowWas;
            foreach (var kv in hiddenUi) kv.Key.style.display = kv.Value;
        }

        // 노트북 앱 화면(UI Toolkit)이 있으면 가린다 → 이 화면만 녹화된다. 끄면 되돌린다
        void HideAppUi()
        {
            foreach (var doc in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                var root = doc.rootVisualElement;
                if (root == null) continue;
                hiddenUi.Add(new KeyValuePair<VisualElement, StyleEnum<DisplayStyle>>(root, root.style.display));
                root.style.display = DisplayStyle.None;
            }
        }

        // 받는 스레드에서 불린다: 인사로 승인된 폰 주소만
        bool IsAllowed(IPAddress a)
        {
            string ip = a.ToString();
            if (a.IsIPv4MappedToIPv6) ip = a.MapToIPv4().ToString();
            foreach (var s in allowed) if (s == ip || s.StartsWith(ip + ":")) return true;
            return false;
        }

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame) controls = !controls;
            var rx = view != null ? view.Receiver : null;

            if (rx != null && Time.unscaledTime >= allowAt)
            {
                allowAt = Time.unscaledTime + 0.5f;
                var list = new List<string>();
                for (int c = 1; c <= Cams; c++)
                {
                    rx.GetStatus(c, ref st[c]);
                    if (st[c].Seen && (st[c].HelloOk || !rx.HelloRequired) && !string.IsNullOrEmpty(st[c].Address)) list.Add(st[c].Address);
                }
                allowed = list.ToArray();
            }

            bool rec = rx != null && rx.Recording && !rx.Replaying;
            if (rec && vidOut == null && !string.IsNullOrEmpty(rx.RecordingPath)) OpenVideo(Path.ChangeExtension(rx.RecordingPath, null) + ".front.vid");
            else if (!rec && vidOut != null) CloseVideo();

            for (int c = 1; c <= Cams; c++)
            {
                if (!video.TryTake(c, ref lastSeq[c], out var data, out double t)) continue;
                if (c == 1 && vidOut != null) WriteVideo(data, t);
                if (tex[c] == null) tex[c] = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "폰 " + c + " 영상" };
                if (tex[c].LoadImage(data, false)) { lastFrameAt[c] = Time.unscaledTime; latencyMs[c] = (float)((LaptopClock.Now - t) * 1000.0); }
            }
            if (Time.unscaledTime - secondAt >= 1f)
            {
                float dt = Time.unscaledTime - secondAt;
                secondAt = Time.unscaledTime;
                for (int c = 1; c <= Cams; c++) { int f = video.Frames(c); videoFps[c] = (f - framesAt[c]) / dt; framesAt[c] = f; }
            }

            if (IsE) UpdateE(rx);

            if (Time.unscaledTime >= qrAt)
            {
                qrAt = Time.unscaledTime + 2f;
                string ip = LaptopAddress.Best();
                if (!string.IsNullOrEmpty(ip) && ip != qrIp)
                {
                    qrIp = ip;
                    if (qr != null) Destroy(qr);
                    qr = QrTexture.Make(LaptopQr.Text(ip, code));
                }
            }

            if (guide && rx != null)
                for (int c = 1; c <= Cams; c++)
                    if (rx.TryPeek(c, peek)) Estimate(c, peek);

            // 3D 칸 = 화면 왼쪽 (픽셀은 위가 0, 무대는 왼쪽 아래가 0)
            Compute(out stageRect, out _, out _, out _);
            if (stage != null && stageRect.width > 16 && stageRect.height > 16)
            {
                stage.Resize((int)stageRect.width, (int)stageRect.height);
                stage.SetViewport(new Rect(stageRect.x / Screen.width, 1f - stageRect.yMax / Screen.height, stageRect.width / Screen.width, stageRect.height / Screen.height));
            }
        }

        void OpenVideo(string path)
        {
            try
            {
                vidOut = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
                vidOut.Write(new byte[] { (byte)'T', (byte)'V', (byte)'I', (byte)'D' }, 0, 4);
                vidPath = path; vidFrames = 0;
            }
            catch (IOException e) { Debug.LogWarning("[실험 화면] 정면 영상 저장 실패: " + e.Message); vidOut = null; }
        }

        void WriteVideo(byte[] jpeg, double t)
        {
            try
            {
                uint n = (uint)jpeg.Length;
                for (int i = 0; i < 4; i++) vidHead[i] = (byte)(n >> (8 * i));
                ulong bits = (ulong)System.BitConverter.DoubleToInt64Bits(t);
                for (int i = 0; i < 8; i++) vidHead[4 + i] = (byte)(bits >> (8 * i));
                vidOut.Write(vidHead, 0, 12);
                vidOut.Write(jpeg, 0, jpeg.Length);
                vidFrames++;
            }
            catch (IOException e) { Debug.LogWarning("[실험 화면] 정면 영상 쓰기 실패: " + e.Message); CloseVideo(); }
        }

        void CloseVideo()
        {
            if (vidOut == null) return;
            try { vidOut.Dispose(); } catch (IOException) { }
            vidOut = null;
            Debug.Log($"[실험 화면] 정면 영상 {vidFrames}장 저장: {vidPath}" + (vidFrames == 0 ? " (폰 1 영상이 안 왔음 — 폰 1에서 영상 보내기를 켰는지)" : ""));
        }

        void Compute(out Rect stage3d, out Rect top, out Rect bottom, out Rect right)
        {
            float w = Screen.width, h = Screen.height;
            float topH = Mathf.Round(h * 0.075f), botH = Mathf.Round(h * 0.055f), rightW = Mathf.Round(w * 0.27f);
            top = new Rect(0, 0, w, topH);
            bottom = new Rect(0, h - botH, w, botH);
            right = new Rect(w - rightW, topH, rightW, h - topH - botH);
            stage3d = new Rect(0, topH, w - rightW, h - topH - botH);
        }

        void Styles()
        {
            if (big != null) return;
            int s = Mathf.Max(14, Screen.height / 45);
            big = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(s * 1.25f), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            big.normal.textColor = Color.white;
            small = new GUIStyle(GUI.skin.label) { fontSize = s, alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Clip };
            small.normal.textColor = Dim;
            big2 = new GUIStyle(small) { fontStyle = FontStyle.Bold };
            big2.normal.textColor = Color.white;
            center = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            button = new GUIStyle(GUI.skin.button) { fontSize = s };
            field = new GUIStyle(GUI.skin.textField) { fontSize = s };
            big2c = new GUIStyle(big2) { alignment = TextAnchor.MiddleCenter };
            cellStyle = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
        }

        void OnGUI()
        {
            if (stage == null) return;
            Styles();
            Compute(out var s3, out var top, out var bot, out var right);
            Fill(new Rect(0, 0, Screen.width, Screen.height), Back);
            if (guide) DrawGuide(s3);
            else if (stage.Texture != null) GUI.DrawTexture(s3, stage.Texture, ScaleMode.StretchToFill, false);

            DrawTop(top);
            DrawPhones(right);
            DrawBottom(bot);
            if (IsE && controls && !guide) { DrawProgress(s3); DrawRecBar(s3); }
            DrawQr(s3);
        }

        string Label => round + "_" + motion;

        void DrawTop(Rect r)
        {
            Fill(r, Panel);
            Fill(new Rect(r.x, r.yMax - 1, r.width, 1), Line);
            var names = Layout.TryGetValue(round, out var n) ? n : new[] { "폰 1", "폰 2", "폰 3", "폰 4" };
            float pad = r.height * 0.18f, x = pad;
            var title = new GUIContent(IsE ? $"E 실험 · {round} {ETitle[round]}" : $"{round}회차  ·  " + string.Join(" · ", names));
            float titleW = big.CalcSize(title).x;
            GUI.Label(new Rect(x, r.y, titleW, r.height), title, big);
            x += titleW + pad * 2f;

            var rx = view != null ? view.Receiver : null;
            bool recording = rx != null && rx.Recording;
            if (recording)
            {
                var dot = new Rect(x, r.y + r.height * 0.32f, r.height * 0.36f, r.height * 0.36f);
                if (Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f) Fill(dot, Rec);
                var recText = new GUIContent($"REC  {Label}  {rx.RecordingSeconds:F1}초");
                float recW = big.CalcSize(recText).x;
                GUI.Label(new Rect(dot.xMax + pad * 0.5f, r.y, recW, r.height), recText, big);
                x = dot.xMax + pad * 0.5f + recW + pad * 2f;
            }
            else if (!controls) GUI.Label(new Rect(x, r.y, r.width - x, r.height), Label, big);

            if (!controls) return;
            // 단추 줄 (Tab으로 숨김). 남은 폭에 다 들어가게 단추 크기를 줄인다 (폭 단위 u, 단추 사이 4px)
            var rounds = eExperiment ? ERounds : new[] { "A", "B", "C", "D" };
            var motions = eExperiment ? EMotions : Motions;
            float[] motionU = new float[motions.Length];
            float units = rounds.Length * 1.3f + 1.6f + 3.4f + 3.2f + 3.2f, gaps = rounds.Length + motions.Length + 4;
            for (int i = 0; i < motions.Length; i++) { motionU[i] = motions[i].Length > 4 ? 1.9f : 1.35f; units += motionU[i]; }
            float avail = r.width - x - pad * 3f - gaps * 4f;
            float bh = r.height * 0.62f, u = Mathf.Min(bh, avail / units), by = r.y + (r.height - bh) / 2f;
            button.fontSize = Mathf.Clamp(Mathf.RoundToInt(u * 0.42f), 10, Mathf.Max(14, Screen.height / 45));
            float bx = x;
            foreach (var k in rounds)
                if (Toggle(ref bx, by, u * 1.3f, bh, k == "EC" ? "확인" : k, round == k) && !recording)
                {
                    round = k;
                    if (IsE) { RefreshDone(); motion = NextMotion(); }
                }
            if (Toggle(ref bx, by, u * 1.6f, bh, eExperiment ? "A~D" : "E 실험", false) && !recording)
            {
                eExperiment = !eExperiment;
                round = eExperiment ? "EV" : "D";
                motion = eExperiment ? NextMotion() : "dance";
            }
            bx += pad;
            for (int i = 0; i < motions.Length; i++)
                if (Toggle(ref bx, by, u * motionU[i], bh, motions[i], motion == motions[i]) && !recording) motion = motions[i];
            bx += pad;
            if (view != null && GUI.Button(new Rect(bx, by, u * 3.4f, bh), recording ? "■ 녹화 멈춤" : "● 녹화 " + (IsE ? (motion == "보정" ? "30초" : "21초") : Label), button))
            {
                if (recording) view.StopRecording();
                else { view.recordLabel = Label; view.StartRecording(); }
            }
            bx += u * 3.4f + 4f;
            if (mocap != null && GUI.Button(new Rect(bx, by, u * 3.2f, bh), "보정 다시 읽기", button)) mocap.LoadCameras();
            bx += u * 3.2f + 4f;
            var oldBg = GUI.backgroundColor;
            if (guide) GUI.backgroundColor = Lime;
            if (GUI.Button(new Rect(bx, by, u * 3.2f, bh), guide ? "배치 맞추기 끄기" : "배치 맞추기", button)) guide = !guide;
            GUI.backgroundColor = oldBg;
        }

        bool Toggle(ref float x, float y, float w, float h, string text, bool on)
        {
            var old = GUI.backgroundColor;
            if (on) GUI.backgroundColor = Lime;
            bool hit = GUI.Button(new Rect(x, y, w, h), text, button);
            GUI.backgroundColor = old;
            x += w + 4f;
            return hit;
        }

        void DrawPhones(Rect r)
        {
            Fill(r, Back);
            var names = Layout.TryGetValue(round, out var n) ? n : new[] { "폰 1", "폰 2", "폰 3", "폰 4" };
            int count = Mathf.Min(Phones, names.Length);
            float gap = 6f, ph = (r.height - gap * (count + 1)) / count;
            var rx = view != null ? view.Receiver : null;
            for (int c = 1; c <= count; c++)
            {
                var p = new Rect(r.x + gap, r.y + gap + (c - 1) * (ph + gap), r.width - gap * 2, ph);
                Fill(p, Panel);
                float line = small.fontSize * 1.45f, th = line * (IsE ? 3f : 2f) + 4f;
                var body = new Rect(p.x, p.y + th, p.width, p.height - th);
                bool fresh = tex[c] != null && Time.unscaledTime - lastFrameAt[c] < 1f;
                string state = !st[c].Seen ? "연결 안 됨"
                    : $"관절 {st[c].Fps:F0}fps" + (fresh ? $" · 영상 {videoFps[c]:F0}fps · 지연 {latencyMs[c]:F0}ms" : " · 영상 없음") + (st[c].PersonFound ? "" : " · 사람 없음");
                bool skipped = mocap != null && (mocap.skipCams >> c & 1) != 0;
                string saving = c == 1 && vidOut != null ? $"  · 영상 저장 {vidFrames}장" : "";
                GUI.Label(new Rect(p.x + 8, p.y + 2, p.width - 16, line), $"폰 {c}  {names[c - 1]}" + (skipped ? "  (3D에서 뺌)" : "") + saving, big2);
                if (controls && mocap != null)
                {
                    var bt = new Rect(p.xMax - 118, p.y + 4, 110, line);
                    var oldBg = GUI.backgroundColor;
                    if (skipped) GUI.backgroundColor = new Color32(0xF2, 0xA0, 0x5A, 0xFF);
                    if (GUI.Button(bt, skipped ? "3D에서 뺌" : "3D에 씀", button)) mocap.skipCams ^= 1 << c;
                    GUI.backgroundColor = oldBg;
                }
                GUI.Label(new Rect(p.x + 8, p.y + 2 + line, p.width - 16, line), state, small);
                bool wrong = false;
                if (IsE) wrong = DrawOrientation(new Rect(p.x + 8, p.y + 2 + line * 2f, p.width - 16, line), c);
                if (fresh) DrawFit(body, tex[c]);
                else if (rx != null && rx.TryPeek(c, peek)) DrawSkeleton(body, peek);
                else GUI.Label(body, "폰 " + c + " 기다리는 중", center);
                if (wrong)
                {
                    var band = new Rect(body.x, body.y + body.height * 0.38f, body.width, body.height * 0.24f);
                    Fill(band, new Color(0.95f, 0.55f, 0.2f, 0.85f));
                    GUI.Label(band, $"폰을 {(Want(c) ? "세로" : "가로")}로 돌려 주세요", big2c);
                }
            }
        }

        static void DrawFit(Rect r, Texture t)
        {
            float a = (float)t.width / Mathf.Max(1, t.height), w = r.width, h = w / a;
            if (h > r.height) { h = r.height; w = h * a; }
            GUI.DrawTexture(new Rect(r.x + (r.width - w) / 2f, r.y + (r.height - h) / 2f, w, h), t, ScaleMode.StretchToFill, false);
        }

        void DrawSkeleton(Rect r, Frame2D f)
        {
            float fw = Mathf.Max(1, f.Width), fh = Mathf.Max(1, f.Height);
            float sc = Mathf.Min(r.width / fw, r.height / fh) * 0.95f;
            float ox = r.x + (r.width - fw * sc) / 2f, oy = r.y + (r.height - fh * sc) / 2f;
            Vector2 P(int k) => new Vector2(ox + f.Kp[k * 3] * sc, oy + f.Kp[k * 3 + 1] * sc);
            bool Ok(int k) => f.Kp[k * 3 + 2] >= 0.3f;
            for (int i = 0; i < Bones.Length; i += 2)
                if (Ok(Bones[i]) && Ok(Bones[i + 1])) DrawLine(P(Bones[i]), P(Bones[i + 1]), Lime, 3f);
            for (int k = 0; k < 17; k++)
                if (Ok(k)) { var p = P(k); Fill(new Rect(p.x - 3, p.y - 3, 6, 6), Color.white); }
            GUI.Label(new Rect(r.x + 8, r.yMax - 22, r.width, 20), "2D 관절 (영상 없음)", small);
        }

        // ───── 배치 맞추기: 2D 관절로 폰 각도 · 거리 짐작 (보정 전 확인용, ±15° · ±10% 정도) ─────
        void Estimate(int c, Frame2D f)
        {
            float[] k = f.Kp;
            bool Ok(int j) => k[j * 3 + 2] >= 0.3f;
            float X(int j) => k[j * 3];
            float Y(int j) => k[j * 3 + 1];
            if (!(Ok(5) && Ok(6) && Ok(11) && Ok(12))) return;
            float shx = (X(5) + X(6)) / 2, shy = (Y(5) + Y(6)) / 2, hx = (X(11) + X(12)) / 2, hy = (Y(11) + Y(12)) / 2;
            float torso = Mathf.Sqrt((shx - hx) * (shx - hx) + (shy - hy) * (shy - hy));
            if (torso < 10f) return;
            float ratio = Mathf.Abs(X(5) - X(6)) / torso, hipRatio = Mathf.Abs(X(11) - X(12)) / torso;
            bool facing = (X(5) > X(6)) || (X(11) > X(12));               // 사람의 왼쪽이 화면 오른쪽 = 카메라를 보고 있음 (뒤에서 보면 2D 모델이 좌우를 바꿔 붙여 못 믿는다)
            if (c == 1 && X(5) > X(6))                                   // 정면 폰으로 이 사람의 어깨 · 골반 비율을 배운다
            {
                frontRatio = Mathf.Lerp(frontRatio, Mathf.Clamp(ratio, 0.4f, 1.0f), 0.02f);
                frontHip = Mathf.Lerp(frontHip, Mathf.Clamp(hipRatio, 0.2f, 0.8f), 0.02f);
            }
            float yaw = (Mathf.Acos(Mathf.Clamp01(ratio / frontRatio)) + Mathf.Acos(Mathf.Clamp01(hipRatio / frontHip))) * 0.5f * Mathf.Rad2Deg;   // 0 = 정면 · 90 = 옆
            if (!facing) yaw = 180f - yaw;
            float left = k[1 * 3 + 2] + k[3 * 3 + 2] + k[5 * 3 + 2], right = k[2 * 3 + 2] + k[4 * 3 + 2] + k[6 * 3 + 2];
            if (right > left) yaw = -yaw;                                  // 오른쪽 귀 · 눈이 더 잘 보이면 사람의 오른쪽에 있는 폰

            // 거리: 코 → 발목 ≈ 키의 87%
            bool full = Ok(0) && Ok(15) && Ok(16);
            float d = gDist[c];
            if (full)
            {
                float ankle = (Y(15) + Y(16)) / 2, px = ankle - Y(0);
                if (px > 20f && f.Fx > 0) d = f.Fx * (heightCm / 100f * 0.87f) / px;
                float top = Y(0) - px * 0.14f;                             // 머리 꼭대기 ≈ 코 위로 코-발목의 14%
                full = top > f.Height * 0.02f && ankle < f.Height * 0.98f;
            }
            float center = f.Width > 0 ? (hx / f.Width - 0.5f) : 0f;

            float a = gHas[c] ? 0.08f : 1f;
            gYaw[c] = gHas[c] ? AngleLerp(gYaw[c], yaw, a) : yaw;
            if (d > 0) gDist[c] = gHas[c] && gDist[c] > 0 ? Mathf.Lerp(gDist[c], d, a) : d;
            gCenter[c] = Mathf.Lerp(gCenter[c], center, a);
            gFull[c] = full;
            gHas[c] = true;
            gSeen[c] = Time.unscaledTime;
        }

        static float AngleLerp(float from, float to, float t) => from + Mathf.DeltaAngle(from, to) * t;

        void DrawGuide(Rect r)
        {
            Fill(r, Back);
            if (calib == null) calib = FindFirstObjectByType<CameraCalibrator>();
            if (calib != null) calib.showOnScreen = false;
            var names = Layout.TryGetValue(round, out var n) ? n : new[] { "폰 1", "폰 2", "폰 3", "폰 4" };
            var want = Target.TryGetValue(round, out var tw) ? tw : new[] { 0f, 0f, 0f, 0f };
            float pad = r.width * 0.04f, y = r.y + pad;
            var head = new GUIStyle(big) { fontSize = Mathf.RoundToInt(big.fontSize * 1.1f) };
            GUI.Label(new Rect(r.x + pad, y, r.width - pad * 2, head.fontSize * 1.6f), $"배치 맞추기 · {round}회차   (댄서는 가운데에서 폰 1을 보고 T자세)", head);
            y += head.fontSize * 2.2f;

            var cell = new GUIStyle(big) { fontSize = Mathf.RoundToInt(big.fontSize * 1.35f), alignment = TextAnchor.MiddleLeft };
            var note = new GUIStyle(small) { fontSize = Mathf.RoundToInt(small.fontSize * 1.1f), wordWrap = true };
            int count = Mathf.Min(Phones, Mathf.Min(names.Length, want.Length));
            float rowH = (r.yMax - y - pad * 2.2f) / count;
            for (int c = 1; c <= count; c++)
            {
                var row = new Rect(r.x + pad, y + (c - 1) * rowH, r.width - pad * 2, rowH - 10);
                Fill(row, Panel);
                float x = row.x + 20, colW = (row.width - 40) / 5f;
                // 보정 각도 (지금 읽은 보정 파일의 진짜 자리)
                var pose = mocap != null ? mocap.Rig.Get(c) : null;
                if (pose != null)
                {
                    float ca = Mathf.Atan2((float)pose.Center[0], (float)pose.Center[2]) * Mathf.Rad2Deg;
                    float cd = Mathf.Sqrt((float)(pose.Center[0] * pose.Center[0] + pose.Center[2] * pose.Center[2]));
                    bool cok = Mathf.Abs(Mathf.DeltaAngle(want[c - 1], ca)) <= 15f;
                    Cell(new Rect(x + colW * 4, row.y, colW, row.height), $"{ca:+0;-0}°", $"보정 결과 · {cd:F1}m · 높이 {pose.Center[1]:F2}m", cok, cell, note);
                }
                else GUI.Label(new Rect(x + colW * 4, row.y, colW, row.height), "보정 없음", note);
                GUI.Label(new Rect(x, row.y, colW, row.height * 0.55f), $"폰 {c}", cell);
                GUI.Label(new Rect(x, row.y + row.height * 0.5f, colW, row.height * 0.4f), $"목표 {names[c - 1]}", note);
                bool live = gHas[c] && Time.unscaledTime - gSeen[c] < 1.5f;
                if (!live) { GUI.Label(new Rect(x + colW, row.y, colW * 3, row.height), "어깨 · 골반이 안 보임 → 사람이 화면에 들어오게", note); continue; }

                float dy = Mathf.DeltaAngle(want[c - 1], gYaw[c]);
                bool back = Mathf.Abs(want[c - 1]) > 95f;
                bool yawOk = c == 1 ? Mathf.Abs(gYaw[c]) < 20f : Mathf.Abs(dy) <= 15f;
                if (back)
                {
                    Cell(new Rect(x + colW, row.y, colW, row.height), "뒤쪽", "2D로는 못 잼 → 빠른 위치 확인", false, cell, note);
                    goto Dist;
                }
                string yawHow = c == 1 ? (yawOk ? "정면 맞음" : "댄서가 폰 1을 정면으로 보게")
                    : yawOk ? "맞음" : (Mathf.Abs(gYaw[c]) < Mathf.Abs(want[c - 1]) ? $"뒤쪽으로 {Mathf.Abs(dy):F0}° 더 돌기" : $"앞쪽으로 {Mathf.Abs(dy):F0}° 당기기");
                Cell(new Rect(x + colW, row.y, colW, row.height), $"{gYaw[c]:+0;-0}°", yawHow, yawOk, cell, note);
            Dist:

                float dd = gDist[c] - targetDistance;
                bool distOk = gDist[c] > 0 && Mathf.Abs(dd) <= 0.3f;
                string distHow = gDist[c] <= 0 ? "발목이 안 보임" : distOk ? "맞음" : dd > 0 ? $"{dd:F1}m 가까이" : $"{-dd:F1}m 멀리";
                Cell(new Rect(x + colW * 2, row.y, colW, row.height), gDist[c] > 0 ? $"{gDist[c]:F1}m" : "-", distHow, distOk, cell, note);

                bool centerOk = Mathf.Abs(gCenter[c]) < 0.15f;
                string frame = !gFull[c] ? "머리 · 발이 잘림" : !centerOk ? (gCenter[c] > 0 ? "사람이 오른쪽 → 폰을 오른쪽으로 돌리기" : "사람이 왼쪽 → 폰을 왼쪽으로 돌리기") : "맞음";
                Cell(new Rect(x + colW * 3, row.y, colW, row.height), gFull[c] && centerOk ? "전신" : "화면", frame, gFull[c] && centerOk, cell, note);
            }
            string cs = calib == null ? "" : calib.State == CameraCalibrator.Step.Idle ? "" : calib.Busy && calib.Remaining > 0 ? $"{calib.Message} ({calib.Remaining:F0}초)" : calib.Message;
            GUI.Label(new Rect(r.x + pad, r.yMax - pad * 2f, r.width * 0.62f, pad * 1.6f),
                string.IsNullOrEmpty(cs) ? $"2D 짐작: 앞 · 옆 각도 ±15° · 거리 ±10% (키 {heightCm:F0}cm). 뒤쪽 각도 · 정확한 자리는 [빠른 위치 확인] = 20초 걸으며 팔 크게" : "빠른 위치 확인: " + cs, note);
            if (controls && calib != null)
            {
                var b = new Rect(r.xMax - pad - r.width * 0.3f, r.yMax - pad * 2.1f, r.width * 0.3f, pad * 1.7f);
                if (calib.Busy) { if (GUI.Button(b, "빠른 위치 확인 취소", button)) calib.Cancel(); }
                else if (GUI.Button(b, "빠른 위치 확인 (20초)", button)) calib.Begin(heightCm, 20f);
            }
            if (controls)
            {
                var fr = new Rect(r.xMax - pad - 200, r.y + pad, 120, head.fontSize * 1.5f);
                GUI.Label(new Rect(fr.x - 70, fr.y, 70, fr.height), "키 cm", small);
                heightText = GUI.TextField(fr, heightText, 3, field);
                if (float.TryParse(heightText, out var hcm) && hcm > 100 && hcm < 230) heightCm = hcm;
            }
        }

        static void Cell(Rect r, string value, string how, bool ok, GUIStyle cell, GUIStyle note)
        {
            var old = cell.normal.textColor;
            cell.normal.textColor = ok ? Lime : new Color32(0xF2, 0xA0, 0x5A, 0xFF);
            GUI.Label(new Rect(r.x, r.y, r.width, r.height * 0.55f), value, cell);
            cell.normal.textColor = old;
            GUI.Label(new Rect(r.x, r.y + r.height * 0.5f, r.width - 10, r.height * 0.45f), how, note);
        }

        void DrawBottom(Rect r)
        {
            Fill(r, Panel);
            Fill(new Rect(r.x, r.y, r.width, 1), Line);
            float pad = r.height * 0.25f;
            string text = mocap == null ? "3D 계산(PhoneMocap) 없음"
                : $"카메라 {mocap.cameras}대  ·  몸 {mocap.bodyPoints}/17점  ·  채움 {mocap.filledJoints}  ·  유지 {mocap.heldJoints}  ·  3D {mocap.fps:F0}fps  ·  오차 {mocap.errorPx:F1}px  ·  {mocap.status}";
            GUI.Label(new Rect(pad, r.y, r.width * 0.8f, r.height), text, small);
            if (!controls || mocap == null) return;
            float bh = r.height * 0.7f;
            if (GUI.Button(new Rect(r.xMax - bh * 5f - pad, r.y + (r.height - bh) / 2f, bh * 5f, bh), mocap.singleViewFill ? "빈 관절 채우기 켬" : "빈 관절 채우기 끔", button))
                mocap.singleViewFill = !mocap.singleViewFill;
        }

        // 폰이 다 붙기 전에는 3D 칸 왼쪽 위에 QR (폰 앱으로 찍으면 주소 · 확인 번호가 들어간다)
        void DrawQr(Rect s3)
        {
            int connected = 0;
            int need = Phones;
            for (int c = 1; c <= need; c++) if (st[c].Seen && st[c].SilentSec < 2f) connected++;
            if (connected >= need || qr == null || !controls || guide) return;
            float q = Mathf.Min(s3.height * 0.32f, 260f), pad = 16f;
            var box = new Rect(IsE ? s3.xMax - pad - q - 24 : s3.x + pad, s3.y + pad, q + 24, q + 70);   // E 실험은 왼쪽 위에 진행판
            Fill(box, Panel);
            GUI.DrawTexture(new Rect(box.x + 12, box.y + 12, q, q), qr, ScaleMode.ScaleToFit, false);
            GUI.Label(new Rect(box.x + 12, box.y + q + 14, q, 48), $"{qrIp}:9870 · 확인 번호 {code}\n폰 {connected}/{need}대 연결", center);
        }

        // ───── E 실험 ─────
        bool Want(int c) => round == "EC" ? confirmPortrait[c - 1] : EPortrait.TryGetValue(round, out var w) && w[c - 1];

        void UpdateE(PhoneReceiver rx)
        {
            if (rx == null) return;
            // 폰 방향 · 화면 밖: 새 2D 프레임마다
            for (int c = 1; c <= Cams; c++)
            {
                if (!rx.TryPeek(c, peek) || peek.Seq == peekSeq[c]) continue;
                peekSeq[c] = peek.Seq;
                if (!peek.PersonFound) continue;
                int o = Orientation(peek);
                if (o != 0) orientVote[c] = Mathf.Clamp(orientVote[c] + o, -15, 15);
                offScreen[c] = Mathf.Lerp(offScreen[c], OffScreen(peek) ? 1f : 0f, 0.03f);
            }
            // 21초(보정 30초)에 저절로 멈추고 다음 칸으로
            bool rec = rx.Recording && !rx.Replaying;
            if (rec && view != null && rx.RecordingSeconds >= (motion == "보정" ? ECalibSeconds : ESeconds))
            {
                view.StopRecording();
                rec = false;
            }
            if (wasRecording && !rec) { RefreshDone(); motion = NextMotion(); }
            wasRecording = rec;
            if (Time.unscaledTime >= doneAt) RefreshDone();
        }

        // 2D 관절로 폰 방향 짐작: 사람이 선 축(코 → 발목, 없으면 어깨 → 골반)이 영상의 긴 쪽을 따라가면 세로. +1 세로 · -1 가로 · 0 모름
        static int Orientation(Frame2D f)
        {
            float[] k = f.Kp;
            bool Ok(int j) => k[j * 3 + 2] >= 0.3f;
            float ax, ay, bx, by;
            if (Ok(0) && Ok(15) && Ok(16)) { ax = k[0]; ay = k[1]; bx = (k[45] + k[48]) / 2; by = (k[46] + k[49]) / 2; }
            else if (Ok(5) && Ok(6) && Ok(11) && Ok(12)) { ax = (k[15] + k[18]) / 2; ay = (k[16] + k[19]) / 2; bx = (k[33] + k[36]) / 2; by = (k[34] + k[37]) / 2; }
            else return 0;
            float dx = Mathf.Abs(bx - ax), dy = Mathf.Abs(by - ay);
            if (dx + dy < 20f) return 0;
            bool alongLong = f.Width >= f.Height ? dx > dy : dy > dx;
            return alongLong ? 1 : -1;
        }

        // 몸 17점 중 하나라도 영상 가장자리(짧은 변의 2%)에 걸리거나 밖이면 true
        static bool OffScreen(Frame2D f)
        {
            float m = 0.02f * Mathf.Min(f.Width, f.Height);
            for (int j = 0; j < 17; j++)
            {
                if (f.Kp[j * 3 + 2] < 0.3f) continue;
                float x = f.Kp[j * 3], y = f.Kp[j * 3 + 1];
                if (x < m || y < m || x > f.Width - m || y > f.Height - m) return true;
            }
            return false;
        }

        // 폰 칸 세 번째 줄: 목표 방향 · 지금 방향 · 화면 밖. 방향이 틀리면 true
        bool DrawOrientation(Rect r, int c)
        {
            bool want = Want(c);
            bool seen = st[c].Seen && Mathf.Abs(orientVote[c]) >= 5;
            bool now = orientVote[c] > 0, wrong = seen && now != want;
            float w = r.width * 0.42f;
            var old = big2.normal.textColor;
            big2.normal.textColor = !seen ? Dim : wrong ? new Color32(0xF2, 0xA0, 0x5A, 0xFF) : Lime;
            string text = $"목표 {(want ? "세로" : "가로")} · 지금 " + (!seen ? "?" : (now ? "세로" : "가로") + (wrong ? " ✗" : " ✓"));
            if (round == "EC" && controls && GUI.Button(new Rect(r.x, r.y, w, r.height), text, button)) confirmPortrait[c - 1] = !confirmPortrait[c - 1];
            else if (round != "EC" || !controls) GUI.Label(new Rect(r.x, r.y, w + 40, r.height), text, big2);
            big2.normal.textColor = old;
            if (st[c].Seen) GUI.Label(new Rect(r.x + w + 48, r.y, r.width - w - 48, r.height), $"화면 밖 {offScreen[c] * 100:F0}%", small);
            return wrong;
        }

        string NextMotion()
        {
            if (!done.Contains(round + "_보정")) return "보정";
            var order = EOrder.TryGetValue(round, out var o) ? o : new[] { 1, 2, 3, 4, 5 };
            foreach (int i in order) if (!done.Contains(round + "_" + EMotions[i])) return EMotions[i];
            return motion;
        }

        // data/recordings에 "<회차>_<동작>.tmr"로 끝나는 녹화가 있으면 찍은 것
        void RefreshDone()
        {
            doneAt = Time.unscaledTime + 3f;
            done.Clear();
            if (view == null) view = FindFirstObjectByType<PhoneReceiverView>();
            if (view == null) return;
            string dir = view.RecordFolder();
            if (!Directory.Exists(dir)) return;
            var rx = view.Receiver;
            string now = rx != null && rx.Recording ? Path.GetFullPath(rx.RecordingPath) : "";
            foreach (var f in Directory.GetFiles(dir, "*.tmr"))
            {
                if (now.Length > 0 && Path.GetFullPath(f) == now) continue;   // 지금 찍는 중인 녹화는 아직 안 찍은 것
                string n = Path.GetFileNameWithoutExtension(f);
                foreach (var r in ERounds)
                    foreach (var m in EMotions)
                        if (n.EndsWith("_" + r + "_" + m)) done.Add(r + "_" + m);
            }
        }

        // 진행판: 방향 × (보정 + 5종). ✓ 찍음 · ▶ 지금 고른 칸 · · 아직
        void DrawProgress(Rect s3)
        {
            float cw = Mathf.Max(44f, small.fontSize * 3.6f), rh = small.fontSize * 1.7f, lw = small.fontSize * 3.2f, pad = 14f;
            var box = new Rect(s3.x + pad, s3.y + pad, lw + cw * EMotions.Length + 20, rh * (ERounds.Length + 2) + 20);
            Fill(box, new Color(Panel.r, Panel.g, Panel.b, 0.92f));
            float x0 = box.x + 10 + lw, y = box.y + 8;
            for (int i = 0; i < EMotions.Length; i++) GUI.Label(new Rect(x0 + cw * i, y, cw, rh), EMotions[i], cellStyle);
            y += rh;
            foreach (var r in ERounds)
            {
                if (r == round) Fill(new Rect(box.x + 4, y, box.width - 8, rh), new Color(1f, 1f, 1f, 0.06f));
                GUI.Label(new Rect(box.x + 10, y, lw, rh), r == "EC" ? "확인" : r, r == round ? big2 : small);
                for (int i = 0; i < EMotions.Length; i++)
                {
                    string key = r + "_" + EMotions[i];
                    bool here = r == round && EMotions[i] == motion;
                    var old = cellStyle.normal.textColor;
                    cellStyle.normal.textColor = here ? Lime : done.Contains(key) ? Color.white : Dim;
                    GUI.Label(new Rect(x0 + cw * i, y, cw, rh), here ? "▶" : done.Contains(key) ? "✓" : "·", cellStyle);
                    cellStyle.normal.textColor = old;
                }
                y += rh;
            }
            var o = EOrder.TryGetValue(round, out var eo) ? eo : new[] { 1, 2, 3, 4, 5 };
            string next = NextMotion();
            bool all = done.Contains(round + "_" + next) && next != "보정";
            GUI.Label(new Rect(box.x + 10, y + 2, box.width - 20, rh),
                (all ? $"{round} 다 찍음" : $"다음: {round}_{next}") + $" · 순서 {string.Join(" ", o)}", small);
        }

        // 녹화 중: 3D 칸 아래 가운데에 경과 시간 + 8번 반복 막대
        void DrawRecBar(Rect s3)
        {
            var rx = view != null ? view.Receiver : null;
            if (rx == null || !rx.Recording) return;
            float t = (float)rx.RecordingSeconds, total = motion == "보정" ? ECalibSeconds : ESeconds;
            float w = Mathf.Min(s3.width * 0.5f, 520f), h = small.fontSize * 1.6f;
            var r = new Rect(s3.center.x - w / 2f, s3.yMax - h * 3.2f, w, h * 2.6f);
            Fill(r, new Color(Panel.r, Panel.g, Panel.b, 0.92f));
            string head = $"● {Label}  {t:F1} / {total:F0}초";
            if (motion != "보정")
            {
                int n = Mathf.Clamp(Mathf.CeilToInt((t - 1f) / (EBeat * 4f)), 0, 8);   // 처음 1초는 박수
                head += t < 1f ? "  · 박수" : $"  · 8번 중 {n}번째";
                float sw = (w - 20f - 7 * 4f) / 8f;
                for (int i = 0; i < 8; i++) Fill(new Rect(r.x + 10 + i * (sw + 4f), r.y + h * 1.4f, sw, h * 0.8f), i < n ? Lime : Line);
            }
            else
            {
                Fill(new Rect(r.x + 10, r.y + h * 1.4f, w - 20, h * 0.8f), Line);
                Fill(new Rect(r.x + 10, r.y + h * 1.4f, (w - 20) * Mathf.Clamp01(t / total), h * 0.8f), Lime);
            }
            GUI.Label(new Rect(r.x + 10, r.y + 4, w - 20, h), head, big2);
        }

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        static void DrawLine(Vector2 a, Vector2 b, Color c, float width)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - width / 2f, len, width), c);
            GUI.matrix = m;
        }
    }
}
