// 카메라 화면 자동 확인 (12/17): 연결 확인 · 측정 · 입장 미리보기에 카메라 영상이 뜨는지. 진짜 카메라는 켜지 않는다 (시험 영상은 밖에서 보낸다)
//   <Unity> -projectPath unity -executeMethod Touching.EditorTools.CamVideoShot.Run -logFile <로그>   (창을 띄운다)
//   로그의 "[카메라 화면 확인] 확인 번호 NNNN"을 보고 tools/fake_phone.py --cams 1,2,3 --scene --code NNNN + 시험 영상(TCP 9871)을 보낸다
using System.IO;
using System.Reflection;
using Touching.App.Connect;
using Touching.App.UI;
using Touching.Sources;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.EditorTools
{
    public static class CamVideoShot
    {
        const string KeyOn = "Touching.CamVideoShot.On", Tag = "[카메라 화면 확인] ";
        static double t0;
        static int step, fails;
        static EntryScreens entry;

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
            NoWebcam();
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) t0 = EditorApplication.timeSinceStartup; };
        }

        /// <summary>자동 확인 중에는 진짜 웹캠을 켜지 않는다</summary>
        public static void NoWebcam()
        {
            string p = Path.Combine(Application.temporaryCachePath, "no_webcam.json");
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, "{\"auto\": false}");
            WebcamLauncher.ConfigOverride = p;
        }

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static FieldInfo F(string n) => typeof(EntryScreens).GetField(n, Any);
        static void Call(string n, params object[] a) => typeof(EntryScreens).GetMethod(n, Any).Invoke(entry, a);
        static void Check(string what, bool ok) { if (!ok) fails++; Debug.Log($"{Tag}{(ok ? "○" : "✕")} {what}"); }
        static void Shot(string n) => ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/shots/" + n + ".png")));
        static void Next() { step++; t0 = EditorApplication.timeSinceStartup; }
        static int Shown(string root) { int n = 0; entry.GetComponent<UIDocument>().rootVisualElement.Q(root).Query<Image>().ForEach(i => { if (i.image != null) n++; }); return n; }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || t0 == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            if (entry == null) entry = Object.FindFirstObjectByType<EntryScreens>();
            if (entry == null) { if (t > 20) Finish(1); return; }
            switch (step)
            {
                case 0: if (t < 4) return; entry.ShowScreen("connect"); Next(); break;
                case 1: if (t < 1) return; Check("막힌 통로를 알아챔", FrontVideo.Instance != null && FrontVideo.Instance.PortBusy);
                    Debug.Log(Tag + "확인 번호 " + ((PhoneConnectPanel)F("connect").GetValue(entry)).ConfirmCode + " ."); Shot("cam_0_busy"); Next(); break;
                case 2: if (t < 12) return; Check("통로가 비면 다시 엶", !FrontVideo.Instance.PortBusy); entry.ShowScreen("check"); Next(); break;
                case 3: if (t < 3) return; Check($"연결 확인: 영상 {Shown("screen-check")}개", Shown("screen-check") == 3); Shot("cam_1_check"); Next(); break;
                case 4: if (t < 1) return; entry.ShowScreen("calib"); Next(); break;
                case 5: // 진짜 측정을 시작하면 보정 파일이 새로 생긴다 → 측정 중 화면만 띄운다
                    if (t < 1.5) return; F("_calibNextRead").SetValue(entry, float.MaxValue); Call("SetCalibMode", 1); Call("RefreshCalibCams");
                    if (t < 4) return; Check($"측정 중: 영상 {Shown("calib-cams")}개", Shown("calib-cams") == 3); Shot("cam_2_calib"); Next(); break;
                case 6: Call("RefreshCalibCams"); if (t < 1) return; F("_calibNextRead").SetValue(entry, 0f); entry.ShowScreen("preview"); Next(); break;
                case 7: if (t < 3) return; Check($"입장 미리보기: 영상 {Shown("pv-1")}개", Shown("pv-1") == 1); Shot("cam_3_preview"); Next(); break;
                case 8: if (t < 1) return; Debug.Log($"{Tag}정면 {FrontVideo.Instance.Fps:0}fps · 화면 {1f / Time.smoothDeltaTime:0}fps"); Finish(fails); break;
            }
        }

        static void Finish(int bad)
        {
            Debug.Log(Tag + (bad == 0 ? "통과" : "실패"));
            EditorApplication.update -= Tick; SessionState.SetBool(KeyOn, false); EditorApplication.Exit(bad == 0 ? 0 : 1);
        }
    }
}
