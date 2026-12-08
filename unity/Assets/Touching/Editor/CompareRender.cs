// 카메라 수 비교 영상의 캐릭터 그림 뽑기 (개발 도구, Unity 창 없이): 1대 · 2대 · 3대 캐릭터를 1/30초마다 PNG로 + 뼈 위치(칸 비율)를 jsonl로
// 창 없는 실행에서는 화면 글씨(IMGUI)가 안 찍혀서, 글씨 · 스켈레톤 효과 · 사람 영상 칸은 파이썬(tools/compare_video.py --unity)이 붙인다.
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.CompareRender.Run -compare data/results/compare/A_dance -logFile data/results/unity_render.log
//   -compare  tools/compare_video.py <회차> <동작> --export 가 만든 폴더 (안 주면 가장 최근)
//   -seconds  앞에서부터 이 길이만 (기본 전체)
// 결과: data/results/unity_<회차>_<동작>/k1_00000.png … (칸 1~3) + bones.jsonl → .venv/bin/python tools/compare_video.py --unity data/results/unity_<회차>_<동작>
// 주의: -quit, -nographics를 붙이지 않는다 (그림을 그려야 하고, 끝나면 스스로 꺼진다)
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class CompareRender
    {
        const string KeyOn = "Touching.CompareRender.On", KeyDir = "Touching.CompareRender.Dir", KeySec = "Touching.CompareRender.Sec";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        const int Fps = 30;
        static int W = 467, H = 760;                 // 칸 그림 크기. 4대(5칸)면 더 좁고 길게
        const double TimeoutSec = 1800;

        static Touching.View.CompareScreen screen;
        static Texture2D tex;
        static StreamWriter bones;
        static string outDir;
        static int frame = -1, total, waitFrame;
        static double startedAt;
        static bool sized;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            SessionState.SetString(KeyDir, Arg("-compare", ""));
            SessionState.SetFloat(KeySec, float.Parse(Arg("-seconds", "0"), CultureInfo.InvariantCulture));
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Sandbox_B.unity");
            EditorApplication.EnterPlaymode();
        }

        static string Arg(string name, string fallback)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return fallback;
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            startedAt = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) Spawn(); };
        }

        static void Spawn()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            if (prefab == null) { Debug.LogError("[CompareRender] 무대 프리팹이 없음"); Finish(1); return; }
            screen = new GameObject("비교 재생 (CompareRender)").AddComponent<Touching.View.CompareScreen>();
            screen.manual = true;
            screen.folder = SessionState.GetString(KeyDir, "");
            for (int k = 1; k <= Touching.View.CompareScreen.MaxTracks; k++)
            {
                var go = UnityEngine.Object.Instantiate(prefab, new Vector3(200f + k * 40f, 0f, 0f), Quaternion.identity);
                go.name = $"LessonStage (비교 {k}대)";
                screen.stages[k] = go.GetComponent<Touching.View.LessonStage>();
            }
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup - startedAt > TimeoutSec) { Debug.LogError("[CompareRender] 시간 초과"); Finish(2); return; }
            if (!EditorApplication.isPlaying || screen == null || !screen.IsLoaded) return;
            if (Time.frameCount < 10) return;                                  // 무대 · 캐릭터가 자리를 잡을 때까지
            if (!sized)
            {
                if (screen.Count >= 4) { W = 470; H = 914; }
                for (int k = 1; k <= screen.Count; k++) if (screen.stages[k] != null) screen.stages[k].Resize(W, H);
                outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "data", "results", $"unity_{screen.MetaRound}_{screen.MetaMotion}"));
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);
                bones = new StreamWriter(Path.Combine(outDir, "bones.jsonl"), false, new UTF8Encoding(false));
                float sec = SessionState.GetFloat(KeySec, 0f);
                total = Mathf.FloorToInt((sec > 0 ? Mathf.Min(sec, screen.Duration) : screen.Duration) * Fps);
                tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                sized = true;
                Debug.Log($"[CompareRender] {screen.Folder} → {outDir} · {total}장");
                screen.SetTime(0f);
                frame = 0; waitFrame = Time.frameCount + 2;
                return;
            }
            if (Time.frameCount < waitFrame) return;                           // 넣은 자세가 캐릭터 뼈에 들어갈 때까지 (RemoteAvatar Update → 리타게터 LateUpdate)
            Capture(frame);
            frame++;
            if (frame >= total) { Finish(0); return; }
            screen.SetTime(frame / (float)Fps);
            waitFrame = Time.frameCount + 2;
        }

        static void Capture(int i)
        {
            var sb = new StringBuilder();
            sb.Append("{\"i\":").Append(i).Append(",\"t\":").Append((i / (float)Fps).ToString("0.000", CultureInfo.InvariantCulture));
            int N = screen.Count;
            for (int k = 1; k <= N; k++)
            {
                var st = screen.stages[k];
                if (st == null || st.viewCamera == null || !screen.HasTrack(k)) continue;
                var cam = st.viewCamera;
                var old = cam.targetTexture;
                var rt = st.Texture;
                cam.targetTexture = rt;
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                RenderTexture.active = prev;
                cam.targetTexture = old;
                File.WriteAllBytes(Path.Combine(outDir, $"k{k}_{i:00000}.png"), tex.EncodeToPNG());
                AppendSticks(sb, "s" + k, screen.ProjectSticks(k, k));
                if (k != N) AppendSticks(sb, "g" + k, screen.ProjectSticks(k, N));
                if (k >= 2 && k < N) AppendMarks(sb, "m" + k, screen.ProjectMarks(k));
            }
            sb.Append('}');
            bones.WriteLine(sb.ToString());
            if (i % 150 == 0) Debug.Log($"[CompareRender] {i}/{total}");
        }

        static void AppendMarks(StringBuilder sb, string key, System.Collections.Generic.List<Vector3> list)
        {
            sb.Append(",\"").Append(key).Append("\":[");
            for (int j = 0; j < list.Count; j++)
            {
                if (j > 0) sb.Append(',');
                sb.Append('[').Append(F(list[j].x)).Append(',').Append(F(list[j].y)).Append(',').Append((int)list[j].z).Append(']');
            }
            sb.Append(']');
        }

        static void AppendSticks(StringBuilder sb, string key, System.Collections.Generic.List<Vector4> list)
        {
            sb.Append(",\"").Append(key).Append("\":[");
            if (list != null)
                for (int j = 0; j < list.Count; j++)
                {
                    if (j > 0) sb.Append(',');
                    var v = list[j];
                    sb.Append('[').Append(F(v.x)).Append(',').Append(F(v.y)).Append(',').Append(F(v.z)).Append(',').Append(F(v.w)).Append(']');
                }
            sb.Append(']');
        }

        static string F(float v) => v.ToString("0.0000", CultureInfo.InvariantCulture);

        static void Finish(int code)
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            bones?.Dispose();
            Debug.Log($"[CompareRender] 끝 ({frame}장) → {outDir}");
            EditorApplication.Exit(code);
        }
    }
}
