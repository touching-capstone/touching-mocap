// 노트북 앱 화면 찍어 보기 (개발 도구): Unity를 창 없이 켜서 Desktop 장면을 Play → 연결 · 미리보기 · 레슨 룸 화면을 차례로 PNG로 저장 → 끈다.
// B의 PlayShot은 카메라 그림만 찍어서 UI Toolkit 화면(단추·글씨)이 안 나온다. 이건 UI를 그림(RenderTexture)에 그리게 해서 찍는다.
// 디자인(Figma 1440×900)과 나란히 놓고 비교하려고 같은 크기로 찍는다.
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.App.Editor.UiShot.Run -logFile data/shots/ui.log
//   -uiScene  씬 이름 (기본 Desktop)
// 결과: data/shots/ui_1_connect.png · ui_2_preview.png · ui_3_lesson_join.png(방 연결 칸 열림) · ui_4_lesson.png · ui_5_lesson_side.png · ui_6_lesson_video.png (git 제외)
// 화면 넘기기는 진짜 단추(다음 · 레슨 룸 입장)를 누르는 것과 같은 이벤트를 보낸다. 폰이 없으므로 장면의 allowWithoutPhones가 켜져 있어야 넘어간다.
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
                if (doc.rootVisualElement != null && doc.rootVisualElement.Q("screen-connect") != null) return doc.rootVisualElement;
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
            switch (step)
            {
                case 1: Save("ui_1_connect"); Click("next"); break;
                case 2: Save("ui_2_preview"); Click("enter-lesson"); break;
                case 3: Save("ui_3_lesson_join"); Click("src-mocap"); Click("room-toggle"); break;   // 내 동작은 폰 3대로 돌려놓는다 (이 선택은 컴퓨터에 저장된다)
                case 4: Save("ui_4_lesson"); Click("view-side"); break;
                case 5: Save("ui_5_lesson_side"); Click("view-overlay"); Tap("video-card"); break;
                case 6: Save("ui_6_lesson_video"); Tap("video-card"); Finish(0); return;
            }
            Next(t);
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
