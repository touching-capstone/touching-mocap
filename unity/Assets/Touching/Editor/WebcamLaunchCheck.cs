// 웹캠 자동 켜기 자동 확인 (#241): 진짜 웹캠 대신 가짜 파이썬 스크립트를 켜고 끈다.
// 켜기 · 확인 번호 넘기기 · 번호가 바뀌면 다시 켜기 · 죽으면 다시 켜기 · 계속 죽으면 멈춤 · 끄기 · 앱이 죽어 남은 프로그램 정리
// 실행 (Unity를 닫고): Unity -batchmode -projectPath unity -executeMethod Touching.EditorTools.WebcamLaunchCheck.Run -logFile -
//   → 로그의 "[웹캠 실행기 확인]" 줄, 다 통과하면 종료 코드 0
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Touching.Sources;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Touching.EditorTools
{
    public static class WebcamLaunchCheck
    {
        const string KeyOn = "Touching.WebcamLaunchCheck.On";
        const string Tag = "[웹캠 실행기 확인] ";
        static readonly List<string> fails = new List<string>();
        static int step, total, pid1;
        static double t0, mark;
        static string dir;
        static WebcamLauncher w;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Sandbox_B.unity");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) Spawn(); };
        }

        static void Spawn()
        {
            dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/results/webcam_launch_check"));
            Directory.CreateDirectory(dir);
            // 가짜 웹캠 프로그램: 받은 인자를 찍고 계속 돈다. die.txt가 있으면 바로 죽는다
            File.WriteAllText(Path.Combine(dir, "fake_webcam.py"),
                "import sys, time, os\nd = os.path.dirname(os.path.abspath(__file__))\n" +
                "if os.path.exists(os.path.join(d, 'die.txt')): print('죽음'); sys.exit(3)\n" +
                "print('인자 ' + ' '.join(sys.argv[1:]))\nwhile True:\n    time.sleep(0.2)\n");
            File.Delete(Path.Combine(dir, "die.txt"));
            WebcamLauncher.ConfigOverride = Path.Combine(dir, "webcam.json");
            File.WriteAllText(WebcamLauncher.ConfigOverride, JsonUtility.ToJson(new WebcamLauncher.Config
            {
                script = Path.Combine(dir, "fake_webcam.py"), args = "--webcam 1=kiyo1:2", passCode = true,
            }));
            w = WebcamLauncher.Instance;
            w.restartSec = 0.5f;
            t0 = EditorApplication.timeSinceStartup; step = 0; mark = 0;
        }

        static double T => EditorApplication.timeSinceStartup - t0;
        static void Next() { step++; mark = T; }
        static void Check(bool ok, string what) { total++; if (!ok) fails.Add(what); Debug.Log(Tag + (ok ? "OK   " : "실패 ") + what); }
        static int Pid() { try { return int.Parse(File.ReadAllText(Path.Combine(Application.dataPath, "../../data/logs/webcam_launch.pid")).Trim()); } catch { return -1; } }
        static bool Alive(int pid) { try { return !Process.GetProcessById(pid).HasExited; } catch { return false; } }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (T > 60) { Check(false, "시간 초과 (단계 " + step + ")"); Finish(); return; }
            if (w == null && step < 6) return;   // 6단계부터는 일부러 없앤 뒤라 기다리지 않는다
            double dt = T - mark;
            switch (step)
            {
                case 0: if (T < 1) return; w.Want(true, "1234"); Check(w.IsRunning, "카메라 화면에 들어가면 켜진다"); Next(); return;
                case 1:
                    if (dt < 3) return;
                    pid1 = Pid();
                    Check(w.State == WebcamLauncher.Status.Running && Alive(pid1), "2초 뒤 '켜짐' · 프로그램이 살아 있음 (pid " + pid1 + ")");
                    Check(w.Message.Contains("--webcam 1=kiyo1:2") && w.Message.Contains("--code 1234"), "설정의 인자 + 확인 번호를 넘긴다: " + w.Message);
                    w.Want(true, "1234");
                    Check(Pid() == pid1, "같은 값으로 다시 불러도 다시 켜지 않는다");
                    w.Want(true, "5678"); Next(); return;
                case 2:
                    if (dt < 3) return;   // '켜짐'(2초)이 돼야 메시지에 인자가 보인다
                    Check(!Alive(pid1) && w.IsRunning && w.Message.Contains("--code 5678"), "확인 번호가 바뀌면 새 번호로 다시 켠다: " + w.Message);
                    pid1 = Pid();
                    Process.GetProcessById(pid1).Kill(); Next(); return;
                case 3:
                    if (dt < 2.5) return;
                    Check(w.IsRunning && Pid() != pid1, "프로그램이 죽으면 다시 켠다 (pid " + pid1 + " → " + Pid() + ")");
                    pid1 = Pid();
                    w.Want(false);
                    Check(!Alive(pid1) && !w.IsRunning && w.State == WebcamLauncher.Status.Off, "화면을 나가면 끈다");
                    File.WriteAllText(Path.Combine(dir, "die.txt"), "");
                    w.Want(true, "1234"); Next(); return;
                case 4:
                    if (w.State != WebcamLauncher.Status.Failed) { if (dt > 15) { Check(false, "계속 죽어도 멈추지 않음 · " + w.Message); Next(); } return; }
                    Check(w.Message.Contains("죽음"), "연달아 3번 죽으면 멈추고 마지막 출력을 보여 준다: " + w.Message);
                    File.Delete(Path.Combine(dir, "die.txt"));
                    w.Retry(); Next(); return;
                case 5:
                    if (dt < 1) return;
                    Check(w.IsRunning, "다시 시도하면 켜진다");
                    pid1 = Pid();
                    Object.Destroy(w.gameObject); Next(); return;   // 앱 종료 흉내
                case 6:
                    if (dt < 1) return;
                    Check(!Alive(pid1), "앱이 끝나면 같이 끈다");
                    // 앱이 죽어서 남은 프로그램: 직접 켜 두고 pid 파일만 남긴 뒤 새 실행기
                    var p = Process.Start(new ProcessStartInfo(Path.GetFullPath(Path.Combine(Application.dataPath, "../../.venv/bin/python")), "\"" + Path.Combine(dir, "fake_webcam.py") + "\"") { UseShellExecute = false, CreateNoWindow = true });
                    pid1 = p.Id;
                    File.WriteAllText(Path.Combine(Application.dataPath, "../../data/logs/webcam_launch.pid"), pid1.ToString());
                    Next(); return;
                case 7:
                    if (dt < 1) return;
                    w = WebcamLauncher.Instance;
                    Next(); return;
                case 8:
                    if (dt < 1) return;
                    Check(!Alive(pid1), "지난번에 남은 웹캠 프로그램을 시작할 때 끈다");
                    Finish(); return;
            }
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            WebcamLauncher.ConfigOverride = null;
            Debug.Log(Tag + (fails.Count == 0 ? $"모두 통과 ({total}개)" : $"실패 {fails.Count}/{total}: " + string.Join(" / ", fails)));
            EditorApplication.Exit(fails.Count == 0 ? 0 : 1);
        }
    }
}
