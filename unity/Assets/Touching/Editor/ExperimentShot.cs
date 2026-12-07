// 실험 녹화 화면 찍어 보기 (개발 도구): 화면 글씨(IMGUI)는 창 없는 실행에서 안 찍혀서, Unity를 창 있게 켜서 Game 화면을 찍는다
// 폰 없이: 처음 화면 → 보정 녹화 중(5초) → 보정을 멈춘 뒤(진행판 ✓, 다음 칸 ▶) 3장
// 녹화는 data/shots/exp_rec/ 에 한다 (data/recordings 진행판을 더럽히지 않게)
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서. -batchmode를 붙이지 않는다)
//   <Unity> -projectPath unity -executeMethod Touching.EditorTools.ExperimentShot.Run -logFile data/shots/exp.log
// 결과: data/shots/exp_01_start.png · exp_02_recording.png · exp_03_next.png
using System.IO;
using Touching.Sources;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class ExperimentShot
    {
        const string KeyOn = "Touching.ExperimentShot.On";
        static double t0;
        static int step;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Sandbox_B.unity");
            EditorApplication.ExecuteMenuItem("Touching/엔진/실험 녹화 화면 (Play 시작)");
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) t0 = EditorApplication.timeSinceStartup; };
        }

        static string Dir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "data", "shots"));

        static void Shot(string name)
        {
            Directory.CreateDirectory(Dir);
            ScreenCapture.CaptureScreenshot(Path.Combine(Dir, name + ".png"));
            Debug.Log("[실험 화면 찍기] " + name);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || t0 == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            var view = Object.FindFirstObjectByType<PhoneReceiverView>();
            var screen = Object.FindFirstObjectByType<ExperimentScreen>();
            if (t > 60) { Debug.LogError("[실험 화면 찍기] 시간 초과"); Finish(); return; }
            switch (step)
            {
                case 0:
                    if (t < 3 || screen == null || view == null) return;
                    var tmp = Path.Combine(Dir, "exp_rec");
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                    Directory.CreateDirectory(tmp);
                    view.recordFolder = tmp;
                    step++; break;
                case 1: if (t < 5) return; Shot("exp_01_start"); step++; break;
                case 2:
                    if (t < 7) return;
                    view.recordLabel = "EV_보정"; view.StartRecording();
                    step++; break;
                case 3: if (t < 12) return; Shot("exp_02_recording"); step++; break;
                case 4: if (t < 14) return; view.StopRecording(); step++; break;
                case 5: if (t < 18) return; Shot("exp_03_next"); step++; break;
                case 6: if (t < 20) return; Finish(); break;
            }
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(0);
        }
    }
}
