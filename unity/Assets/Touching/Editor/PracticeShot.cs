// 복습 흐름 자동 확인 (12/17): 수업 카드를 누르면 카메라 연결 → 측정 → 미리보기 → 강사 녹화 + 실시간 나. 수업 자리는 -lessons로 준다
//   <Unity> -projectPath unity -executeMethod Touching.EditorTools.PracticeShot.Run -lessons <폴더> -logFile <로그>  (창을 띄운다) → "[복습 확인]" 줄 · data/shots/prac_*.png
using System.IO;
using Touching.App.UI;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.EditorTools
{
    public static class PracticeShot
    {
        const string KeyOn = "Touching.PracticeShot.On", Tag = "[복습 확인] ";
        static double t0;
        static int step, fails;
        static EntryScreens entry;
        static LessonStage stage;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Desktop.unity");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            CamVideoShot.NoWebcam();
            var args = System.Environment.GetCommandLineArgs();   // -lessons <수업 폴더들이 있는 곳>
            int at = System.Array.IndexOf(args, "-lessons");
            if (at >= 0) LessonRecord.RootOverride = args[at + 1];
            string cfg = Path.Combine(Application.temporaryCachePath, "exhibit_review.json");
            File.WriteAllText(cfg, "{\"enabled\": true, \"start\": \"review\"}");
            Touching.App.Server.ExhibitMode.ConfigOverride = cfg;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) t0 = EditorApplication.timeSinceStartup; };
        }

        static VisualElement Root => entry.GetComponent<UIDocument>().rootVisualElement;
        static void Press(VisualElement b) { using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); } }
        static void Check(string what, bool ok) { if (!ok) fails++; Debug.Log($"{Tag}{(ok ? "○" : "✕")} {what}"); }
        static void Shot(string n) => ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/shots/" + n + ".png")));
        static void Next() { step++; t0 = EditorApplication.timeSinceStartup; }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || t0 == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            if (entry == null) entry = Object.FindFirstObjectByType<EntryScreens>();
            if (stage == null) stage = Object.FindFirstObjectByType<LessonStage>();
            if (entry == null) { if (t > 20) Finish(1); return; }
            switch (step)
            {
                case 0: if (t < 4) return; Check("처음 화면 = 복습 목록 (" + entry.Current + ")", entry.Current == "review"); Shot("prac_1_list"); Next(); break;
                case 1: if (t < .6) return; var cards = Root.Q("review-list").Query<Button>(className: "tile").ToList();
                    Check($"수업 카드 {cards.Count}개", cards.Count == 1); if (cards.Count > 0) Press(cards[0]); Next(); break;
                case 2: if (t < 1) return; Check("카드 → 카메라 연결 (" + entry.Current + ")", entry.Current == "connect"); entry.ShowScreen("calib"); Next(); break;
                case 3: if (t < 2) return; Shot("prac_2_calib"); Next(); break;
                case 4: if (t < .6) return; entry.ShowScreen("connect"); Press(Root.Q<Button>("skip-phones")); Next(); break;
                case 5: if (t < 1.5) return; Check("미리보기 (" + entry.Current + ")", entry.Current == "preview"); Shot("prac_3_preview"); Next(); break;
                case 6: if (t < .6) return; Press(Root.Q<Button>("enter-lesson")); Next(); break;
                case 7: if (t < 1.5) return; if (stage == null) stage = Object.FindFirstObjectByType<LessonStage>();
                    Check("강사 = 녹화 · 나 = 실시간", stage.InPractice && stage.peerAvatar.IsRecorded && !stage.myAvatar.IsRecorded);
                    Check($"캐릭터 나 {stage.CharacterIndex} · 강사 {stage.PeerCharacterIndex} (1 = 여자)", stage.CharacterIndex == 1 && stage.PeerCharacterIndex == 1);
                    Check("다듬은 수업", LessonRecord.IsRefined(stage.Record.Folder));
                    Debug.Log(Tag + "나 = 폰 녹화 " + stage.UseReplay()); stage.Record.Play(1f); Next(); break;
                case 8: if (t < 9) return; Check($"강사 춤 재생 {stage.Record.Position:0.0}초", stage.Record.Playing && stage.Record.Position > 5); Check("여전히 나 = 실시간", !stage.myAvatar.IsRecorded && stage.peerAvatar.IsRecorded); Shot("prac_4_dance"); Next(); break;
                case 9: if (t < .6) return; Press(Root.Q<Button>("back")); Next(); break;
                case 10: if (t < 1.5) return; Check("나가면 복습 목록 (" + entry.Current + ")", entry.Current == "review" && !stage.InPractice); Finish(fails); break;
            }
        }

        static void Finish(int bad)
        {
            Debug.Log(Tag + (bad == 0 ? "통과" : "실패"));
            EditorApplication.update -= Tick; SessionState.SetBool(KeyOn, false); EditorApplication.Exit(bad == 0 ? 0 : 1);
        }
    }
}
