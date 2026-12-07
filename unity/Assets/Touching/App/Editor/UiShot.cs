// 노트북 앱 화면 찍어 보기 (개발 도구): Unity를 창 없이 켜서 Desktop 장면을 Play → 연결 · 미리보기 · 레슨 룸 화면을 차례로 PNG로 저장 → 끈다.
// B의 PlayShot은 카메라 그림만 찍어서 UI Toolkit 화면(단추·글씨)이 안 나온다. 이건 UI를 그림(RenderTexture)에 그리게 해서 찍는다.
// 디자인(Figma 1440×900)과 나란히 놓고 비교하려고 같은 크기로 찍는다.
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.App.Editor.UiShot.Run -logFile data/shots/ui.log
//   -uiScene  씬 이름 (기본 Desktop)
// 결과 (git 제외, data/shots/): ui_01_login · 02_home · 03_home_teacher · 04_connect · 05_calib · 06_preview · 07_lesson · 08_lesson_teacher
//        · 09_lesson_side · 10_lesson_video · 11_settings · 12_lesson_chat · 13_signup(가입 · 강사 고름) (12/4 HTML 기준 화면으로 바꿈)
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
        const double TimeoutSec = 90;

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
            switch (step)
            {
                case 1: entry?.ShowScreen("login"); break;
                case 2: Save("ui_01_login"); entry?.SetRole(false); entry?.ShowScreen("home"); break;
                case 3: Save("ui_02_home"); entry?.SetRole(true); break;
                case 4: Save("ui_03_home_teacher"); entry?.SetRole(false); entry?.ShowScreen("connect"); break;
                case 5: Save("ui_04_connect"); entry?.ShowScreen("calib"); break;
                case 6: Save("ui_05_calib"); entry?.ShowScreen("preview"); break;
                case 7: Save("ui_06_preview"); Click("src-mocap"); entry?.ShowScreen("lesson"); break;
                case 8: Save("ui_07_lesson"); entry?.SetRole(true); break;
                case 9: Save("ui_08_lesson_teacher"); entry?.SetRole(false); Click("view-side"); break;
                case 10: Save("ui_09_lesson_side"); Click("view-overlay"); Click("vbig-btn"); break;
                case 11: Save("ui_10_lesson_video"); Click("vbig-btn"); entry?.ShowScreen("settings"); break;
                case 12: Save("ui_11_settings"); entry?.ShowScreen("lesson"); ChatBig(); break;
                case 13: Save("ui_12_lesson_chat"); entry?.ShowScreen("login"); Click("login-switch"); Click("login-role-teacher"); break;
                case 14: Save("ui_13_signup"); Click("login-switch"); Finish(0); return;
            }
            Next(t);
        }

        // 채팅 크게 (방 밖에서는 채팅 카드가 숨어 있어서, 레슨 룸 코드를 잠깐 끄고 모양만 켠다)
        static void ChatBig()
        {
            var room = UnityEngine.Object.FindFirstObjectByType<Touching.App.UI.LessonRoomScreen>();
            if (room != null) room.enabled = false;
            var r = Root();
            r?.Q("chat-card")?.RemoveFromClassList("chat--hidden");
            r?.Q("lesson-body")?.AddToClassList("room--chat");
            var b = r?.Q<Button>("chat-big"); if (b != null) b.text = "↙ 작게";
            var list = r?.Q<ScrollView>("chat-list");
            if (list == null) return;
            foreach (var (who, text, me) in new[] { ("강사", "왼팔을 귀 옆까지 올려 볼까요?", false), ("나", "이렇게요?", true), ("강사", "네 좋아요! 체크포인트 1 다시 볼게요", false) })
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
