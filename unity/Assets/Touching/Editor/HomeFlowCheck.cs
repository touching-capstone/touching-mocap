// 전시 시작 화면 자동 확인 (12/17): 처음 = "오늘은 무엇을 할까요?" → 레슨 → 나가기 → 복습 → 나가기 → 다시 레슨. 한 앱에서 오가도 앞의 것이 남지 않는지.
//   가상 강사를 먼저 켜고: <Unity> -projectPath unity -executeMethod Touching.EditorTools.HomeFlowCheck.Run -lessons <폴더> -logFile <로그>
using System;
using System.IO;
using System.Linq;
using Touching.App.Lesson;
using Touching.App.Server;
using Touching.App.UI;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Touching.EditorTools
{
    public static class HomeFlowCheck
    {
        const string KeyOn = "Touching.HomeFlowCheck.On", Tag = "[시작 화면 확인] ";
        static double t0;
        static int step, fails, round;
        static EntryScreens entry;
        static LessonLiveKit link;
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
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-lessons");
            if (at >= 0) LessonRecord.RootOverride = args[at + 1];
            string cfg = Path.Combine(Application.temporaryCachePath, "exhibit_home.json");
            File.WriteAllText(cfg, "{\"enabled\": true, \"server\": \"http://127.0.0.1:8090\", \"start\": \"home\"}");
            ExhibitMode.ConfigOverride = cfg;
            Application.logMessageReceived += (m, s, k) => { if (k == LogType.Exception) { fails++; Debug.Log(Tag + "✕ " + m.Split('\n')[0]); } };
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) t0 = EditorApplication.timeSinceStartup; };
        }

        static VisualElement Root => entry.GetComponent<UIDocument>().rootVisualElement;
        static LessonRecord R => stage.Record;
        static void Press(Button b) { using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); } }
        static void Click(string n) => Press(Root.Q<Button>(n));
        static void Cue(int n) => Object.FindFirstObjectByType<ExhibitKeys>().Cue(n);
        static void Shot(string n) => ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/shots/" + n + ".png")));
        static void Check(string what, bool ok) { if (!ok) fails++; Debug.Log($"{Tag}{(ok ? "○" : "✕")} {what}"); }
        static void To(int s) { step = s; t0 = EditorApplication.timeSinceStartup; }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || t0 == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            if (entry == null) entry = Object.FindFirstObjectByType<EntryScreens>();
            if (link == null) link = Object.FindFirstObjectByType<LessonLiveKit>();
            if (stage == null) stage = Object.FindFirstObjectByType<LessonStage>();
            if (entry == null || link == null) { if (t > 20) { fails++; Finish(); } return; }
            switch (step)
            {
                case 0: if (t < 4) return; Check($"처음 화면 = 고르기 ({entry.Current}) · 뒤로 단추 없음", entry.Current == "home" && Root.Q("back").resolvedStyle.display == DisplayStyle.None); Shot("home_1_first"); To(1); break;
                // 레슨
                case 1: if (t < .7) return; Click("home-next"); To(2); break;
                case 2: if (t < .7) return; Check($"레슨 {round + 1}: 방 코드 ({entry.Current}) · 빈 칸", entry.Current == "code" && Root.Q<TextField>("room-code").value == ""); Click("back"); To(3); break;
                case 3: if (t < .7) return; Check("방 코드에서 뒤로 = 고르기", entry.Current == "home"); Click("home-next"); To(4); break;
                case 4: if (t < .5) return; Root.Q<TextField>("room-code").value = "121718"; Click("code-next"); To(5); break;
                case 5: if (t < 1.5) return; Check($"카메라 연결 ({entry.Current})", entry.Current == "connect"); Click("skip-phones"); To(6); break;
                case 6: if (t < 1.5) return; Click("enter-lesson"); To(7); break;
                case 7: if (!link.IsConnected || link.PoseRecv == 0) { if (t > 20) { Check("방에 들어감", false); Finish(); } return; }
                    if (t < 3) return; Check($"레슨 {round + 1}: 강사 = 실시간 · 연습실 아님", !stage.InPractice && !stage.peerAvatar.IsRecorded && !R.IsViewing && stage.peerAvatar.IsConnected);
                    Check($"캐릭터 나 {stage.CharacterIndex} · 강사 {stage.PeerCharacterIndex}", stage.CharacterIndex == 1 && stage.PeerCharacterIndex == 1); Shot("home_2_lesson" + round);
                    if (round > 0) { Click("leave"); To(30); } else { Cue(2); To(8); } break;
                case 8: if (R.Checkpoints.Count == 0 || R.IsMarking) { if (t > 45) { Check("강사 녹화", false); Finish(); } return; } if (t < 2) return; To(9); break;
                case 9: if (t < 2) return; Cue(3); To(10); break;
                case 10: if (t < 5) return; Check("레슨 1: 체크포인트 따라 추기", R.IsViewing && R.Playing); Click("leave"); To(11); break;   // 따라 추는 도중에 나간다
                case 11: if (t < 2) return; Check($"나가면 고르기 ({entry.Current}) · 방 끊김 · 체크포인트 닫힘", entry.Current == "home" && !link.IsInRoom && !R.IsViewing); Shot("home_3_after"); Click("home-review"); To(12); break;
                // 복습
                case 12: if (t < 1) return; var cards = Root.Q("review-list").Query<Button>(className: "tile").ToList(); Check($"복습 목록 ({entry.Current}) · 카드 {cards.Count}장", entry.Current == "review" && cards.Count == 1 && Root.Q("back").resolvedStyle.display == DisplayStyle.Flex);
                    if (cards.Count == 0) { Finish(); return; } Press(cards[0]); To(13); break;
                case 13: if (t < 1.5) return; Check($"카드 → 카메라 연결 ({entry.Current})", entry.Current == "connect"); Click("skip-phones"); To(14); break;
                case 14: if (t < 1.5) return; Click("enter-lesson"); To(15); break;
                case 15: if (t < 2) return; Check("복습: 강사 = 녹화 · 다듬은 동작", stage.InPractice && stage.peerAvatar.IsRecorded && !stage.myAvatar.IsRecorded && LessonRecord.IsRefined(R.Folder)); R.Play(1f); To(16); break;
                case 16: if (t < 5) return; Check($"복습: 춤 재생 {R.Position:0.0}초 · 강사 프로그램이 끼어들지 않음", R.Playing && R.Position > 2 && !link.IsInRoom); Shot("home_4_practice"); Click("back"); To(17); break;
                case 17: if (t < 1.5) return; Check($"나가면 복습 목록 ({entry.Current})", entry.Current == "review" && !stage.InPractice); Click("back"); To(18); break;
                case 18: if (t < 1) return; Check($"목록에서 뒤로 = 고르기 ({entry.Current})", entry.Current == "home"); round++; To(1); break;
                case 30: if (t < 2) return; Check($"다시 나가면 고르기 ({entry.Current})", entry.Current == "home" && !link.IsInRoom); Finish(); break;
            }
        }

        static void Finish()
        {
            Debug.Log(Tag + (fails == 0 ? "통과" : $"실패 {fails}개"));
            EditorApplication.update -= Tick; SessionState.SetBool(KeyOn, false); EditorApplication.Exit(fails == 0 ? 0 : 1);
        }
    }
}
