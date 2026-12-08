// 위치 맞추기 화면용 숫자(CalibrationView · CameraCalibrator) 자동 확인 (개발 도구, Unity 창 없이)
// 11/27 녹화(폰 4대)로: 보정 파일 → 위에서 본 폰 자리 · 보정 녹화 → 걸은 경로 · 춤 녹화 재생 → 폰마다 보임 · 화면 가로 자리 · 같이 본 시간
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.CalibViewCheck.Run -logFile data/results/calib_view_check.log
//   로그에서 "[위치 맞추기 확인]" 줄을 본다. 마지막 줄이 "통과"면 종료 코드 0, 아니면 1. 녹화가 없으면 건너뛰고 실패로 끝난다
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Touching.Sources;
using Touching.Triangulate;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class CalibViewCheck
    {
        const string KeyOn = "Touching.CalibViewCheck.On";
        const string Tag = "[위치 맞추기 확인] ";
        const string CalibTmr = "data/recordings/rec_20261127_013128_02_D_보정.tmr";
        const string CalibJson = "data/recordings/rec_20261127_013128_02_D_보정.cameras.json";
        const string DanceTmr = "data/recordings/rec_20261127_013714_08_D_dance.tmr";
        static readonly List<string> fails = new List<string>();
        static int total, step;
        static double t0;
        static CameraCalibrator cal;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Sandbox_B.unity");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) Start(); };
        }

        static string Repo(string rel) => Path.GetFullPath(Path.Combine(Application.dataPath, "../..", rel));

        static void Check(bool ok, string what)
        {
            total++;
            Debug.Log(Tag + (ok ? "OK   " : "실패 ") + what);
            if (!ok) fails.Add(what);
        }

        static void Start()
        {
            if (!File.Exists(Repo(CalibTmr)) || !File.Exists(Repo(CalibJson)) || !File.Exists(Repo(DanceTmr)))
            {
                Check(false, "11/27 녹화가 없음 (data/recordings/, git 제외) — 이 컴퓨터에서는 확인할 수 없어요");
                Finish(); return;
            }

            // 1) 보정 파일 → 위에서 본 폰 자리
            var cams = new List<CalibrationView.TopCam>();
            bool read = CalibrationView.ReadCameras(Repo(CalibJson), cams, out string created, out float err);
            Check(read && cams.Count == 4 && err > 0f && created.Length > 0, $"보정 파일 읽기: 폰 {cams.Count}대 · 오차 {err:0.0}px · 만든 때 {created}");
            bool facing = cams.Count > 0;
            foreach (var c in cams) facing &= Vector2.Dot(c.Forward, -c.Pos.normalized) > 0.5f && c.Height > 0.3f && c.Height < 2.5f;
            Check(facing, "폰마다 구역 가운데를 바라보고, 렌즈 높이가 사람 키 안쪽");
            var front = cams.Find(c => c.Cam == 1);
            Check(front.Cam == 1 && front.Pos.y > 1.5f && Mathf.Abs(front.Pos.x) < 0.3f, $"정면 폰(1번)은 +Z 쪽 가운데 ({front.Pos.x:0.00}, {front.Pos.y:0.00})m");

            // 2) 보정 녹화 → 걸은 경로
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var path = CalibrationView.WalkPath(Repo(CalibTmr), Repo(CalibJson));
            long ms = sw.ElapsedMilliseconds;
            Rect b = new Rect();
            if (path.Count > 0) { b = new Rect(path[0], Vector2.zero); foreach (var p in path) { b.xMin = Mathf.Min(b.xMin, p.x); b.xMax = Mathf.Max(b.xMax, p.x); b.yMin = Mathf.Min(b.yMin, p.y); b.yMax = Mathf.Max(b.yMax, p.y); } }
            Check(path.Count > 100 && path.Count <= 400, $"걸은 경로: {path.Count}점 ({ms}ms)");
            Check(path.Count > 0 && b.width > 0.8f && b.height > 0.8f && b.width < 5f && b.height < 5f && Mathf.Abs(b.center.x) < 1f && Mathf.Abs(b.center.y) < 1f,
                $"경로가 구역 가운데에서 사람이 걸을 만한 넓이 (가로 {b.width:0.00} · 세로 {b.height:0.00}m, 가운데 {b.center.x:0.00}, {b.center.y:0.00})");
            Check(CalibrationView.WalkPath(Repo(CalibTmr), "없는 파일.json").Count == 0 && CalibrationView.WalkPath("없는 녹화.tmr", Repo(CalibJson)).Count == 0, "파일이 없으면 빈 경로 (오류 없이)");

            // 3) 춤 녹화를 폰 대신 틀고 → 폰마다 보임 · 화면 가로 자리
            var go = new GameObject("위치 맞추기 확인");
            go.SetActive(false);
            var view = go.AddComponent<PhoneReceiverView>();
            view.replayFile = DanceTmr; view.replayLoop = true; view.showOnScreen = false;
            view.port = 9879;   // 진짜 폰 수신과 겹치지 않게
            cal = go.AddComponent<CameraCalibrator>();
            cal.showOnScreen = false;
            go.SetActive(true);
            t0 = EditorApplication.timeSinceStartup;
            step = 1;
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || step == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            if (t > 40) { Check(false, "시간 초과"); Finish(); return; }
            if (step == 1)
            {
                if (t < 3) return;
                int on = 0, sees = 0; bool xs = true; string row = "";
                for (int c = 1; c <= 4; c++)
                {
                    if (cal.CamConnected(c)) on++;
                    if (cal.CamSees(c)) { sees++; float x = cal.CamX(c); xs &= x >= 0f && x <= 1f; row += $" {c}번 x={x:0.00}"; }
                    else row += $" {c}번 안 보임";
                }
                Check(on == 4, $"녹화 재생: 폰 {on}/4대 연결로 보임");
                Check(sees >= 3 && xs, $"폰마다 사람이 보이고 화면 가로 자리가 0~1 ({sees}대:{row})");
                Check(cal.CamCoverage(1) == 0 && cal.SeenAllSeconds == 0f, "녹화 전에는 지나간 칸 · 같이 본 시간이 쌓이지 않음");
                // 녹화 중인 것처럼 바꿔서 쌓이는지만 본다 (녹화 재생 중에는 진짜 보정을 시작할 수 없다)
                var st = typeof(CameraCalibrator).GetProperty("State");
                st.SetValue(cal, CameraCalibrator.Step.Recording);
                typeof(CameraCalibrator).GetField("stepEnd", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(cal, Time.unscaledTime + 999f);
                step = 2; t0 = EditorApplication.timeSinceStartup; return;
            }
            if (step == 2)
            {
                if (t < 4) return;
                float seen = cal.SeenAllSeconds, cov = cal.Coverage;
                int bins = 0; for (int k = 0; k < CalibrationView.Bins; k++) if ((cal.CamCoverage(1) & (1 << k)) != 0) bins++;
                typeof(CameraCalibrator).GetProperty("State").SetValue(cal, CameraCalibrator.Step.Idle);
                Check(seen > 0.5f && seen <= 4.5f, $"녹화 중: 폰이 모두 같이 본 시간이 쌓임 ({seen:0.0}초 / 4초)");
                Check(cov > 0f && cov <= 1f && bins >= 1, $"녹화 중: 화면에 찍힌 곳이 쌓임 (평균 {cov * 100:0}%, 정면 폰 {bins}/{CalibrationView.Bins}칸)");
                Debug.Log(Tag + (fails.Count == 0 ? $"통과 ({total}개)" : "실패 " + fails.Count + "개: " + string.Join(" / ", fails)));
                Finish();
            }
        }

        static void Finish()
        {
            step = 0;
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(fails.Count == 0 && total > 0 ? 0 : 1);
        }
    }
}
