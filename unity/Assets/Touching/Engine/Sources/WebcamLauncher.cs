// 웹캠 보내기 프로그램을 노트북 앱이 직접 켜고 끈다 (#241, 결정 0025 "나중에 앱이 켜 주게").
// 웹캠 2대는 따로 도는 Python 프로그램(맥 시험판 tools/webcam_send.py, Windows는 A의 ml/webcam)이 RTMW를 돌려
// 폰과 같은 Frame2D로 수신기(9870)에 넣는다. 예전에는 사람이 터미널에서 .venv로 켰다.
//
// 쓰는 법 (App): 카메라가 필요한 화면에 들어가면  WebcamLauncher.Instance.Want(true, 확인번호)  나가면  Want(false)
//   - 확인 번호가 바뀌면 다시 켠다. 프로그램이 죽으면 3초 뒤 다시 켜고, 연달아 3번 죽으면 State = Failed로 알리고 15초마다 다시 해 본다
//   - 앱을 끄면 같이 끈다. 앱이 죽어서 남은 프로그램은 다음 실행 때 pid 파일로 찾아 끈다
//   - 화면에 보여 줄 것: State · Message (마지막 출력 한 줄). 웹캠이 실제로 붙었는지는 수신기의 카메라 2 · 3번 연결로 본다
// 설정 파일 (처음 켤 때 기본값으로 만든다, JSON): 에디터 = 저장소 data/webcam.json, 빌드한 앱 = 앱 데이터 폴더 webcam.json
//   auto     false면 자동으로 켜지 않는다 (직접 터미널로 켤 때)
//   python   비우면 저장소의 .venv (맥 .venv/bin/python · Windows .venv/Scripts/python.exe)
//   script   비우면 tools/webcam_send.py (저장소 기준 상대 경로 가능)
//   args     웹캠 번호 · 렌즈 값 · 카메라 번호 등 (예: --webcam 1=kiyo2:1 --webcam 0=kiyo3:3 = 웹캠이 1 정면 · 3 오른쪽). 노트북마다 OpenCV 번호가 다르다
//   passCode true면 인사가 필요할 때 --code <확인 번호>를 붙인다
// 출력은 data/logs/webcam_launch.log (빌드 = 앱 데이터 폴더 logs/)에 남는다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Touching.Sources
{
    public class WebcamLauncher : MonoBehaviour
    {
        public enum Status { Off, Starting, Running, Failed, Disabled }

        [Serializable]
        public class Config
        {
            public bool auto = true;
            public string python = "";
            public string script = "";
            public string args = "--webcam 1=kiyo2:1 --webcam 0=kiyo3:3";
            public bool passCode = true;
        }

        [Tooltip("프로그램이 죽으면 이 시간(초) 뒤 다시 켠다")]
        public float restartSec = 3f;
        [Tooltip("이 시간(초) 안에 죽으면 '바로 죽음'으로 세고, 연달아 이만큼 죽으면 멈춘다")]
        public float quickDeathSec = 10f;
        public int maxQuickDeaths = 3;
        [Tooltip("계속 죽어서 멈춘 뒤에도 이 시간(초)마다 한 번씩 다시 켜 본다")]
        public float failedRetrySec = 15f;

        [Header("상태 (보기용)")]
        [SerializeField] Status state = Status.Off;
        [SerializeField] string message = "";

        static WebcamLauncher instance;
        /// <summary>하나만 둔다 (장면이 바뀌어도 남는다)</summary>
        public static WebcamLauncher Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = FindFirstObjectByType<WebcamLauncher>();
                    if (instance == null)
                    {
                        var go = new GameObject("웹캠 보내기 실행기 (WebcamLauncher)");
                        DontDestroyOnLoad(go);
                        instance = go.AddComponent<WebcamLauncher>();
                    }
                }
                return instance;
            }
        }

        public Status State => state;
        /// <summary>화면에 보여 줄 짧은 말 (켜는 중 · 마지막 출력 · 왜 안 되는지)</summary>
        public string Message => message;
        public bool Wanted => wanted;
        public bool IsRunning => proc != null && !SafeExited(proc);
        public Config Settings => LoadConfig();
        public static string ConfigPath => ConfigOverride ?? Path.Combine(Application.isEditor ? DataDir : Application.persistentDataPath, "webcam.json");
        /// <summary>자동 확인용: 설정 파일 자리를 바꾼다 (진짜 data/webcam.json을 건드리지 않게)</summary>
        public static string ConfigOverride;

        static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
        static string DataDir => Path.Combine(RepoRoot, "data");
        static string LogDir => Application.isEditor ? Path.Combine(DataDir, "logs") : Path.Combine(Application.persistentDataPath, "logs");
        static string PidPath => Path.Combine(LogDir, "webcam_launch.pid");

        Process proc;
        bool wanted;
        string code = "", runningCode = null;
        float restartAt = -1f, startedAt;
        int quickDeaths;
        StreamWriter log;
        readonly Queue<string> lines = new Queue<string>();
        readonly object gate = new object();
        Config config;

        void Awake()
        {
            if (instance != null && instance != this) { Destroy(this); return; }
            instance = this;
            KillLeftover();
        }

        /// <summary>
        /// 켜기 · 끄기. confirmCode = 노트북 화면의 확인 번호 (인사가 필요 없으면 빈 글). 같은 값으로 매 프레임 불러도 된다.
        /// 확인 번호가 바뀌면 다시 켠다
        /// </summary>
        public void Want(bool on, string confirmCode = "")
        {
            confirmCode = confirmCode ?? "";
            if (on == wanted && confirmCode == code) return;
            wanted = on; code = confirmCode;
            if (!on) { Stop(); state = Status.Off; message = "꺼짐"; return; }
            quickDeaths = 0;
            if (IsRunning && runningCode != code) Stop();
            if (!IsRunning) Launch();
        }

        /// <summary>실패로 멈춘 뒤 다시 시도 (설정 파일을 고친 뒤)</summary>
        public void Retry()
        {
            config = null; quickDeaths = 0;
            if (wanted) { Stop(); Launch(); }
        }

        void Update()
        {
            DrainLines();
            if (!wanted) return;
            if (proc != null && SafeExited(proc))
            {
                int exit = SafeExitCode(proc);
                bool quick = Time.unscaledTime - startedAt < quickDeathSec;
                CloseProc();
                quickDeaths = quick ? quickDeaths + 1 : 0;
                if (quickDeaths >= maxQuickDeaths)
                {
                    state = Status.Failed;
                    message = "웹캠 프로그램이 계속 꺼져요 (" + exit + ") · " + LastLine();
                    Debug.LogWarning("[웹캠 실행기] " + message + " · 기록: " + Path.Combine(LogDir, "webcam_launch.log"));
                    restartAt = Time.unscaledTime + failedRetrySec;   // 웹캠을 다시 꽂으면 저절로 살아나게 (12/17)
                    return;
                }
                state = Status.Starting;
                message = "웹캠 프로그램이 꺼져서 다시 켜요 · " + LastLine();
                restartAt = Time.unscaledTime + restartSec;
            }
            if (proc == null && restartAt > 0f && Time.unscaledTime >= restartAt) { restartAt = -1f; Launch(); }
            if (proc != null && state == Status.Starting && Time.unscaledTime - startedAt > 2f) state = Status.Running;
        }

        void OnApplicationQuit() => Stop();
        void OnDestroy() { Stop(); if (instance == this) instance = null; }

        // ───────── 켜기 · 끄기 ─────────

        void Launch()
        {
            var c = LoadConfig();
            if (!c.auto) { state = Status.Disabled; message = "자동 켜기 꺼짐 (" + ConfigPath + ")"; return; }
            string py = ResolvePython(c.python), script = Resolve(c.script, Path.Combine("tools", "webcam_send.py"));
            if (py == null) { Fail("파이썬을 못 찾음 · " + ConfigPath + "의 python에 경로를 넣어 주세요"); return; }
            if (!File.Exists(script)) { Fail("웹캠 프로그램이 없음: " + script); return; }
            string args = "-u \"" + script + "\" " + (c.args ?? "");
            if (c.passCode && code.Length > 0) args += " --code " + code;
            try
            {
                Directory.CreateDirectory(LogDir);
                if (log == null) log = new StreamWriter(Path.Combine(LogDir, "webcam_launch.log"), true, new UTF8Encoding(false)) { AutoFlush = true };
                log.WriteLine($"── {DateTime.Now:MM-dd HH:mm:ss} 켜기: {py} {args}");
                var psi = new ProcessStartInfo(py, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = Application.isEditor ? RepoRoot : Path.GetDirectoryName(script),
                };
                psi.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
                psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                p.OutputDataReceived += (_, e) => { if (e.Data != null) Enqueue(e.Data); };
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) Enqueue(e.Data); };
                if (!p.Start()) { Fail("웹캠 프로그램을 켜지 못함"); return; }
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                proc = p; runningCode = code; startedAt = Time.unscaledTime;
                File.WriteAllText(PidPath, p.Id.ToString());
                state = Status.Starting; message = "웹캠 켜는 중 (모델을 읽는 데 몇 초 걸려요)";
                Debug.Log($"[웹캠 실행기] 켬 (pid {p.Id}): {Path.GetFileName(script)} {c.args}" + (code.Length > 0 ? " · 확인 번호 " + code : ""));
            }
            catch (Exception e) { Fail("웹캠 프로그램을 켜지 못함: " + e.Message); }
        }

        void Stop()
        {
            restartAt = -1f;
            if (proc == null) return;
            try { if (!SafeExited(proc)) { proc.Kill(); proc.WaitForExit(1500); } }
            catch (Exception e) { Debug.LogWarning("[웹캠 실행기] 끄기 실패: " + e.Message); }
            log?.WriteLine($"── {DateTime.Now:MM-dd HH:mm:ss} 끔");
            CloseProc();
            try { if (File.Exists(PidPath)) File.Delete(PidPath); } catch { }
            Debug.Log("[웹캠 실행기] 끔");
        }

        void CloseProc()
        {
            try { proc?.Dispose(); } catch { }
            proc = null; runningCode = null;
        }

        void Fail(string why)
        {
            state = Status.Failed; message = why;
            Debug.LogWarning("[웹캠 실행기] " + why);
        }

        // 앱이 죽어서 남은 프로그램 (pid 파일이 가리키는 파이썬)
        static void KillLeftover()
        {
            try
            {
                if (!File.Exists(PidPath)) return;
                if (int.TryParse(File.ReadAllText(PidPath).Trim(), out int pid))
                {
                    var p = Process.GetProcessById(pid);
                    if (p != null && !p.HasExited && p.ProcessName.ToLowerInvariant().Contains("python"))
                    {
                        p.Kill();
                        Debug.Log("[웹캠 실행기] 지난번에 남은 웹캠 프로그램을 끔 (pid " + pid + ")");
                    }
                }
                File.Delete(PidPath);
            }
            catch { try { File.Delete(PidPath); } catch { } }   // 이미 없는 프로세스
        }

        static bool SafeExited(Process p) { try { return p.HasExited; } catch { return true; } }
        static int SafeExitCode(Process p) { try { return p.ExitCode; } catch { return -1; } }

        // ───────── 출력 ─────────

        void Enqueue(string line) { lock (gate) { lines.Enqueue(line); while (lines.Count > 200) lines.Dequeue(); } }

        string lastLine = "";
        void DrainLines()
        {
            lock (gate)
            {
                while (lines.Count > 0)
                {
                    string l = lines.Dequeue();
                    log?.WriteLine(l);
                    if (!string.IsNullOrWhiteSpace(l)) lastLine = l.Trim();
                }
            }
            if (state == Status.Running && lastLine.Length > 0) message = lastLine;
        }

        string LastLine() => lastLine.Length > 0 ? lastLine : "출력 없음";

        // ───────── 설정 ─────────

        Config LoadConfig()
        {
            if (config != null) return config;
            config = new Config();
            try
            {
                if (File.Exists(ConfigPath)) JsonUtility.FromJsonOverwrite(File.ReadAllText(ConfigPath), config);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
                    File.WriteAllText(ConfigPath, JsonUtility.ToJson(config, true));
                    Debug.Log("[웹캠 실행기] 설정 파일을 만들었어요 (웹캠 번호가 다르면 args를 고쳐 주세요): " + ConfigPath);
                }
            }
            catch (Exception e) { Debug.LogWarning("[웹캠 실행기] 설정 파일을 못 읽음: " + e.Message); }
            return config;
        }

        static string Resolve(string path, string fallback)
        {
            if (string.IsNullOrEmpty(path)) path = fallback;
            return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(RepoRoot, path));
        }

        static string ResolvePython(string path)
        {
            if (!string.IsNullOrEmpty(path)) { var p = Resolve(path, path); return File.Exists(p) ? p : null; }
            foreach (var rel in new[] { ".venv/bin/python", ".venv/Scripts/python.exe" })
            {
                var p = Path.Combine(RepoRoot, rel);
                if (File.Exists(p)) return p;
            }
            return null;
        }
    }
}
