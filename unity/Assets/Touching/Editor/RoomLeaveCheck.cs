// 방 나가기 자동 확인 (12/17): 정면 영상을 영상통화로 올리는 중에 들어갔다 나갔다를 되풀이한다 (전시에서 나가기를 누르자 앱이 꺼졌다).
//   가상 강사(tools/exhibit_teacher.py)를 먼저 켜고: <Unity> -projectPath unity -executeMethod Touching.EditorTools.RoomLeaveCheck.Run [-rlPublish 1] -logFile <로그>
//   로그의 "[나가기 확인] 확인 번호 NNNN"을 보고 fake_phone.py + 시험 영상(TCP 9871)을 보낸다. -rlPublish 1 = 전시 모드라도 영상을 방에 올린다
using System;
using System.Reflection;
using Touching.App.Connect;
using Touching.App.Lesson;
using Touching.App.Server;
using Touching.App.UI;
using Touching.Sources;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Touching.EditorTools
{
    public static class RoomLeaveCheck
    {
        const string KeyOn = "Touching.RoomLeaveCheck.On", Tag = "[나가기 확인] ";
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static double t0;
        static int step, round, bad, videos;
        static EntryScreens entry;
        static LessonLiveKit link;
        static bool Publish => Array.IndexOf(Environment.GetCommandLineArgs(), "-rlPublish") >= 0;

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
            Application.logMessageReceived += (m, s, k) => { if (m.Contains("Releasing render texture") || m.Contains("NativeArray") || m.Contains("ObjectDisposed") || k == LogType.Exception) { bad++; Debug.Log(Tag + "✕ " + m.Split('\n')[0]); } };
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) t0 = EditorApplication.timeSinceStartup; };
        }

        static VisualElement Root => entry.GetComponent<UIDocument>().rootVisualElement;
        static void Click(string n) { var b = Root.Q<Button>(n); using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); } }
        static void Next() { step++; t0 = EditorApplication.timeSinceStartup; }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || t0 == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            if (entry == null) entry = Object.FindFirstObjectByType<EntryScreens>();
            if (link == null) link = Object.FindFirstObjectByType<LessonLiveKit>();
            if (entry == null || link == null) { if (t > 20) Finish("화면을 못 찾음"); return; }
            switch (step)
            {
                case 0: if (t < 4) return; entry.ShowScreen("connect"); Next(); break;
                case 1: if (t < 1) return; Debug.Log(Tag + "확인 번호 " + ((PhoneConnectPanel)typeof(EntryScreens).GetField("connect", Any).GetValue(entry)).ConfirmCode + " ."); Next(); break;
                case 2: if (FrontVideo.Instance == null || !FrontVideo.Instance.Live) { if (t > 40) Finish("시험 영상이 안 옴"); return; } Debug.Log(Tag + "정면 영상 옴"); Next(); break;
                case 3: if (t < 1) return; Root.Q<TextField>("room-code").value = "121718"; entry.ShowScreen("preview"); Next(); break;
                case 4: if (t < .7) return; Click("enter-lesson"); Next(); break;
                case 5:
                    if (Publish && link.localVideoOnly) link.localVideoOnly = false;   // 들어가는 중(연결 전)에 바꾼다
                    if (!link.IsConnected || !link.HasCam) { if (t > 15) Finish($"방 · 영상이 안 됨 (연결 {link.IsConnected} · 영상 {link.HasCam})"); return; }
                    Next(); break;
                case 6: if (t < 1.5 + (round % 5) * .013) return;   // 조금씩 다른 순간에 나간다
                    if (link.LocalVideo != null) videos++;
                    if (Publish != (typeof(LessonLiveKit).GetField("_frontSource", Any).GetValue(link) != null)) { bad++; Debug.Log(Tag + "✕ 영상 올림 상태가 다름"); }
                    Next(); Click("leave"); break;
                case 7: if (t < 1) return;
                    if (++round < 12) { step = 3; t0 = EditorApplication.timeSinceStartup; return; }
                    Finish(bad == 0 && videos == round ? null : $"오류 {bad}개 · 내 영상 {videos}/{round}"); break;
            }
        }

        static void Finish(string why)
        {
            Debug.Log($"{Tag}{(why == null ? "통과" : "실패: " + why)} · {round}번 들어갔다 나감 · {(Publish ? "영상 올림" : "전시 그대로")}");
            EditorApplication.update -= Tick; SessionState.SetBool(KeyOn, false); EditorApplication.Exit(why == null ? 0 : 1);
        }
    }
}
