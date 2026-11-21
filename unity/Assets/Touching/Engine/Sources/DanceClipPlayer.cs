// 영상에서 뽑은 3D 춤(CSV) → 캐릭터 (#162)
//
// 흐름: 춤 영상 → tools/video_to_3d.py(모델이 3D를 뽑음) → CSV → 이 컴포넌트 → PoseFrame → RemoteAvatar
// 폰 3대 경로(PhoneMocap)와 같은 출구(RemoteAvatar.Push, OnPose)라서 캐릭터·3D 보기·상대에게 보내기가 그대로 이어진다.
//
// 사용법
//   1) .venv/bin/python tools/video_to_3d.py <영상.mp4>   → data/video3d/<영상 이름>.csv
//   2) 메뉴 Touching > 엔진 > 영상 춤 틀기 (Play 시작). 또는 빈 오브젝트에 이 컴포넌트 추가
//      Clip File에 CSV 경로 (비우면 data/video3d/ 에서 가장 최근 것)
//   3) Target에 움직일 RemoteAvatar (비우면 장면에서 찾는다)
// 주의: 카메라 1대로 추정한 3D다. 실시간 폰 3대 결과가 아니므로 화면에 "영상에서 뽑은 춤"이라고 표시한다.
using System;
using System.IO;
using Touching.Core;
using Touching.Remote;
using Touching.Retarget;
using Touching.Triangulate;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Touching.Sources
{
    public class DanceClipPlayer : MonoBehaviour
    {
        [Tooltip("video_to_3d.py가 만든 CSV. 비우면 data/video3d/ 에서 가장 최근 것. 저장소 맨 위 기준 경로도 됨")]
        public string clipFile = "";
        [Tooltip("움직일 캐릭터. 비우면 장면에서 찾는다")]
        public RemoteAvatar target;

        [Header("재생")]
        public bool play = true;
        public bool loop = true;
        [Range(0.1f, 2f)] public float speed = 1f;
        [Tooltip("키보드: Space = 멈춤·재생, ← → = 2초 이동")]
        public bool keys = true;
        [Tooltip("화면 왼쪽 아래에 상태를 보여 준다")]
        public bool showOnScreen = true;

        [Header("상태 (읽기 전용)")]
        public string status = "대기";

        public event Action<PoseFrame> OnPose;
        /// <summary>지금 재생 위치(초)</summary>
        public float ClipTime => time;
        /// <summary>춤 길이(초). 아직 못 읽었으면 0</summary>
        public float Duration => clip != null ? clip.frames[clip.frames.Length - 1].t : 0f;
        public bool IsLoaded => clip != null;

        const int N = MocapJoints.Out;
        readonly PoseFrame frame = new PoseFrame();
        BodycheckClip clip;
        float time;
        int index;
        ushort seq;
        string loadedName = "";

        void OnEnable()
        {
            if (target == null)
                foreach (var fake in FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None))
                    if (fake.target != null) { target = fake.target; break; }
            if (target == null) target = FindFirstObjectByType<RemoteAvatar>();
            // 같은 캐릭터에 다른 입력이 같이 들어가면 서로 싸운다 → 끈다
            foreach (var fake in FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None))
                if (fake.enabled && fake.target == target && target != null) fake.enabled = false;
            foreach (var phone in FindObjectsByType<PhoneMocap>(FindObjectsSortMode.None))
                if (phone.enabled && (phone.target == target || phone.target == null))
                {
                    phone.enabled = false;
                    Debug.Log("[영상 춤] 같은 캐릭터를 움직이던 PhoneMocap을 껐습니다: " + phone.name);
                }
            if (clip == null) Load(clipFile);
        }

        /// <summary>CSV를 읽어 처음부터 튼다. path가 비면 data/video3d/ 에서 가장 최근 것. 실패하면 false (status에 이유).</summary>
        public bool Load(string path)
        {
            clip = null;
            string full = string.IsNullOrEmpty(path) ? Newest() : Resolve(path);
            if (string.IsNullOrEmpty(full) || !File.Exists(full))
            {
                status = "춤 파일이 없음: " + (string.IsNullOrEmpty(path) ? "data/video3d/*.csv" : path)
                    + " — tools/video_to_3d.py <영상> 으로 먼저 만든다";
                Debug.LogWarning("[영상 춤] " + status);
                return false;
            }
            try
            {
                var c = MocapJoints.ClipFromCsv(File.ReadAllText(full), Path.GetFileNameWithoutExtension(full));
                if (c.frames.Length < 2) { status = "춤 파일에 쓸 수 있는 프레임이 없음: " + full; return false; }
                clip = c;
            }
            catch (Exception e)
            {
                status = "춤 파일을 읽지 못함: " + e.Message;
                Debug.LogWarning("[영상 춤] " + status);
                return false;
            }
            loadedName = Path.GetFileName(full);
            time = 0f;
            index = 0;
            status = "영상에서 뽑은 춤 · " + loadedName;
            return true;
        }

        [ContextMenu("춤 파일 다시 읽기")]
        void Reload() => Load(clipFile);

        /// <summary>재생 위치를 옮긴다 (멈춤·되감기용)</summary>
        public void Seek(float seconds)
        {
            time = Mathf.Clamp(seconds, 0f, Duration);
            index = 0;
        }

        void Update()
        {
            if (clip == null) return;
            if (keys)
            {
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.spaceKey.wasPressedThisFrame) play = !play;                       // 멈춤 · 다시 재생
                    if (kb.leftArrowKey.wasPressedThisFrame) Seek(time - 2f);                // 2초 뒤로
                    if (kb.rightArrowKey.wasPressedThisFrame) Seek(time + 2f);               // 2초 앞으로
                }
            }
            float dur = Duration;
            if (play)
            {
                time += Time.deltaTime * speed;
                if (time > dur)
                {
                    if (loop && dur > 0f) { time %= dur; index = 0; }
                    else time = dur;
                }
            }

            var fr = clip.frames;
            while (index < fr.Length - 2 && fr[index + 1].t <= time) index++;
            while (index > 0 && fr[index].t > time) index--;
            int next = Mathf.Min(index + 1, fr.Length - 1);
            float span = fr[next].t - fr[index].t;
            float a = span > 1e-5f ? Mathf.Clamp01((time - fr[index].t) / span) : 0f;
            float[] p = fr[index].vision, q = fr[next].vision;
            for (int i = 0; i < N * 3; i++) frame.Xyz[i] = p[i] + (q[i] - p[i]) * a;
            frame.HeldMask = 0;
            frame.Seq = seq++;
            frame.Time = time;

            if (target != null) target.Push(frame);
            var handler = OnPose;
            if (handler != null) handler(frame);
        }

        void OnGUI()
        {
            if (!showOnScreen) return;
            string line = clip == null ? status
                : string.Format("영상에서 뽑은 춤 (카메라 1대 추정) · {0} · {1:0.0} / {2:0.0}초{3}", loadedName, time, Duration,
                    play ? "" : " · 멈춤 (Space)");
            GUI.Label(new Rect(12, Screen.height - 30, Screen.width - 24, 24), line);
        }

        static string Root()
        {
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));   // 저장소 맨 위
#else
            return Application.persistentDataPath;
#endif
        }

        static string Resolve(string p) => Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(Root(), p));

        static string Newest()
        {
            string dir = Path.Combine(Root(), "data", "video3d");
            if (!Directory.Exists(dir)) return "";
            string best = "";
            DateTime bestTime = DateTime.MinValue;
            foreach (var f in Directory.GetFiles(dir, "*.csv"))
            {
                var t = File.GetLastWriteTimeUtc(f);
                if (t > bestTime) { bestTime = t; best = f; }
            }
            return best;
        }
    }
}
