using System.IO;
using UnityEditor;
using UnityEngine;

namespace Touching.Phone.Editor
{
    /// <summary>
    /// 측정용 원격 단추: 터미널(Claude)이 unity/Temp/bench_cmd.txt에 명령을 쓰면 에디터가 따라 한다.
    /// play = Play 시작 · stop = 멈춤 · shot = Game 화면을 Temp/bench_shot.png로 저장 · cams N = 카메라 수.
    /// Temp/은 git에 안 올라가고, 파일이 없으면 아무 일도 안 한다.
    /// </summary>
    [InitializeOnLoad]
    static class BenchRemote
    {
        static readonly string Dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Temp"));
        static double _next;

        static BenchRemote() => EditorApplication.update += Tick;

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup < _next) return;
            _next = EditorApplication.timeSinceStartup + 0.5;
            var path = Path.Combine(Dir, "bench_cmd.txt");
            if (!File.Exists(path)) return;
            string cmd;
            try { cmd = File.ReadAllText(path).Trim(); File.Delete(path); }
            catch { return; }

            if (cmd == "play") EditorApplication.delayCall += EditorApplication.EnterPlaymode;
            else if (cmd == "stop") EditorApplication.delayCall += EditorApplication.ExitPlaymode;
            else if (cmd == "shot") ScreenCapture.CaptureScreenshot(Path.Combine(Dir, "bench_shot.png"));
            else if (cmd.StartsWith("cams ") && int.TryParse(cmd.Substring(5), out int n))
                foreach (var b in Object.FindObjectsByType<Touching.Phone.Benchmark.WebcamRtmwBenchmark>(FindObjectsSortMode.None))
                    b.cameras = Mathf.Clamp(n, 1, 4);
            Debug.Log($"[BenchRemote] {cmd}");
        }
    }
}
