// 끝까지 연결 시험 (#41): 폰 3대 → 3D → 내 캐릭터 → (LiveKit) → 상대 노트북, 양쪽에서 돌려 보기
//
// 장면을 고치지 않고, 캐릭터 2개(내 것 · 상대 것)가 있는 화면 위에 단추 3개를 띄운다.
//   [진짜 3D (폰 3대)]  내 캐릭터를 PhoneMocap으로 움직인다 (가짜 동작은 꺼진다)
//   [녹화 재생]         폰이 없을 때: 폰 3대 녹화(.tmr)를 수신기에 다시 틀어 같은 3D 계산을 돌린다. 화면에 "녹화 재생"이라고 표시됨
//   [영상 춤]           내 캐릭터를 영상에서 뽑은 춤으로 움직인다 (폰이 없는 쪽 노트북용. 화면에 "영상에서 뽑은 춤"이라고 표시됨)
//   [돌려 보기 2칸]     화면을 반으로 나눠 왼쪽 = 내 캐릭터, 오른쪽 = 상대 캐릭터. 칸마다 따로 돌리고 확대한다
// 내 캐릭터의 자세를 상대에게 보내는 것은 C의 LiveKit 코드가 한다 (내 캐릭터가 움직이면 그대로 나간다).
//
// 켜는 법
//   - 에디터: Sandbox_C 등에서 Play → 메뉴 Touching > 엔진 > 끝까지 연결 시험 켜기 (Play 중)
//   - 통로 확인 빌드(Touching > 빌드 > 시험용 (통로 확인)): 자동으로 켜진다. 주간 빌드에는 들어가지 않는다
// "내 캐릭터" = FakePoseSource가 움직이던 캐릭터. 없으면 왼쪽(x가 작은) 캐릭터.
// 빌드한 앱에서는 보정 파일·춤 파일을 Application.persistentDataPath/data/ 아래에서 찾는다.
using System.IO;
using Touching.Remote;
using Touching.Sources;
using Touching.Triangulate;
using UnityEngine;

namespace Touching.View
{
    public class EndToEndTest : MonoBehaviour
    {
        [Tooltip("화면 오른쪽 위에 단추를 보여 준다")]
        public bool showOnScreen = true;

        [Tooltip("녹화 재생에 쓸 파일(.tmr, 저장소 맨 위 기준 경로도 됨). 비우면 data/recordings/ 에서 고른다 (이름에 dance가 있고 fast가 없는 것 먼저)")]
        public string replayFile = "";

        [Header("상태 (읽기 전용)")]
        public string source = "가짜 동작";

        RemoteAvatar mine, peer;
        PhoneMocap mocap;
        DanceClipPlayer dance;
        Camera mainCam, secondCam;
        bool split;
        GUIStyle buttonStyle, labelStyle;

        void Start() => FindAvatars();

        void FindAvatars()
        {
            mine = null; peer = null;
            foreach (var fake in FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None))
                if (fake.target != null) { mine = fake.target; break; }
            var all = FindObjectsByType<RemoteAvatar>(FindObjectsSortMode.None);
            if (mine == null)
                foreach (var a in all)
                    if (mine == null || a.transform.position.x < mine.transform.position.x) mine = a;
            foreach (var a in all)
                if (a != mine) { peer = a; break; }
        }

        /// <summary>내 캐릭터를 폰 3대의 실시간 3D로 움직인다</summary>
        public void UseMocap()
        {
            if (mine == null) FindAvatars();
            if (dance != null) { Destroy(dance.gameObject); dance = null; }
            if (mocap == null) mocap = FindFirstObjectByType<PhoneMocap>();
            if (mocap == null)
            {
                // 이미 켜진 수신기가 있으면 거기에 붙인다 (수신기를 새로 만들면 포트 9870이 겹친다). 수신기는 껐다 켜지 않는다 — 폰 시계 맞춤이 날아간다
                var view = FindFirstObjectByType<PhoneReceiverView>();
                var go = view != null ? view.gameObject : new GameObject("폰 3D (PhoneMocap)");
                mocap = PhoneMocap.AddTo(go, mine);
            }
            if (mine != null) mocap.target = mine;
            mocap.enabled = true;
            StopFake();
            var rx = mocap.GetComponent<PhoneReceiverView>();
            bool replay = rx != null && rx.Receiver != null && rx.Receiver.Replaying;
            source = replay ? "녹화 재생 (폰이 아니라 녹화 파일) · " + Path.GetFileName(rx.Receiver.ReplayPath) : "진짜 3D (폰 3대)";
        }

        /// <summary>폰 없이: 폰 3대 녹화(.tmr)를 수신기에 다시 틀고, 그 데이터로 내 캐릭터를 움직인다 (3D 계산은 실시간과 같은 코드)</summary>
        public void UseReplay()
        {
            string path = PickRecording();
            if (path.Length == 0) { source = "녹화 파일이 없음 (data/recordings/*.tmr)"; return; }
            var view = FindFirstObjectByType<PhoneReceiverView>();
            if (view == null) view = new GameObject("폰 수신기 (녹화 재생)").AddComponent<PhoneReceiverView>();
            if (view.Receiver == null || !view.Receiver.StartReplay(path, true, 1.0))
            {
                source = "녹화를 틀지 못함: " + Path.GetFileName(path);
                return;
            }
            UseMocap();
        }

