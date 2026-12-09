// 시나리오 리허설 화면 찍어 보기 (12/9): Sandbox_B Play → 리허설(View/ScenarioRehearsal)을 키 대신 함수로 한 바퀴 돌리며 찍는다.
// 화면 글씨(IMGUI)는 창 없는 실행에서 안 찍혀서 창을 띄운다 (-batchmode를 붙이지 않는다). 가짜 동작 2개.
//   <Unity> -projectPath unity -executeMethod Touching.EditorTools.RehearsalShot.Run -logFile data/shots/rehearsal.log
// 결과: data/shots/reh_01_start … reh_10_solo_play.png
using System.IO;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class RehearsalShot
    {
        const string KeyOn = "Touching.RehearsalShot.On";
        static double t0;
        static int step;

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
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) t0 = EditorApplication.timeSinceStartup; };
        }

        static string Dir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "data", "shots"));

        static void Shot(string name, ScenarioRehearsal r)
        {
            Directory.CreateDirectory(Dir);
            ScreenCapture.CaptureScreenshot(Path.Combine(Dir, name + ".png"));
            Debug.Log($"[리허설 찍기] {name} · 강사: {r.Teacher.LessonLine} · 수강생: {r.Student.LessonLine}");
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || t0 == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            var r = Object.FindFirstObjectByType<ScenarioRehearsal>();
            if (t > 70) { Debug.LogError("[리허설 찍기] 시간 초과 (단계 " + step + ")"); Finish(); return; }
            if (r == null || r.Teacher == null) return;
            switch (step)
            {
                case 0: if (t < 3) return; Shot("reh_01_start", r); r.MainButton(); step++; break;            // Space → 3·2·1
                case 1: if (t < 4.2) return; Shot("reh_02_countdown", r); step++; break;
                case 2: if (t < 11) return; r.MainButton(); step++; break;                                  // Space → 녹화 끝 (약 5초)
                case 3: if (t < 11.6) return; Shot("reh_03_checkpoint", r); r.OpenCheckpoint(); step++; break; // T → 따라 추기
                case 4: if (t < 14.5) return; Shot("reh_04_follow", r); r.MainButton(); step++; break;        // Space → 동시 멈춤
                case 5: if (t < 15.3) return; Shot("reh_05_pause", r); r.SetAngle(2); step++; break;          // B → 뒤
                case 6: if (t < 16) return; Shot("reh_06_back", r); r.SetAngle(0); r.MainButton(); step++; break;
                case 7: if (!r.Teacher.Record.AttemptDone) return; step++; break;
                case 8: Shot("reh_07_attempt1_done", r); r.MainButton(); step++; t0 = EditorApplication.timeSinceStartup - 30; break;   // Space → 시도 2
                case 9: if (t < 33) return; Shot("reh_08_attempt2", r); step++; break;
                case 10: if (!r.Teacher.Record.AttemptDone) return; r.ToggleSolo(); step++; t0 = EditorApplication.timeSinceStartup - 50; break;   // F10 → 혼자 연습
                case 11: if (t < 51) return; Shot("reh_09_solo", r); r.MainButton(); step++; break;
                case 12: if (t < 54) return; Shot("reh_10_solo_play", r); step++; break;
                case 13: if (t < 55) return; Finish(); break;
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
