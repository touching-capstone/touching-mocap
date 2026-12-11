// 화면 찍어 보기 (개발 도구): Unity를 창 없이 켜서 Play → 몇 초 뒤 화면을 PNG로 저장 → 끈다.
// 사람이 Play를 눌러 스크린샷을 보내지 않아도, 폰 없이 볼 수 있는 화면(3D 무대, 영상 춤 등)을 먼저 확인하려고 만든다.
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.PlayShot.Run \
//       -shotScene Sandbox_B -shotAction stage-dance -shotAt 1,4 -logFile data/shots/unity.log
//   -shotScene   Assets/Touching/Scenes/ 아래 씬 이름 (기본 Sandbox_B). 씬은 저장하지 않는다
//   -shotAction  none | stage (3D 무대) | stage-dance (3D 무대 + 영상 춤) | dance (영상 춤만)
//                | e2e-replay (끝까지 연결 시험 + 폰 3대 녹화 재생 + 2칸, Sandbox_C에서)
//   -shotAt      Play 시작 뒤 찍을 시각(초), 쉼표로 여러 개 (기본 2)
//   -shotView    (3D 무대) side = 나란히 · mine = 내 동작만 · 없으면 겹쳐      -shotRole teacher = 강사 색      -shotSource replay = 영상 춤 대신 녹화 재생 (-shotReplayFile <녹화> 로 파일 지정)
//   -shotClose   (3D 무대) 관절 번호를 쉼표로 (예: 7,10 = 양 손목) → 그 관절을 가까이서 한 장씩 더 찍는다      -shotCloseWho peer = 상대 캐릭터 (가짜 동작은 상대에게 들어간다)
//   -shotCharacter (3D 무대) 캐릭터 번호 (0 = Human_Men · 1 = Human_Women)
//   -shotPoint   (3D 무대) 가리킬 관절 번호(Joints17, 예: 7 = 왼손목)      -shotPointWho peer = 상대 캐릭터의 관절
// 결과: data/shots/<action>_<초>s_*.png (git 제외), Play 중 에러는 data/shots/errors.txt
// 주의: -quit, -nographics를 붙이지 않는다 (그림을 그려야 하고, 끝나면 스스로 꺼진다). 창이 없어서 OnGUI 글씨·단추는 안 찍힌다 — 카메라 그림만.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class PlayShot
    {
        const string KeyOn = "Touching.PlayShot.On", KeyAction = "Touching.PlayShot.Action", KeyAt = "Touching.PlayShot.At";
        const double TimeoutSec = 90;
        static readonly Color Back = new Color(0.07f, 0.08f, 0.11f, 1f);   // 투명한 칸을 이 색 위에 얹어 저장한다

        static string action = "none";
        static readonly List<float> times = new List<float>();
        static readonly List<string> errors = new List<string>();
        static int next;
        static bool started, e2eStarted, stageStarted;
        static double startedAt;

        public static void Run()
        {
            string scene = Arg("-shotScene", "Sandbox_B");
            SessionState.SetString(KeyAction, Arg("-shotAction", "none"));
            SessionState.SetString(KeyAt, Arg("-shotAt", "2"));
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/" + scene + ".unity");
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
            action = SessionState.GetString(KeyAction, "none");
            times.Clear();
            foreach (var s in SessionState.GetString(KeyAt, "2").Split(','))
                if (float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float t)) times.Add(t);
            times.Sort();
            startedAt = EditorApplication.timeSinceStartup;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += Tick;
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors.Add(type + ": " + message + "\n" + stack);
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup - startedAt > TimeoutSec) { Finish(2, "시간 초과"); return; }
            if (!EditorApplication.isPlaying) return;
            if (!started)
            {
                started = true;
                if (action == "stage" || action == "stage-dance" || action == "practice") RemoteAvatarBuilder.PlayLessonStage();
                else if (action == "dance") RemoteAvatarBuilder.PlayDanceClip();
                else if (action == "e2e-replay") RemoteAvatarBuilder.AddEndToEndTest();
                return;
            }
            if (action == "e2e-replay" && !e2eStarted && Time.timeSinceLevelLoad > 0.5f)
            {
                e2eStarted = true;
                var test = UnityEngine.Object.FindFirstObjectByType<Touching.View.EndToEndTest>();
                if (test != null) { test.UseReplay(); test.ToggleSplit(); }
            }
            if (action == "e2e-replay" && e2eStarted && next < times.Count && Time.timeSinceLevelLoad >= times[next])
            {
                var test = UnityEngine.Object.FindFirstObjectByType<Touching.View.EndToEndTest>();
                var mocap = UnityEngine.Object.FindFirstObjectByType<Touching.Triangulate.PhoneMocap>();
                Debug.Log("[PlayShot] 끝까지 연결: " + (test != null ? test.source : "없음") + " | " + (mocap != null
                    ? mocap.status + " · 카메라 " + mocap.cameras + "대 · 몸 점 " + mocap.bodyPoints + " · 오차 " + mocap.errorPx.ToString("0.0") + "px · " + mocap.fps.ToString("0") + "fps"
                    : "PhoneMocap 없음"));
            }
            var stage = UnityEngine.Object.FindFirstObjectByType<Touching.View.LessonStage>();
            if (stage != null && action == "stage-dance" && !stageStarted && Time.timeSinceLevelLoad > 0.3f)
            {
                stageStarted = true;
                stage.Resize(1100, 1000);   // 창이 없어 화면 크기가 엉뚱하다 → 실제 칸과 비슷한 크기로
                stage.UseDance();
                if (int.TryParse(Arg("-shotCharacter", ""), out int ci)) Debug.Log("[PlayShot] 캐릭터 " + ci + " → " + stage.SetCharacter(ci) + " (" + stage.characters.Length + "개, " + stage.CharacterName + ")");   // 0 = 남자 · 1 = 여자
                string v = Arg("-shotView", "");
                if (v == "side") stage.SetView(Touching.View.LessonStage.View.SideBySide);
                else if (v == "mine") stage.SetView(Touching.View.LessonStage.View.MineOnly);
                if (Arg("-shotRole", "") == "teacher") stage.SetRole(true);
                if (int.TryParse(Arg("-shotPoint", ""), out int pj)) stage.Point(Arg("-shotPointWho", "") == "peer", pj);
                if (Arg("-shotSource", "") == "replay")
                {
                    string rf = Arg("-shotReplayFile", "");
                    bool ok = stage.UseReplay(rf.Length > 0 ? rf : null);
                    Debug.Log("[PlayShot] 무대 녹화 재생: " + ok + " · 보정 " + (stage.Mocap != null ? stage.Mocap.LoadedCameras : "-"));
                }
            }
            // 나만의 연습실: -shotFolder <수업 폴더> 의 강사 녹화 + 영상 춤(내 실시간 대신)
            if (stage != null && action == "practice" && !stageStarted && Time.timeSinceLevelLoad > 0.3f)
            {
                stageStarted = true;
                stage.Resize(1100, 1000);
                stage.UseDance();
                bool ok = stage.StartPractice(Path.GetFullPath(Path.Combine(Application.dataPath, "../..", Arg("-shotFolder", ""))));
                if (ok) stage.Record.Play(1f);
                Debug.Log("[PlayShot] 연습실: " + ok + " · 체크포인트 " + stage.Record.Checkpoints.Count + "개 · " + stage.status);
            }
            if (next >= times.Count) { Finish(errors.Count > 0 ? 1 : 0, "끝"); return; }
            if (Time.timeSinceLevelLoad < times[next]) return;
            try { Shoot(stage, times[next]); }
            catch (Exception e) { errors.Add("찍기 실패: " + e); }
            next++;
        }

        static void Shoot(Touching.View.LessonStage stage, float t)
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/shots"));
            Directory.CreateDirectory(dir);
            string head = Path.Combine(dir, string.Format(CultureInfo.InvariantCulture, "{0}_{1:0.#}s", action, t));
            if (stage != null)
            {
                // 보기 3가지를 차례로 찍는다 (자리 옮김은 다음 자세가 들어올 때 반영되므로 바로 찍는 것은 지금 보기만 정확하다 → 보기 이름을 파일에 적는다)
                Save(stage.viewCamera, stage.Texture, head + "_" + stage.view + ".png");
                // 가까이 찍기: 관절 앞 0.7m로 카메라를 옮겨 한 장씩 (손처럼 작은 것 확인용). 찍은 뒤 카메라는 제자리로
                foreach (var part in Arg("-shotClose", "").Split(','))
                {
                    if (!int.TryParse(part.Trim(), out int cj) || !stage.JointPosition(Arg("-shotCloseWho", "") == "peer", cj, out Vector3 at)) continue;
                    var ct = stage.viewCamera.transform;
                    Vector3 oldPos = ct.position;
                    float oldFov = stage.viewCamera.fieldOfView;
                    ct.position = at - ct.forward * 0.7f;
                    stage.viewCamera.fieldOfView = 35f;
                    Save(stage.viewCamera, stage.Texture, head + "_close" + cj + ".png");
                    ct.position = oldPos;
                    stage.viewCamera.fieldOfView = oldFov;
                }
            }
            var main = Camera.main;
            if (main != null)
            {
                var rt = RenderTexture.GetTemporary(1280, 720, 24, RenderTextureFormat.ARGB32);
                var old = main.targetTexture;
                main.targetTexture = rt;
                Save(main, rt, head + "_main.png");
                main.targetTexture = old;
                RenderTexture.ReleaseTemporary(rt);
            }
            Debug.Log("[PlayShot] 저장: " + head + "_*.png");
        }

        static void Save(Camera cam, RenderTexture rt, string path)
        {
            if (cam == null || rt == null) return;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = prev;
            var px = tex.GetPixels32();
            Color32 b = Back;
            for (int i = 0; i < px.Length; i++)
            {
                int a = px[i].a;
                px[i] = new Color32((byte)((px[i].r * a + b.r * (255 - a)) / 255), (byte)((px[i].g * a + b.g * (255 - a)) / 255),
                    (byte)((px[i].b * a + b.b * (255 - a)) / 255), 255);
            }
            tex.SetPixels32(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        static void Finish(int code, string why)
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            try
            {
                string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/shots"));
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "errors.txt"), errors.Count == 0 ? "" : string.Join("\n----\n", errors));
            }
            catch (Exception) { }
            Debug.Log("[PlayShot] " + why + " · 에러 " + errors.Count + "개");
            EditorApplication.Exit(code);
        }
    }
}