        string PickRecording()
        {
            if (!string.IsNullOrWhiteSpace(replayFile))
            {
                string p = replayFile.Trim();
                if (!Path.IsPathRooted(p)) p = Path.GetFullPath(Path.Combine(Root(), p));
                return File.Exists(p) ? p : "";
            }
            string dir = Path.Combine(Root(), "data", "recordings");
            if (!Directory.Exists(dir)) return "";
            string best = "";
            int bestRank = -1;
            foreach (var f in Directory.GetFiles(dir, "*.tmr"))
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                if (n.Contains("fake") || n.Contains("보정")) continue;
                int rank = n.Contains("dance") ? (n.Contains("fast") ? 1 : 2) : 0;
                // 같은 등급이면 이름(= 찍은 시각)이 늦은 것
                if (rank > bestRank || (rank == bestRank && string.CompareOrdinal(f, best) > 0)) { bestRank = rank; best = f; }
            }
            return best;
        }

        static string Root()
        {
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));   // 저장소 맨 위
#else
            return Application.persistentDataPath;
#endif
        }

        /// <summary>내 캐릭터를 영상에서 뽑은 춤으로 움직인다</summary>
        public void UseDance()
        {
            if (mine == null) FindAvatars();
            if (mocap != null) mocap.enabled = false;
            if (dance == null)
            {
                var go = new GameObject("영상 춤 (DanceClipPlayer)");
                go.SetActive(false);                 // 켜지는 순간 target을 읽으므로 먼저 넣고 켠다
                dance = go.AddComponent<DanceClipPlayer>();
                dance.target = mine;
                go.SetActive(true);
            }
            StopFake();
            source = "영상에서 뽑은 춤";
        }

        void StopFake()
        {
            foreach (var fake in FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None))
                if (fake.enabled && fake.target == mine && mine != null) fake.enabled = false;
        }

        /// <summary>화면을 반으로 나눠 내 캐릭터 · 상대 캐릭터를 칸마다 따로 돌려 본다. 다시 부르면 한 화면으로</summary>
        public void ToggleSplit()
        {
            if (mine == null) FindAvatars();
            if (mainCam == null) mainCam = Camera.main;
            if (mainCam == null || mine == null) return;
            split = !split;
            var full = new Rect(0f, 0f, 1f, 1f);
            if (!split)
            {
                if (secondCam != null) { Destroy(secondCam.gameObject); secondCam = null; }
                Frame(mainCam, mine, full);
                return;
            }
            if (peer == null) { Frame(mainCam, mine, full); return; }   // 캐릭터가 하나면 그 캐릭터만 돌려 본다
            if (secondCam == null)
            {
                var go = Instantiate(mainCam.gameObject);
                go.name = "상대 캐릭터 카메라 (끝까지 연결 시험)";
                go.tag = "Untagged";
                var ears = go.GetComponent<AudioListener>();
                if (ears != null) Destroy(ears);       // 듣는 귀는 하나만
                secondCam = go.GetComponent<Camera>();
            }
            Frame(mainCam, mine, new Rect(0f, 0f, 0.5f, 1f));
            Frame(secondCam, peer, new Rect(0.5f, 0f, 0.5f, 1f));
        }

        // 카메라를 이 캐릭터 앞에 놓고, 화면의 이 칸만 쓰게 한다
        static void Frame(Camera cam, RemoteAvatar avatar, Rect rect)
        {
            var orbit = cam.GetComponent<OrbitView>();
            if (orbit == null) orbit = cam.gameObject.AddComponent<OrbitView>();
            orbit.viewport = rect;
            cam.rect = rect;
            orbit.Frame(avatar);
        }

        void OnGUI()
        {
            if (!showOnScreen) return;
            if (buttonStyle == null)
            {
                buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 13 };
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.UpperRight, wordWrap = true };
            }
            const float w = 130f, h = 28f, gap = 6f;
            float x = Screen.width - (w + gap) * 4f - 4f, y = 8f;
            if (GUI.Button(new Rect(x, y, w, h), "진짜 3D (폰 3대)", buttonStyle)) UseMocap();
            if (GUI.Button(new Rect(x + (w + gap), y, w, h), "녹화 재생", buttonStyle)) UseReplay();
            if (GUI.Button(new Rect(x + (w + gap) * 2f, y, w, h), "영상 춤", buttonStyle)) UseDance();
            if (GUI.Button(new Rect(x + (w + gap) * 3f, y, w, h), split ? "한 화면으로" : "돌려 보기 2칸", buttonStyle)) ToggleSplit();

            string line = "내 캐릭터: " + source;
            if (mocap != null && mocap.enabled)
                line += string.Format(" · {0} · 카메라 {1}대 · {2:0}fps", mocap.status, mocap.cameras, mocap.fps);
            else if (dance != null) line += " · " + dance.status;
            GUI.Label(new Rect(x, y + h + 4f, (w + gap) * 4f - gap, 40f), line, labelStyle);
        }
    }

#if TOUCHING_PATHCHECK
    // 통로 확인 빌드에서는 메뉴가 없으므로 자동으로 켠다 (PhoneReceiverPathCheck와 같은 방식)
    static class EndToEndTestPathCheck
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Add()
        {
            if (Object.FindFirstObjectByType<EndToEndTest>() != null) return;
            var go = new GameObject("끝까지 연결 시험 (EndToEndTest)");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<EndToEndTest>();
        }
    }
#endif
}
