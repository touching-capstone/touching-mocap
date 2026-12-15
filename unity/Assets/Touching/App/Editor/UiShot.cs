// 노트북 앱 화면 찍어 보기 (개발 도구): Unity를 창 없이 켜서 Desktop 장면을 Play → 연결 · 미리보기 · 레슨 룸 화면을 차례로 PNG로 저장 → 끈다.
// B의 PlayShot은 카메라 그림만 찍어서 UI Toolkit 화면(단추·글씨)이 안 나온다. 이건 UI를 그림(RenderTexture)에 그리게 해서 찍는다.
// 디자인(Figma 1440×900)과 나란히 놓고 비교하려고 같은 크기로 찍는다.
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.App.Editor.UiShot.Run -logFile data/shots/ui.log
//   -uiScene  씬 이름 (기본 Desktop)
//   -uiOnly practice  나만의 연습실 흐름만 (data/lessons에 기록이 있어야 한다) → ui_p1~p6
// 결과 (git 제외, data/shots/): ui_01_login · 02_home · 03_code · 04_connect · 05_check · 06~08_calib(준비 · 측정 · 결과) · 09_preview
//        · 10_lesson · 11_lesson_menu · 12_lesson_chat · 13_take_side · 14_take_overlay · 15_parts · 16_signup (12/10 Figma "시나리오 버전 ui" 기준)
// 화면 넘기기는 EntryScreens.ShowScreen (위 메뉴를 누르는 것과 같다). 역할은 EntryScreens.SetRole로 모양만 바꾼다. 방에는 들어가지 않는다.
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.Editor
{
    public static class UiShot
    {
        const string KeyOn = "Touching.UiShot.On";
        const int W = 1440, H = 900;
        const double TimeoutSec = 150;

        static int step;
        static float stepAt;
        static double startedAt;
        static RenderTexture rt;
        static PanelSettings panel;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/" + Arg("-uiScene", "Desktop") + ".unity");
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
        }

        static VisualElement Root()
        {
            foreach (var doc in UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                if (doc.rootVisualElement != null && doc.rootVisualElement.Q("screen-login") != null) return doc.rootVisualElement;
            return null;
        }

        static void Click(string name)
        {
            var b = Root()?.Q<Button>(name);
            if (b == null) { Debug.LogWarning("[UiShot] 단추 없음: " + name); return; }
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
        }

        // 단추가 아닌 칸을 누르기 (ClickEvent를 받는 칸: 상대 영상 카드)
        static void Tap(string name)
        {
            var el = Root()?.Q(name);
            if (el == null) { Debug.LogWarning("[UiShot] 칸 없음: " + name); return; }
            using (var e = ClickEvent.GetPooled()) { e.target = el; el.SendEvent(e); }
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup - startedAt > TimeoutSec) { Finish(2); return; }
            if (!EditorApplication.isPlaying) return;
            float t = Time.timeSinceLevelLoad;
            if (step == 0)
            {
                if (t < 0.5f) return;
                foreach (var doc in UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                    if (doc.panelSettings != null) { panel = doc.panelSettings; break; }
                if (panel == null) { Debug.LogError("[UiShot] UIDocument가 없음"); Finish(1); return; }
                rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                panel.targetTexture = rt;
                Next(t);
                return;
            }
            if (t < stepAt) return;
            var entry = UnityEngine.Object.FindFirstObjectByType<Touching.App.UI.EntryScreens>();
            if (Arg("-uiOnly", "") == "practice")
            {
                switch (step)
                {
                    case 1: entry?.SetRole(false); entry?.ShowScreen("home"); Click("home-review"); break;
                    case 2: Save("ui_p1_list"); ClickClass("part__practice"); break;
                    case 3: Save("ui_p2_connect"); Debug.Log("[UiShot] 연습 흐름 = " + entry?.PracticeMode); entry?.ShowScreen("calib"); break;
                    case 4: Save("ui_p3_calib"); Click("calib-next"); break;
                    case 5: Save("ui_p4_preview"); Click("enter-lesson"); break;
                    case 6: Click("src-dance"); Click("tk-play"); break;   // 카메라 대신 영상 춤
                    case 7: break;
                    case 8: Save("ui_p5_practice"); Click("src-mocap"); Click("back"); break;
                    case 9: Save("ui_p6_back"); Debug.Log("[UiShot] 나온 뒤 화면 = " + entry?.Current + " · 연습 흐름 = " + entry?.PracticeMode); Finish(0); return;
                }
                Next(t);
                return;
            }
            switch (step)
            {
                case 1: entry?.ShowScreen("login"); break;
                case 2: Save("ui_01_login"); entry?.SetRole(false); entry?.ShowScreen("home"); break;
                case 3: Save("ui_02_home"); entry?.ShowScreen("code"); break;
                case 4: Save("ui_03_code"); entry?.ShowScreen("connect"); break;
                case 5: Save("ui_04_connect"); entry?.ShowScreen("check"); break;
                case 6: Save("ui_05_check"); entry?.ShowScreen("calib"); break;
                case 7: Save("ui_06_calib_ready"); CalibLook("calib--measure"); break;
                case 8: Save("ui_07_calib_measure"); CalibLook("calib--result"); break;
                case 9: Save("ui_08_calib_result"); CalibLook(null); entry?.ShowScreen("preview"); break;
                case 10: Save("ui_09_preview"); Click("src-mocap"); entry?.ShowScreen("lesson"); break;
                case 11: Save("ui_10_lesson"); Click("menu-handle"); Click("btn-settings"); break;
                case 12: Save("ui_11_lesson_menu"); Click("btn-chat"); ChatBig(); break;
                case 13: Save("ui_12_lesson_chat"); ClosePops(); entry?.ShowScreen("home"); Click("home-review"); break;
                case 14: Save("ui_13_review_list"); ClickFirst("review-list"); break;   // data/lessons에 기록이 있으면 실제로 열린다
                case 15: Save("ui_14_review_play"); Click("back"); Click("back"); entry?.ShowScreen("lesson"); TakeLook(true); break;
                case 16: Save("ui_15_take_side"); TakeLook(false); break;
                case 17: Save("ui_16_take_overlay"); entry?.ShowScreen("login"); Click("login-switch"); Click("login-role-teacher"); break;
                // 강사 (모양만: 방에 들어가지 않고 클래스만 켠다)
                case 18: Save("ui_17_signup"); Click("login-switch"); entry?.SetRole(true); entry?.ShowScreen("home"); break;
                case 19: Save("ui_18_teacher_home"); entry?.ShowScreen("make"); break;
                case 20: Save("ui_19_teacher_make"); entry?.ShowScreen("lesson"); TeacherLook(0); break;
                case 21: Save("ui_20_teacher_live"); TeacherLook(1); break;
                case 22: Save("ui_21_teacher_cplist"); TeacherLook(2); break;
                case 23: Save("ui_22_teacher_count"); TeacherLook(3); break;
                case 24: Save("ui_23_teacher_rec"); TeacherLook(4); break;
                case 25: Save("ui_24_teacher_saved"); TeacherLook(5); break;
                case 26: Save("ui_25_teacher_take"); TeacherLook(0); Click("view-side"); Root()?.Q("screen-lesson")?.EnableInClassList("lesson--split", true); break;   // 화면 코드를 꺼 둔 채 찍으므로 선은 직접 켠다
                case 27: Save("ui_26_live_side"); Finish(0); return;   // 실시간 나란히 = 가운데 선 + 두 칸
            }
            Next(t);
        }

        // 측정 · 결과 모양만 보기 (실제 측정 없이 클래스만 바꾼다. 화면 코드는 모양이 바뀔 때만 클래스를 만져서 그대로 남는다)
        static void CalibLook(string cls)
        {
            var c = Root()?.Q("calib");
            if (c == null) return;
            foreach (var n in new[] { "calib--ready", "calib--measure", "calib--result" }) c.EnableInClassList(n, n == (cls ?? "calib--ready"));
        }

        // 구간 재생 모양만 보기 (체크포인트 없이 클래스만 켠다)
        static void TakeLook(bool wide)
        {
            var room = UnityEngine.Object.FindFirstObjectByType<Touching.App.UI.LessonRoomScreen>();
            if (room != null) room.enabled = false;
            var r = Root();
            foreach (var n in new[] { "settings-card", "music-card", "chat-card" }) r?.Q(n)?.AddToClassList("pop--hidden");
            var l = r?.Q("screen-lesson");
            if (l == null) return;
            l.AddToClassList("lesson--take");
            l.EnableInClassList("lesson--wide", wide);
            var t = r.Q<Label>("cp-text"); if (t != null) t.text = "안무 파트 ①";
            var a = r.Q<Label>("attempt-line"); if (a != null) a.text = "왼팔 아래 2/3번 · 오른 손목 1/3번";
        }

        static void ClosePops() { var r = Root(); foreach (var n in new[] { "settings-card", "music-card", "chat-card" }) r?.Q(n)?.AddToClassList("pop--hidden"); }

        // 목록의 첫 단추를 누른다
        static void ClickFirst(string listName)
        {
            var b = Root()?.Q(listName)?.Q<Button>();
            if (b == null) { Debug.LogWarning("[UiShot] 목록이 비었음: " + listName); return; }
            using (var e = new NavigationSubmitEvent { target = b }) b.SendEvent(e);
        }

        static void ClickClass(string cls)
        {
            var b = Root()?.Q<Button>(className: cls);
            if (b == null) { Debug.LogWarning("[UiShot] 단추 없음: ." + cls); return; }
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
        }

        static Button Pill(string text, bool on)
        {
            var b = new Button(); b.AddToClassList("review-pill"); if (on) b.AddToClassList("review-pill--on");
            var ic = new VisualElement(); foreach (var c in new[] { "ic", "ic--20", "ic--white", "ic-bookmark-check" }) ic.AddToClassList(c);
            b.Add(ic); b.Add(new Label(text));
            return b;
        }

        // 강사 레슨룸 모양만 보기: 0 라이브 · 1 체크포인트 목록 · 2 녹화 준비 · 3 녹화 중 · 4 저장 완료 · 5 체크포인트 화면
        static void TeacherLook(int which)
        {
            var room = UnityEngine.Object.FindFirstObjectByType<Touching.App.UI.LessonRoomScreen>();
            if (room != null) room.enabled = false;
            var r = Root(); var l = r?.Q("screen-lesson");
            if (l == null) return;
            l.EnableInClassList("lesson--take", which == 5); l.EnableInClassList("lesson--wide", which == 5); l.EnableInClassList("lesson--list", which == 5);
            r.Q("cp-pop")?.EnableInClassList("pop--hidden", which != 1);
            r.Q("count-ring")?.EnableInClassList("hidden", which != 2);
            r.Q("rec-chip")?.EnableInClassList("hidden", which != 3);
            r.Q("rec-pill")?.EnableInClassList("hidden", which != 3);
            r.Q("rec-cancel")?.EnableInClassList("hidden", which != 3);
            r.Q("saved-card")?.EnableInClassList("pop--hidden", which != 4);
            var open = r.Q("cp-open"); if (open != null) open.style.display = which >= 2 && which <= 4 ? DisplayStyle.None : StyleKeyword.Null;
            var title = r.Q<Label>("stage-title"); if (title != null) title.text = which == 2 ? "녹화 준비" : "라이브 레슨";
            var rec = r.Q<Label>("rec-text"); if (rec != null) rec.text = which == 3 ? "녹화 종료 · 저장" : which == 2 ? "취소" : "구간 기록";
            r.Q("rec-btn-dot")?.EnableInClassList("rec-btn__dot--stop", which == 3);
            var time = r.Q<Label>("rec-time"); if (time != null) time.text = "00:06";
            var cp = r.Q<Label>("cp-text"); if (cp != null) cp.text = which == 5 ? "안무 파트 ②" : "03";
            if (which == 1) { var list = r.Q<ScrollView>("cp-list"); list?.Clear(); for (int i = 1; i <= 3; i++) list?.Add(Pill($"체크포인트 {i}  ·  0:08", false)); }
            if (which == 5) { var list = r.Q<ScrollView>("review-parts"); list?.Clear(); for (int i = 1; i <= 3; i++) list?.Add(Pill($"체크포인트 {i}  ·  0:08", i == 2)); }
        }

        // 채팅 창에 보기용 글 (방 밖이라 실제 글이 없다)
        static void ChatBig()
        {
            var list = Root()?.Q<ScrollView>("chat-list");
            if (list == null) return;
            foreach (var (who, text, me) in new[] { ("강사", "왼팔을 귀 옆까지 올려 볼까요?", false), ("나", "이렇게요?", true), ("강사", "네 좋아요! 파트 ① 다시 볼게요", false) })
            {
                var card = new VisualElement(); card.AddToClassList("schat-msg"); if (me) card.AddToClassList("schat-msg--me");
                var n = new Label(who); n.AddToClassList("schat-msg__name"); if (!me) n.AddToClassList("schat-msg__name--teacher");
                var t = new Label(text); t.AddToClassList("schat-msg__text");
                card.Add(n); card.Add(t); list.Add(card);
            }
        }

        static void Next(float now) { step++; stepAt = now + 2f; }

        static void Save(string name)
        {
            var before = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = before;
            var px = tex.GetPixels32();
            var back = new Color32(18, 20, 28, 255);          // 투명한 곳은 어두운 바탕 위에 얹는다
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                int a = c.a;
                px[i] = new Color32((byte)((c.r * a + back.r * (255 - a)) / 255), (byte)((c.g * a + back.g * (255 - a)) / 255),
                                    (byte)((c.b * a + back.b * (255 - a)) / 255), 255);
            }
            tex.SetPixels32(px);
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "data", "shots"));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log("[UiShot] 저장: " + name);
        }

        static void Finish(int code)
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            if (panel != null) panel.targetTexture = null;
            EditorApplication.Exit(code);
        }
    }
}
