// 앱 ↔ 앱 서버 끝까지 확인 (결정 0023, 개발 도구, Unity 창 없이): 실제로 켜 둔 앱 서버에
// 가입 · 로그인 → 방 → 수업 시작 → 체크포인트 · 핀 → 수강생 연습 → 수업 기록 올리기 · 받기까지 해 본다.
// 3D 무대 2개(강사 · 수강생 흉내)에 가짜 동작을 넣고, LiveKit 대신 신호를 직접 건넨다.
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   1) 앱 서버를 시험용으로 켠다 (계정이 메모리에만 남는다):
//      ./server/gradlew -p server bootRun --args='--server.port=8099 --spring.datasource.url=jdbc:h2:mem:e2e --touching.lesson.dir=build/e2e-lessons'
//   2) <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.LessonServerCheck.Run -lessonServer http://127.0.0.1:8099 -logFile data/results/lesson_server_check.log
//   로그에서 "[서버 연결 확인]" 줄을 본다. 마지막 줄이 "통과"면 종료 코드 0, 아니면 1
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Touching.App.Lesson;
using Touching.Core;
using Touching.Remote;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class LessonServerCheck
    {
        const string KeyOn = "Touching.LessonServerCheck.On", KeyUrl = "Touching.LessonServerCheck.Url";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        const string Tag = "[서버 연결 확인] ";
        static LessonStage teacher, student;
        static readonly LessonSignal sig = new LessonSignal(), got = new LessonSignal();
        static readonly byte[] buf = new byte[LessonSignalCodec.Size];
        static readonly List<string> fails = new List<string>();
        static readonly List<byte[]> pinPackets = new List<byte[]>();
        static int total;
        static double t0;
        static bool done;

        public static void Run()
        {
            var a = Environment.GetCommandLineArgs();
            string url = "http://127.0.0.1:8099";
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-lessonServer") url = a[i + 1];
            SessionState.SetString(KeyUrl, url);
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
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            if (prefab == null) { Debug.LogError(Tag + "무대 프리팹이 없음"); Finish(); return; }
            teacher = UnityEngine.Object.Instantiate(prefab, new Vector3(300f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            student = UnityEngine.Object.Instantiate(prefab, new Vector3(340f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            foreach (var av in new[] { teacher.myAvatar, teacher.peerAvatar, student.myAvatar, student.peerAvatar })
            {
                var fake = new GameObject("가짜 동작 (서버 연결 확인)").AddComponent<FakePoseSource>();
                fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;
                fake.target = av;
            }
            teacher.SetRole(true); student.SetRole(false);
            t0 = EditorApplication.timeSinceStartup;
            Flow();
        }

        static void Check(bool ok, string what)
        {
            total++;
            Debug.Log(Tag + (ok ? "OK   " : "실패 ") + what);
            if (!ok) fails.Add(what);
        }

        // 강사 → 수강생: 레슨 신호와 핀 패킷 (LiveKit 흉내)
        static void Tick()
        {
            if (!EditorApplication.isPlaying || teacher == null || student == null || done) return;
            if (EditorApplication.timeSinceStartup - t0 > 120) { Check(false, "시간 초과"); Finish(); return; }
            if (teacher.PollSignal(sig))
            {
                LessonSignalCodec.Encode(sig, buf);
                if (LessonSignalCodec.TryDecode(buf, buf.Length, got)) student.ApplySignal(got);
            }
            foreach (var p in pinPackets) student.Record.ApplyPinPacket(p, p.Length);
            pinPackets.Clear();
        }

        static async void Flow()
        {
            try { await Steps(); }
            catch (Exception e) { Check(false, "예외: " + e); }
            Debug.Log(Tag + (fails.Count == 0 ? $"통과 ({total}개)" : "실패 " + fails.Count + "개: " + string.Join(" / ", fails)));
            Finish();
        }

        static async Task Steps()
        {
            string url = SessionState.GetString(KeyUrl, "http://127.0.0.1:8099");
            string stamp = (DateTime.UtcNow.Ticks % 100000000).ToString();
            var ta = new LessonApi { BaseUrl = url }; var sa = new LessonApi { BaseUrl = url }; var oa = new LessonApi { BaseUrl = url };
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/results/lesson_server_check"));

            Check(await ta.Signup("t" + stamp, "password-1") && await ta.Login("t" + stamp, "password-1"), "강사 가입 · 로그인 (" + url + ")" + (ta.LastError.Length > 0 ? " · " + ta.LastError : ""));
            if (!ta.IsLoggedIn) return;
            Check(await sa.Signup("s" + stamp, "password-1") && await sa.Login("s" + stamp, "password-1"), "수강생 가입 · 로그인");
            Check(await oa.Signup("o" + stamp, "password-1") && await oa.Login("o" + stamp, "password-1"), "다른 사람 가입 · 로그인");
            Check(!await new LessonApi { BaseUrl = url }.Login("t" + stamp, "wrong-password"), "틀린 비밀번호는 거절");
            var room = await ta.CreateRoom();
            Check(room != null && room.code != null && room.code.Length == 6, "방 만들기 → 코드 " + (room != null ? room.code : "없음"));
            if (room == null) return;

            Check(await sa.CurrentLesson(room.code) == null && sa.LastError.Contains("아직"), "수업 전에는 지금 수업이 없음 (\"" + sa.LastError + "\")");
            Check(await sa.StartLesson(room.code) == null, "수강생은 수업을 시작할 수 없음 (\"" + sa.LastError + "\")");

            var ts = teacher.gameObject.AddComponent<LessonSync>(); ts.stage = teacher; ts.api = ta;
            var ss = student.gameObject.AddComponent<LessonSync>(); ss.stage = student; ss.api = sa;
            await Task.Delay(1000);
            teacher.Record.Begin(Path.Combine(root, "teacher")); student.Record.Begin(Path.Combine(root, "student"));
            Check(await ts.Begin(room.code, "자동 확인 수업") && ts.Lesson.IsTeacher, "강사: 수업 시작 · " + ts.status);
            Check(await ss.Begin(room.code) && !ss.Lesson.IsTeacher && ss.lessonId == ts.lessonId, "수강생: 방 코드로 지금 수업을 찾음 (같은 수업 번호 " + ss.lessonId + ")");
            long id = ts.lessonId;
            teacher.Record.OnPinPacket += b => pinPackets.Add(b);

            await Task.Delay(1500);
            teacher.Record.StartCheckpoint(0, false);
            await Task.Delay(3500);
            var cp = teacher.Record.StopCheckpoint();
            await Task.Delay(1000);
            Check(cp != null && ts.saved == 1 && ts.failed == 0, $"체크포인트 1을 서버에 남김 ({(cp != null ? cp.Length : 0f):0.0}초)" + (ts.failed > 0 ? " · " + ts.status : ""));

            teacher.ViewCheckpoint(1);
            await Task.Delay(1000);
            teacher.Record.Pause();
            await Task.Delay(500);
            var p = teacher.peerAvatar.Shown.Xyz;
            int e = Joints17.RElbow * 3;
            bool moved = teacher.Record.MovePin(Joints17.RWrist, new Vector3(p[e], p[e + 1] + 1f, p[e + 2]));
            await Task.Delay(1000);
            Check(moved && ts.saved == 2 && ts.failed == 0, "핀을 서버에 남김" + (ts.failed > 0 ? " · " + ts.status : ""));

            teacher.Record.SetLoop(0.5f, 2f); teacher.Record.Play(1f);
            await Task.Delay(4500);
            Check(student.Record.Loops >= 2 && ss.saved >= 1 && ss.failed == 0, $"수강생: 되풀이한 바퀴 수를 서버에 남김 ({student.Record.Loops}바퀴, {ss.saved}번 보냄)" + (ss.failed > 0 ? " · " + ss.status : ""));

            teacher.CloseCheckpoint();
            await Task.Delay(500);
            string peerFile = teacher.Record.PeerPath;
            Check(await ss.Finish(), "수강생: 수업 끝");
            Check(await ts.Finish(), "강사: 기록 파일 2개 올리고 수업 끝 · " + ts.status);

            var d = await sa.GetLesson(id);
            Check(d != null && d.lesson != null && !string.IsNullOrEmpty(d.lesson.endedAt) && d.recordings != null && d.recordings.Length == 2,
                "수강생이 끝난 수업을 다시 봄: 기록 " + (d != null && d.recordings != null ? d.recordings.Length : 0) + "개" + (d == null ? " · " + sa.LastError : ""));
            if (d != null && d.checkpoints != null && d.checkpoints.Length == 1)
            {
                var c = d.checkpoints[0];
                Check(c.number == 1 && Mathf.Abs((c.endSec - c.startSec) - cp.Length) < 0.01f, $"서버의 체크포인트 길이가 같음 ({c.endSec - c.startSec:0.00}초)");
                Check(c.pins != null && c.pins.Length == 1 && c.pins[0].joints.Length == 1 && c.pins[0].joints[0] == Joints17.RWrist && c.pins[0].xyz.Length == 3, "서버의 핀: 오른손목 하나");
                Check(c.practice != null && c.practice.loops >= 1 && Mathf.Abs(c.practice.fromSec - 0.5f) < 0.01f, $"서버의 내 연습: {(c.practice != null ? c.practice.loops : 0)}바퀴 · 구간 0.5 ~ 2초");
            }
            else Check(false, "서버의 체크포인트가 1개가 아님");
            if (d != null && d.recordings != null)
                foreach (var r in d.recordings) Check(r.frames > 100 && r.poseVersion == PoseCodec.Version, $"서버의 기록 {r.who}: {r.frames}칸 · {r.bytes / 1024}KB · 자세 형식 {r.poseVersion}판");

            string back = Path.Combine(root, "downloaded_student.tpl");
            bool got = await sa.DownloadRecording(id, "student", back);
            Check(got && File.Exists(back) && Same(back, peerFile), "수강생이 받은 기록 파일이 강사가 올린 것과 바이트까지 같음");
            if (got)
                using (var fs = File.OpenRead(back))
                {
                    var track = PoseLogReader.Read(fs, cp.StartSec, cp.EndSec);
                    Check(track != null && track.Count > 50, $"받은 파일에서 체크포인트 구간을 읽음 ({(track != null ? track.Count : 0)}칸)");
                }

            Check(await oa.GetLesson(id) == null && oa.LastError.Length > 0, "다른 사람은 이 수업을 못 봄 (\"" + oa.LastError + "\")");
            var mine = await sa.MyLessons();
            Check(mine != null && mine.Length == 1 && mine[0].id == id && !mine[0].IsTeacher, "수강생의 수업 목록에 이 수업이 있음");
            Check(await new LessonApi { BaseUrl = "http://127.0.0.1:9" }.Login("a", "b") == false, "서버가 없으면 이유를 알려 줌");
        }

        static bool Same(string a, string b)
        {
            if (!File.Exists(a) || !File.Exists(b)) return false;
            byte[] x = File.ReadAllBytes(a), y = File.ReadAllBytes(b);
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        static void Finish()
        {
            if (done) return;
            done = true;
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(fails.Count == 0 && total > 0 ? 0 : 1);
        }
    }
}
