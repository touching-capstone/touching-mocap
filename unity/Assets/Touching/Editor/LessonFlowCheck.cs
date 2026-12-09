// 수정안 5 수업 흐름 자동 확인 (12/9): 3·2·1 체크포인트 · 따라 추기(강사 녹화 + 수강생 실시간) · 준비 1초 · 시도 기록 · 동시 멈춤 · 혼자 모드.
// 무대 2개(강사 · 수강생)를 레슨 신호로 이어서 Play 안에서 돌린다. 가짜 동작(FakePoseSource)을 쓴다.
// 실행 (Unity를 닫고): Unity -batchmode -projectPath unity -executeMethod Touching.EditorTools.LessonFlowCheck.Run -logFile -
//   → 로그의 "[수업 흐름 확인]" 줄, 다 통과하면 종료 코드 0
using System.Collections.Generic;
using System.IO;
using Touching.Core;
using Touching.Remote;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class LessonFlowCheck
    {
        const string KeyOn = "Touching.LessonFlowCheck.On";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        const string Tag = "[수업 흐름 확인] ";
        static LessonStage teacher, student;
        static readonly LessonSignal sig = new LessonSignal(), got = new LessonSignal();
        static readonly byte[] buf = new byte[LessonSignalCodec.Size];
        static readonly List<string> fails = new List<string>();
        static double t0;
        static int step, total;
        static float mark;
        static string dirA, dirB;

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
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            if (prefab == null) { Debug.LogError(Tag + "무대 프리팹이 없음"); Finish(); return; }
            teacher = Object.Instantiate(prefab, new Vector3(300f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            student = Object.Instantiate(prefab, new Vector3(340f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            foreach (var a in new[] { teacher.myAvatar, teacher.peerAvatar, student.myAvatar, student.peerAvatar })
            {
                var fake = new GameObject("가짜 동작 (수업 흐름 확인)").AddComponent<FakePoseSource>();
                fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;
                fake.target = a;
            }
            teacher.SetRole(true); student.SetRole(false);
            teacher.Record.countdownSec = 1f; student.Record.countdownSec = 1f;
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/results/lesson_flow_check"));
            dirA = Path.Combine(root, "teacher"); dirB = Path.Combine(root, "student");
            t0 = EditorApplication.timeSinceStartup;
            step = 0; mark = 0f;

            // 레슨 신호 3판: 시도 번호 · 준비(음수 자리) · 음악 자리
            var x = new LessonSignal { Seq = 3, InCheckpoint = true, CheckpointNo = 2, CheckpointPos = -0.6f, Attempt = 4, Playing = true, Speed = 1f };
            var b = LessonSignalCodec.Encode(x); var y = new LessonSignal();
            Check(LessonSignalCodec.TryDecode(b, b.Length, y) && y.InCheckpoint && y.Attempt == 4 && Mathf.Abs(y.CheckpointPos + 0.6f) < 1e-5f && b.Length == 32, "레슨 신호 3판: 시도 번호 · 준비 중 음수 자리 왕복");
            var m = new LessonSignal { Seq = 4, Marking = true, CheckpointNo = 3, MusicStart = 21.5f };
            b = LessonSignalCodec.Encode(m);
            Check(LessonSignalCodec.TryDecode(b, b.Length, y) && y.Marking && !y.InCheckpoint && Mathf.Abs(y.MusicStart - 21.5f) < 1e-5f, "레슨 신호 3판: 녹화 중 음악 자리 왕복");
            b[1] = 2;
            Check(!LessonSignalCodec.TryDecode(b, b.Length, y), "옛 형식(2판) 레슨 신호는 받지 않음 (노트북 2대 같은 빌드)");
        }

        static float T => (float)(EditorApplication.timeSinceStartup - t0);

        static void Check(bool ok, string what)
        {
            total++;
            if (!ok) fails.Add(what);
            Debug.Log(Tag + (ok ? "OK   " : "실패 ") + what);
        }

        static void Next() { step++; mark = T; }

        static void Relay()
        {
            if (teacher.PollSignal(sig))
            {
                LessonSignalCodec.Encode(sig, buf);
                if (LessonSignalCodec.TryDecode(buf, buf.Length, got)) student.ApplySignal(got);
            }
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || teacher == null || student == null) return;
            if (T > 90f) { Check(false, "시간 초과 (단계 " + step + ")"); Finish(); return; }
            Relay();
            var tr = teacher.Record; var sr = student.Record;
            float dt = T - mark;
            switch (step)
            {
                case 0:
                    if (T < 1.5f) return;
                    Check(tr.Begin(dirA) && sr.Begin(dirB), "수업 기록 시작");
                    Next(); return;
                case 1:
                    if (dt < 1f) return;
                    Check(tr.StartCheckpoint() && tr.IsCountingDown && !tr.IsMarking, "강사 Space: 바로 시작하지 않고 3·2·1을 센다");
                    Check(teacher.LessonLine.Contains("녹화 준비"), "3D 칸 글: " + teacher.LessonLine);
                    Next(); return;
                case 2:
                    if (dt < 1.3f) return;
                    Check(tr.IsMarking && tr.MarkingNumber == 1, "세고 나면 체크포인트 1 녹화 시작");
                    Check(sr.IsMarking && sr.MarkingNumber == 1, "수강생 화면도 같이 녹화 중 (신호)");
                    Check(tr.Marking != null && sr.Marking != null && Mathf.Abs(tr.Marking.MusicStart - sr.Marking.MusicStart) < 0.01f, "음악 자리가 양쪽 같다 (" + (tr.Marking != null ? tr.Marking.MusicStart : -1f) + "초)");
                    Next(); return;
                case 3:
                    if (dt < 3f) return;
                    var c = tr.StopCheckpoint();
                    Check(c != null && c.Length > 2.5f, "강사 Space: 체크포인트 1 끝 (" + (c != null ? c.Length : 0f).ToString("0.0") + "초)");
                    Next(); return;
                case 4:
                    if (dt < 0.3f) return;
                    Check(sr.Checkpoints.Count == 1 && !sr.IsMarking, "수강생 화면에 체크포인트 1이 바로 뜬다");
                    Check(teacher.ViewCheckpoint(1), "강사: 체크포인트 1 따라 추기 열기");
                    tr.Play(1f);
                    Check(tr.InPreRoll && tr.Attempt == 1, "재생하면 준비 1초부터 (시도 1)");
                    Next(); return;
                case 5:
                    if (dt < 0.5f) return;
                    Check(student.InCheckpoint && sr.Viewing.Number == 1 && sr.Attempt == 1, "수강생 화면도 체크포인트 1 · 시도 1 (신호)");
                    Check(teacher.myAvatar.IsRecorded && !teacher.peerAvatar.IsRecorded, "강사 화면: 강사 = 녹화, 수강생 = 실시간");
                    Check(student.peerAvatar.IsRecorded && !student.myAvatar.IsRecorded, "수강생 화면: 강사 = 녹화, 나 = 실시간");
                    Check(tr.DiffCount <= tr.diffShowMax && sr.DiffCount <= sr.diffShowMax, "빨간 관절은 한 번에 " + tr.diffShowMax + "개까지 (지금 " + tr.DiffCount + " · " + sr.DiffCount + ")");
                    Next(); return;
                case 6:
                    if (!tr.AttemptDone) { if (dt > 8f) { Check(false, "시도 1이 끝나지 않음"); Next(); } return; }
                    Check(!tr.Playing && tr.AllAttempts.Count == 1, "끝까지 가면 멈추고 시도 1이 남는다");
                    Check(tr.FrequentLine(1).Length > 0, "강사: " + tr.FrequentLine(1));
                    Check(tr.ShowHeat, "시도가 끝나면 자주 틀린 곳을 몸에 보인다");
                    Next(); return;
                case 7:
                    if (dt < 0.6f) return;
                    Check(sr.AttemptDone && sr.AllAttempts.Count == 1, "수강생도 시도 1이 끝나 남았다 · " + sr.FrequentLine(1));
                    tr.Play(1f);
                    Check(tr.Attempt == 2 && tr.InPreRoll, "다시 재생 = 시도 2, 준비부터");
                    Next(); return;
                case 8:
                    if (dt < 2f) return;
                    Check(sr.Attempt == 2 && sr.Playing, "수강생도 시도 2 (신호)");
                    tr.Pause();
                    Next(); return;
                case 9:
                    if (dt < 0.5f) return;
                    Check(!sr.Playing && Mathf.Abs(sr.Position - tr.Position) < 0.05f, $"강사가 멈추면 수강생도 같은 자리에서 멈춘다 ({tr.Position:0.00} / {sr.Position:0.00}초)");
                    Check(!student.myAvatar.IsRecorded, "멈춘 동안 수강생은 실시간 그대로 (강사 자세에 몸을 맞춰 본다)");
                    tr.Close(); tr.End(); sr.End();
                    Next(); return;
                case 10:
                    if (dt < 0.5f) return;
                    Check(student.StartSolo(dirA), "혼자 모드: 강사 폴더의 체크포인트를 연다");
                    Next(); return;
                case 11:
                    if (dt < 0.5f) return;
                    var r = student.Record;
                    Check(r.Solo && r.IsViewing && !r.Playing, "혼자 모드: 체크포인트 1을 열고 멈춰서 기다린다");
                    Check(student.peerAvatar.IsRecorded && student.PeerVisible, "혼자 모드: 강사 녹화가 보인다");
                    r.Play(1f);
                    Next(); return;
                case 12:
                    var rr = student.Record;
                    if (!rr.AttemptDone) { if (dt > 8f) { Check(false, "혼자 모드 시도가 끝나지 않음"); Next(); } return; }
                    Check(rr.AllAttempts.Count == 1, "혼자 모드: 시도 1 · " + rr.FrequentLine(rr.Viewing.Number));
                    Check(student.LessonLine.Contains("혼자 연습"), "3D 칸 글: " + student.LessonLine);
                    student.StopSolo();
                    Next(); return;
                default:
                    Debug.Log(Tag + (fails.Count == 0 ? $"통과 {total}개" : $"실패 {fails.Count}개: " + string.Join(" / ", fails)));
                    Finish(); return;
            }
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(fails.Count == 0 && total > 0 ? 0 : 1);
        }
    }
}
