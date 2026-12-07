// fps 기록기 (12/8 시연 중 "시간이 갈수록 느려짐" 찾기, B 개발 도구): 1초마다 한 줄씩 CSV로 남긴다.
// 에디터에서만, 그리고 data/logs/fpslog.on 파일이 있을 때만 켜진다 → 빌드 앱 · 평소 Play에는 영향 없음.
// 결과: data/logs/unity_<시각>.csv (git 제외). 시각은 유닉스 초라 tools/webcam_send.py 기록과 맞춰 볼 수 있다.
//
// 칸: 화면 fps · 가장 길었던 한 장(ms) · 메모리(MB) · 장면 · 3D fps · 쓴 카메라 수 · 몸 점 수 · 카메라 1~4마다 받은 fps / 빠짐 / 늦어 버림 / 지연 / 사람
#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using Touching.Triangulate;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace Touching.Sources
{
    sealed class FpsLog : MonoBehaviour
    {
        const int Cams = 4;
        StreamWriter w;
        PhoneMocap mocap;
        PhoneReceiverView view;
        float tNext, worst;
        int frames;
        PhoneCamStatus st;
        readonly uint[] lateBase = new uint[Cams + 1];
        readonly StringBuilder sb = new StringBuilder(512);

        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Start0()
        {
            if (!File.Exists(Path.Combine(Root, "data", "logs", "fpslog.on"))) return;
            var go = new GameObject("FpsLog (기록)") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<FpsLog>();
        }

        void Awake()
        {
            string dir = Path.Combine(Root, "data", "logs");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "unity_" + DateTime.Now.ToString("MMdd_HHmmss") + ".csv");
            w = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
            sb.Append("t,screen_fps,worst_ms,mono_mb,alloc_mb,scene,mocap_fps,cams_used,body_points");
            for (int c = 1; c <= Cams; c++) sb.Append($",c{c}_fps,c{c}_lost,c{c}_late,c{c}_lat_ms,c{c}_person");
            w.WriteLine(sb.ToString());
            tNext = Time.realtimeSinceStartup + 1f;
            Debug.Log("[fps 기록] " + path);
        }

        void Update()
        {
            frames++;
            worst = Mathf.Max(worst, Time.unscaledDeltaTime);
            float now = Time.realtimeSinceStartup;
            if (now < tNext) return;
            float span = now - (tNext - 1f);
            tNext = now + 1f;

            if (mocap == null) mocap = FindFirstObjectByType<PhoneMocap>();
            if (view == null) view = FindFirstObjectByType<PhoneReceiverView>();
            var ci = CultureInfo.InvariantCulture;
            sb.Clear();
            sb.Append((DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0).ToString("F3", ci)).Append(',')
              .Append((frames / span).ToString("F1", ci)).Append(',')
              .Append((worst * 1000f).ToString("F0", ci)).Append(',')
              .Append((Profiler.GetMonoUsedSizeLong() / 1048576.0).ToString("F0", ci)).Append(',')
              .Append((Profiler.GetTotalAllocatedMemoryLong() / 1048576.0).ToString("F0", ci)).Append(',')
              .Append(SceneManager.GetActiveScene().name).Append(',');
            if (mocap != null) sb.Append(mocap.fps.ToString("F1", ci)).Append(',').Append(mocap.cameras).Append(',').Append(mocap.bodyPoints);
            else sb.Append(",,");
            var rx = view != null ? view.Receiver : null;
            for (int c = 1; c <= Cams; c++)
            {
                if (rx == null) { sb.Append(",,,,,"); continue; }
                rx.GetStatus(c, ref st);
                if (!st.Seen) { sb.Append(",,,,,"); continue; }
                uint late = st.Late - lateBase[c]; lateBase[c] = st.Late;
                sb.Append(',').Append(st.Fps.ToString("F1", ci))
                  .Append(',').Append(st.LostLastSec)
                  .Append(',').Append(late)
                  .Append(',').Append(st.LatencyAvgMs.ToString("F0", ci))
                  .Append(',').Append(st.PersonFound ? 1 : 0);
            }
            w.WriteLine(sb.ToString());
            frames = 0; worst = 0f;
        }

        void OnDestroy() { w?.Dispose(); w = null; }
    }
}
#endif
