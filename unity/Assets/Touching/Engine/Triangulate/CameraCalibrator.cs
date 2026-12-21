// 카메라 위치 맞추기(보정)를 앱 안에서: 단추 하나로 녹화 → 계산 → 적용 (디자인의 "위치 맞추기" 단계)
//
// 하는 일
//   1) 3초 뒤부터 seconds초 동안 폰 3대 데이터를 녹화한다 (이름 "보정용"). 그동안 한 사람이 구역을 구석구석 걸으며 팔을 크게 움직인다
//   2) tools/calibrate.py <녹화> --height <키> 를 돌린다 (지금까지 터미널에서 손으로 하던 것)
//   3) 나온 .cameras.json을 PhoneMocap에 바로 적용한다 (Play를 껐다 켜지 않아도 된다)
// 화면
//   - 지금은 엔진이 직접 그리는 임시 창(왼쪽 아래, F7로 숨김·보임). 키(cm)를 넣고 "시작"
//   - C가 디자인된 화면에 넣을 때: Begin(키cm, 초) · Cancel() · State · Message · Remaining · ErrorPx 를 쓰고 showOnScreen을 끈다
//   - 위치 맞추기 화면 (12/4, #46): 걷는 동안 = 폰마다 CamConnected · CamSees · CamX(화면 가로 자리) · CamCoverage(지나간 칸) + SeenAllSeconds(3대가 같이 본 시간)
//                                  끝난 뒤 = ResultCams(계산된 폰 자리 · 방향) · WalkPath(걸은 경로, PathReady가 true가 되면) — 위에서 본 그림용
//     "지난번 위치 그대로 쓰기"는 ShowExisting() → ResultCams · LastCreated · ErrorPx (지금 PhoneMocap이 쓰는 보정 파일)
// 한계
//   - 계산이 파이썬 도구라 **에디터에서만** 된다 (저장소의 .venv 필요). 빌드한 앱에서는 "아직 안 됨"이라고 알려 준다
//   - PhoneMocap이 켜질 때 같은 오브젝트에 자동으로 붙는다
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Touching.Core;
using Touching.Sources;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace Touching.Triangulate
{
    [RequireComponent(typeof(PhoneReceiverView))]
    public class CameraCalibrator : MonoBehaviour
    {
        public enum Step { Idle, GetReady, Recording, Computing, Done, Failed }

        [Tooltip("걷는 사람의 키(cm). 크기와 바닥을 이 값으로 정한다")]
        public float heightCm = 170f;
        [Tooltip("녹화 길이(초). 30초를 권한다")]
        public float seconds = 30f;
        [Tooltip("시작을 누른 뒤 자리 잡을 시간(초)")]
        public float getReadySec = 3f;
        [Tooltip("엔진이 직접 그리는 임시 창. C의 화면이 생기면 끈다 (F7로도 숨김·보임)")]
        public bool showOnScreen = true;

        public Step State { get; private set; } = Step.Idle;
        /// <summary>화면에 보여 줄 문구</summary>
        public string Message { get; private set; } = "";
        /// <summary>지금 단계의 남은 시간(초)</summary>
        public float Remaining { get; private set; }
        /// <summary>마지막 보정의 "다시 비춘 오차"(px). 아직 없으면 -1</summary>
        public float ErrorPx { get; private set; } = -1f;
        public bool Busy => State == Step.GetReady || State == Step.Recording || State == Step.Computing;

        // ───────── 위치 맞추기 화면용 (CalibrationView) ─────────
        /// <summary>폰 번호 범위 (0~MaxCams-1). 폰 앱은 1~4를 쓴다</summary>
        public const int MaxCams = PhoneReceiver.MaxCams;
        /// <summary>이 폰이 연결돼 있나 (최근 0.5초 안에 프레임이 왔나)</summary>
        public bool CamConnected(int cam) => (uint)cam < MaxCams && camOn[cam];
        /// <summary>이 폰이 지금 사람을 보나</summary>
        public bool CamSees(int cam) => (uint)cam < MaxCams && camSees[cam];
        /// <summary>그 폰 화면(세워 본 미리보기)에서 사람 가운데의 가로 자리 0~1. 안 보이면 -1</summary>
        public float CamX(int cam) => (uint)cam < MaxCams && camSees[cam] ? camX[cam] : -1f;
        /// <summary>녹화하는 동안 그 폰 화면 가로에서 사람이 지나간 칸 (비트 k = 칸 k, 칸 수 = CalibrationView.Bins). 시작하면 0부터</summary>
        public int CamCoverage(int cam) => (uint)cam < MaxCams ? camCov[cam] : 0;
        /// <summary>연결된 폰들의 "화면에 찍힌 곳" 평균 (0~1)</summary>
        public float Coverage
        {
            get
            {
                int on = 0, bits = 0;
                for (int c = 0; c < MaxCams; c++) { if (!camOn[c] && camCov[c] == 0) continue; on++; for (int k = 0; k < CalibrationView.Bins; k++) if ((camCov[c] & (1 << k)) != 0) bits++; }
                return on == 0 ? 0f : bits / (float)(on * CalibrationView.Bins);
            }
        }
        /// <summary>녹화하는 동안 연결된 폰이 모두(2대 이상) 동시에 사람을 본 시간 (초). 정확도와 직접 이어지는 숫자</summary>
        public float SeenAllSeconds { get; private set; }
        /// <summary>계산된(또는 ShowExisting으로 읽은) 폰 자리 · 방향. 위에서 본 좌표(미터): x = 세계 X, y = 세계 Z(+ = 정면 폰 쪽)</summary>
        public IReadOnlyList<CalibrationView.TopCam> ResultCams => resultCams;
        /// <summary>방금 걸은 경로 (위에서 본 골반 자리, 같은 좌표). 계산이 끝난 뒤 백그라운드에서 채운다 → PathReady</summary>
        public IReadOnlyList<Vector2> WalkPath => walkPath;
        public bool PathReady { get; private set; }
        /// <summary>그 보정 파일을 만든 때 (보정 파일의 created)</summary>
        public string LastCreated { get; private set; } = "";
        /// <summary>마지막 결과의 보정 파일 (전체 경로)</summary>
        public string ResultFile { get; private set; } = "";

        /// <summary>"지난번 위치 그대로 쓰기": 지금 PhoneMocap이 쓰는 보정 파일의 폰 자리 · 오차 · 만든 때를 읽는다 (경로는 없다). 파일이 없으면 false</summary>
        public bool ShowExisting()
        {
            if (mocap == null) mocap = GetComponent<PhoneMocap>();
            // Play를 켠 뒤에 생긴 보정 파일도 찾게, 아직 읽은 것이 없으면 다시 찾아 읽는다 (12/10)
            if (mocap != null && string.IsNullOrEmpty(mocap.LoadedCamerasPath)) mocap.LoadCameras();
            string file = mocap != null ? mocap.LoadedCamerasPath : "";
            walkPath.Clear(); PathReady = false;
            if (!CalibrationView.ReadCameras(file, resultCams, out string created, out float err)) return false;
            LastCreated = created; ErrorPx = err; ResultFile = file;
            return true;
        }

        // ───────── 추천 위치 (12/16): 같은 날 · 같은 배치로 잰 것 중 오차가 가장 작은 것 ─────────
        public string RecommendedFile { get; private set; } = "";
        public string RecommendedCreated { get; private set; } = "";
        public float RecommendedErrorPx { get; private set; } = -1f;
        readonly List<CalibrationView.TopCam> recommendedCams = new List<CalibrationView.TopCam>();

        /// <summary>추천 위치를 다시 고른다 (파일을 읽으므로 화면을 열 때 · 측정이 끝났을 때만). 쓸 보정이 없으면 false</summary>
        public bool FindRecommended()
        {
            if (mocap == null) mocap = GetComponent<PhoneMocap>();
            RecommendedFile = ""; RecommendedCreated = ""; RecommendedErrorPx = -1f;
            if (mocap == null) return false;
            string file = CalibrationView.Recommend(PhoneMocap.NewestCamerasFile());
            if (!CalibrationView.ReadCameras(file, recommendedCams, out string created, out float err)) return false;
            RecommendedFile = file; RecommendedCreated = created; RecommendedErrorPx = err;
            return true;
        }

        /// <summary>추천 위치를 지금부터 쓴다 (3D 계산도 이 보정으로)</summary>
        public bool UseRecommended()
        {
            if (Busy || (RecommendedFile.Length == 0 && !FindRecommended())) return false;
            if (Path.GetFullPath(RecommendedFile) != mocap.LoadedCamerasPath && !mocap.LoadCamerasFrom(RecommendedFile)) { mocap.LoadCameras(); return false; }
            mocap.camerasFile = RecommendedFile;
            return ShowExisting();
        }

        readonly bool[] camOn = new bool[MaxCams], camSees = new bool[MaxCams];
        readonly float[] camX = new float[MaxCams];
        readonly int[] camCov = new int[MaxCams];
        readonly Frame2D peek = new Frame2D();
        readonly List<CalibrationView.TopCam> resultCams = new List<CalibrationView.TopCam>();
        List<Vector2> walkPath = new List<Vector2>();
        Task<List<Vector2>> pathJob;

        // 폰마다 지금 보이는지 (매 프레임). 녹화하는 동안은 지나간 칸과 "3대가 같이 본 시간"도 쌓는다
        void UpdateCams()
        {
            var rx = view != null ? view.Receiver : null;
            int on = 0, seeing = 0;
            for (int c = 0; c < MaxCams; c++)
            {
                camSees[c] = CalibrationView.Sees(rx, c, peek, out camX[c]);
                var st = default(PhoneCamStatus);
                if (rx != null) rx.GetStatus(c, ref st);
                camOn[c] = rx != null && st.Seen && st.SilentSec <= 0.5f;
                if (camOn[c]) on++;
                if (camSees[c]) seeing++;
                if (State == Step.Recording && camSees[c]) camCov[c] |= 1 << CalibrationView.Bin(camX[c]);
            }
            if (State == Step.Recording && on >= 2 && seeing == on) SeenAllSeconds += Time.unscaledDeltaTime;
        }

        const string KeyHeight = "Touching.Engine.CalibHeightCm";
        const double ComputeTimeoutSec = 180;

        PhoneReceiverView view;
        PhoneMocap mocap;
        float stepEnd;
        string savedLabel = "", tmrPath = "", heightText = "";
        Task<Result> job;
        double jobStart;
        GUIStyle box, label, big, button, field;

        class Result { public int exit; public string output = ""; public string error = ""; }

        void Awake()
        {
            view = GetComponent<PhoneReceiverView>();
            mocap = GetComponent<PhoneMocap>();
            heightCm = PlayerPrefs.GetFloat(KeyHeight, heightCm);
            heightText = heightCm.ToString("0");
        }

        /// <summary>계산 도구(.venv · tools)가 있는 폴더. 에디터 = 저장소 맨 위, 빌드한 Windows 앱 = WEIV.exe가 든 폴더의 바로 위 (전시 PC: C:/weiv/app/WEIV.exe → C:/weiv)</summary>
        public static string ToolRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
        static string PythonPath()
        {
            string python = Path.Combine(ToolRoot, ".venv", "bin", "python");
            return File.Exists(python) ? python : Path.Combine(ToolRoot, ".venv", "Scripts", "python.exe");   // Windows
        }
        static string ScriptPath => Path.Combine(ToolRoot, "tools", "calibrate.py");
        static float canCheckedAt = -100f;
        static bool canMeasure;
        /// <summary>이 컴퓨터에서 위치를 잴 수 있나 (화면이 매 프레임 물어봐서 2초마다만 파일을 본다)</summary>
        public static bool CanMeasure
        {
            get
            {
                if (Time.unscaledTime - canCheckedAt > 2f || Time.unscaledTime < canCheckedAt)
                {
                    canCheckedAt = Time.unscaledTime;
                    canMeasure = File.Exists(PythonPath()) && File.Exists(ScriptPath);
                }
                return canMeasure;
            }
        }

        /// <summary>보정을 시작한다. 키(cm)가 이상하거나 이미 하는 중이거나 폰이 없으면 false (Message에 이유)</summary>
        public bool Begin(float heightInCm, float recordSeconds = 30f)
        {
            if (Busy) return false;
            if (heightInCm < 100f || heightInCm > 220f) { Fail("키는 100~220cm로 넣어 주세요"); return false; }
            if (view == null || view.Receiver == null) { Fail("폰 수신기가 꺼져 있어요"); return false; }
            if (view.Receiver.Replaying) { Fail("녹화 재생 중에는 할 수 없어요. 진짜 폰으로 바꿔 주세요"); return false; }
            if (view.Receiver.Recording) { Fail("다른 녹화가 진행 중이에요"); return false; }
            if (!CanMeasure) { Fail("계산 도구가 없어요: " + ToolRoot + " 에 .venv(파이썬)와 tools/calibrate.py가 필요해요"); return false; }
            heightCm = heightInCm;
            seconds = Mathf.Clamp(recordSeconds, 10f, 120f);
            PlayerPrefs.SetFloat(KeyHeight, heightCm);
            ErrorPx = -1f;
            SeenAllSeconds = 0f;
            for (int c = 0; c < MaxCams; c++) camCov[c] = 0;
            resultCams.Clear(); walkPath.Clear(); PathReady = false; pathJob = null; ResultFile = ""; LastCreated = "";
            State = Step.GetReady;
            stepEnd = Time.unscaledTime + getReadySec;
            Message = "촬영 구역 가운데에 서 주세요";
            return true;
        }

        /// <summary>하던 보정을 그만둔다 (녹화 중이면 그 녹화는 남는다)</summary>
        public void Cancel()
        {
            if (State == Step.Recording && view != null) { view.StopRecording(); view.recordLabel = savedLabel; }
            job = null;
            State = Step.Idle;
            Message = "";
        }

        void Fail(string why)
        {
            State = Step.Failed;
            Message = why;
            Debug.LogWarning("[위치 맞추기] " + why);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f7Key.wasPressedThisFrame) showOnScreen = !showOnScreen;
            UpdateCams();
            if (pathJob != null && pathJob.IsCompleted)
            {
                walkPath = pathJob.IsFaulted || pathJob.Result == null ? new List<Vector2>() : pathJob.Result;
                pathJob = null; PathReady = true;
            }

            if (State == Step.GetReady)
            {
                Remaining = stepEnd - Time.unscaledTime;
                if (Remaining > 0f) return;
                savedLabel = view.recordLabel;
                view.recordLabel = "보정용";
                if (!view.StartRecording()) { view.recordLabel = savedLabel; Fail("녹화를 시작하지 못했어요"); return; }
                State = Step.Recording;
                stepEnd = Time.unscaledTime + seconds;
                Message = "구역을 구석구석 걸으며 팔을 크게 움직여 주세요";
            }
            else if (State == Step.Recording)
            {
                Remaining = stepEnd - Time.unscaledTime;
                if (Remaining > 0f) return;
                var sum = view.StopRecording();
                view.recordLabel = savedLabel;
                if (sum == null || string.IsNullOrEmpty(sum.Path) || !File.Exists(sum.Path)) { Fail("녹화가 저장되지 않았어요"); return; }
                int cams = 0;
                foreach (int n in sum.Frames) if (n > 30) cams++;
                if (cams < 2) { Fail("폰이 2대 이상 붙어 있어야 해요 (지금 " + cams + "대)"); return; }
                tmrPath = sum.Path;
                StartCompute();
            }
            else if (State == Step.Computing)
            {
                Remaining = 0f;
                if (job == null) { Fail("계산이 멈췄어요"); return; }
                if (!job.IsCompleted)
                {
                    if (Time.realtimeSinceStartupAsDouble - jobStart > ComputeTimeoutSec) { job = null; Fail("계산이 너무 오래 걸려요 (3분 넘음)"); }
                    return;
                }
                var r = job.IsFaulted ? new Result { exit = -1, error = job.Exception != null ? job.Exception.GetBaseException().Message : "알 수 없는 오류" } : job.Result;
                job = null;
                Finish(r);
            }
        }

        void StartCompute()
        {
            string root = ToolRoot, python = PythonPath(), script = ScriptPath;
            if (!File.Exists(python) || !File.Exists(script))
            {
                Fail("계산 도구가 없어요: 저장소의 .venv(파이썬)와 tools/calibrate.py가 필요해요");
                return;
            }
            string args = "\"" + script + "\" \"" + tmrPath + "\" --height " + (heightCm / 100f).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            State = Step.Computing;
            Message = "카메라 위치를 계산하는 중…";
            jobStart = Time.realtimeSinceStartupAsDouble;
            job = Task.Run(() => Run(python, args, root));
        }

        static Result Run(string python, string args, string workDir)
        {
            var r = new Result();
            var info = new ProcessStartInfo(python, args)
            {
                WorkingDirectory = workDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            using (var p = Process.Start(info))
            {
                var err = p.StandardError.ReadToEndAsync();
                r.output = p.StandardOutput.ReadToEnd();
                r.error = err.Result;
                p.WaitForExit();
                r.exit = p.ExitCode;
            }
            return r;
        }

        void Finish(Result r)
        {
            string cameras = tmrPath.EndsWith(".tmr") ? tmrPath.Substring(0, tmrPath.Length - 4) + ".cameras.json" : tmrPath + ".cameras.json";
            if (r.exit != 0 || !File.Exists(cameras))
            {
                string why = LastLine(r.error.Length > 0 ? r.error : r.output);
                Debug.LogWarning("[위치 맞추기] 계산 실패 (exit " + r.exit + ")\n" + r.output + "\n" + r.error);
                Fail("계산에 실패했어요. 세 폰에 온몸이 보이게 하고 다시 해 주세요" + (why.Length > 0 ? " (" + why + ")" : ""));
                return;
            }
            var m = Regex.Match(r.output, @"다시 비춘 오차:\s*([0-9.]+)px");
            if (m.Success) ErrorPx = float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            Debug.Log("[위치 맞추기] 계산 끝\n" + r.output);

            if (mocap == null) mocap = GetComponent<PhoneMocap>();
            if (mocap != null)
            {
                mocap.camerasFile = cameras;
                // 껐다 켜면 새 파일을 읽고 떨림 줄이기·묶기 상태도 새로 시작한다 (좌표 원점이 바뀌므로). 수신기는 다른 컴포넌트라 폰 연결은 그대로
                bool was = mocap.enabled;
                mocap.enabled = false;
                mocap.enabled = was;
                if (mocap.target != null && mocap.target.character != null) mocap.target.character.Recenter();
            }
            // 위에서 본 그림: 계산된 폰 자리는 바로, 걸은 경로는 녹화를 다시 풀어야 해서 백그라운드로
            CalibrationView.ReadCameras(cameras, resultCams, out string created, out _);
            LastCreated = created; ResultFile = cameras;
            string tmr = tmrPath;
            PathReady = false;
            pathJob = Task.Run(() => CalibrationView.WalkPath(tmr, cameras));
            State = Step.Done;
            Message = ErrorPx >= 0f
                ? string.Format("위치 맞추기 완료 · 오차 {0:0.0}px{1}", ErrorPx, ErrorPx > 20f ? " (큼 — 다시 하는 걸 권해요)" : "")
                : "위치 맞추기 완료";
        }

        static string LastLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var lines = s.Trim().Split('\n');
            string last = lines[lines.Length - 1].Trim();
            return last.Length > 80 ? last.Substring(0, 80) + "…" : last;
        }

        void OnDisable()
        {
            if (State == Step.Recording && view != null) { view.StopRecording(); view.recordLabel = savedLabel; }
            if (Busy) { job = null; State = Step.Idle; Message = ""; }
        }

        // ───────────────────────── 임시 창 ─────────────────────────

        void OnGUI()
        {
            if (!showOnScreen) return;
            if (box == null)
            {
                box = new GUIStyle(GUI.skin.box);
                label = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
                big = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
                button = new GUIStyle(GUI.skin.button) { fontSize = 13 };
                field = new GUIStyle(GUI.skin.textField) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
            }

            // 걷는 사람이 멀리서도 보게: 진행 중에는 화면 가운데 위에 크게
            if (Busy)
            {
                float bw = Mathf.Min(Screen.width - 40f, 900f), bh = 130f;
                var r = new Rect((Screen.width - bw) * 0.5f, 24f, bw, bh);
                Fill(r, new Color(0f, 0f, 0f, 0.78f));
                string count = State == Step.Computing ? "" : "  " + Mathf.CeilToInt(Mathf.Max(0f, Remaining));
                GUI.Label(r, Message + count, big);
            }

            const float w = 300f, h = 96f;
            var panel = new Rect(12f, Screen.height - h - 12f, w, h);
            Fill(panel, new Color(0f, 0f, 0f, 0.72f));
            GUILayout.BeginArea(new Rect(panel.x + 10f, panel.y + 8f, w - 20f, h - 16f));
            GUILayout.Label("카메라 위치 맞추기 (F7 숨김)", label);
            if (Busy)
            {
                if (GUILayout.Button("그만두기", button, GUILayout.Height(26f))) Cancel();
            }
            else
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("키(cm)", label, GUILayout.Width(52f));
                heightText = GUILayout.TextField(heightText, 5, field, GUILayout.Width(60f), GUILayout.Height(24f));
                if (GUILayout.Button("시작 (" + seconds.ToString("0") + "초)", button, GUILayout.Height(24f)))
                {
                    if (float.TryParse(heightText.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cm)) Begin(cm, seconds);
                    else Fail("키를 숫자로 넣어 주세요 (예: 170)");
                }
                GUILayout.EndHorizontal();
                if (Message.Length > 0) GUILayout.Label(Message, label);
            }
            GUILayout.EndArea();
        }

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
