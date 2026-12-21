// 수업 기록 · 체크포인트 · 다른 곳 · 핀(결정 0023) 자동 확인 (개발 도구, Unity 창 없이)
// 3D 무대 2개(강사 · 수강생 흉내)에 가짜 동작을 넣고, 강사 쪽에서 순서대로 눌러 보며 수강생 쪽이 신호로 따라오는지 본다
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.LessonRecordCheck.Run -logFile data/results/lesson_check.log
//   로그에서 "[수업 기록 확인]" 줄을 본다. 마지막 줄이 "통과"면 종료 코드 0, 아니면 1
//   기록 파일은 data/results/lesson_check/ 에 남는다 (git 제외)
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
    public static class LessonRecordCheck
    {
        const string KeyOn = "Touching.LessonRecordCheck.On";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        const string Tag = "[수업 기록 확인] ";
        static LessonStage teacher, student;
        static readonly LessonSignal sig = new LessonSignal(), got = new LessonSignal();
        static readonly byte[] buf = new byte[LessonSignalCodec.Size];
        static readonly List<string> fails = new List<string>();
        static readonly List<byte[]> pinPackets = new List<byte[]>();
        static double t0;
        static int step, total;
        static float mark, frozenAt;
        static int pinSent;
        static float[] frozen;
        static string dirA, dirB;
        static bool dragDone;
        static int studentPinsIn;
        static Vector2 dragMouse;

        static Vector2 StagePx(Vector3 world)
        {
            var cam = teacher.viewCamera; var orbit = teacher.Orbit;
            Rect vp = orbit != null ? orbit.viewport : new Rect(0f, 0f, 1f, 1f);
            var v = cam.WorldToViewportPoint(world);
            return new Vector2((vp.x + v.x * vp.width) * Screen.width, (vp.y + v.y * vp.height) * Screen.height);
        }

        // 화면에서 끌기 (LessonStage.BeginPinDrag · DragPin · EndPinDrag): 수강생 캐릭터의 오른손목을 잡아 팔꿈치 바로 위(화면 위쪽)로 끈다 → 손목이 그 자리로 (팔 전체 IK)
        static void DragCheck()
        {
            var cam = teacher.viewCamera;
            var orbit = teacher.Orbit;
            if (cam == null) { Check(false, "핀 끌기: 무대 카메라가 없음"); return; }
            Rect vp = orbit != null ? orbit.viewport : new Rect(0f, 0f, 1f, 1f);
            float pw = vp.width * Screen.width, ph = vp.height * Screen.height;
            Vector2 ToPx(Vector3 world) { var v = cam.WorldToViewportPoint(world); return new Vector2(vp.x * Screen.width + v.x * pw, vp.y * Screen.height + v.y * ph); }
            if (!teacher.JointPosition(true, Joints17.RWrist, out Vector3 w) || !teacher.JointPosition(true, Joints17.RElbow, out Vector3 e)) { Check(false, "핀 끌기: 캐릭터 관절 자리를 못 구함"); return; }
            Check(teacher.CanGrabPin, "핀 끌기: 강사 · 보는 중 · 멈춤이면 잡을 수 있음");
            Check(!teacher.BeginPinDrag(ToPx(teacher.myAvatar.transform.position + Vector3.up * 50f)), "핀 끌기: 빈 곳을 누르면 잡지 않음 (돌려 보기로)");
            bool grabbed = teacher.BeginPinDrag(ToPx(w));
            Check(grabbed && teacher.PinJoint == Joints17.RWrist, $"핀 끌기: 오른손목을 잡음 (화면 {Screen.width}×{Screen.height}, 잡은 관절 {teacher.PinJoint})");
            if (!grabbed) return;
            var target = e + cam.transform.up * (w - e).magnitude;
            teacher.DragPin(ToPx(Vector3.Lerp(w, target, 0.5f)));
            dragMouse = ToPx(target);
            teacher.EndPinDrag(dragMouse);
            var pin = teacher.Record.ActivePin;
            Check(!teacher.PinDragging && pin != null && pin.Has(Joints17.RWrist) && pin.Has(Joints17.LWrist), "핀 끌기: 놓으면 같은 순간의 핀에 오른손목이 더해짐");
        }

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
                var fake = new GameObject("가짜 동작 (수업 기록 확인)").AddComponent<FakePoseSource>();
                fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;
                fake.target = a;
            }
            teacher.SetRole(true); student.SetRole(false);
            foreach (var st in new[] { teacher, student })   // 이 확인은 예전 보기(둘 다 녹화 · 핀 · 되풀이)를 본다. 수정안 5 따라 추기는 LessonFlowCheck
            { var r = st.Record; r.followLive = false; r.preRollSec = 0f; r.autoRepeat = true; r.countdownSec = 0f; r.diffShowMax = 99; r.diffHoldSec = 0f; }
            dragDone = false; studentPinsIn = 0;
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/results/lesson_check"));
            dirA = Path.Combine(root, "teacher"); dirB = Path.Combine(root, "student");
            t0 = EditorApplication.timeSinceStartup;
            PureChecks();
        }

        static float T => (float)(EditorApplication.timeSinceStartup - t0);

        static void Check(bool ok, string what)
        {
            total++;
            Debug.Log(Tag + (ok ? "OK   " : "실패 ") + what);
            if (!ok) fails.Add(what);
        }

        static void Next() { step++; mark = T; }

        // 강사 → 수강생: 레슨 신호와 핀 패킷을 바이트로 바꿔 건넨다 (LiveKit 흉내)
        static void Relay()
        {
            if (teacher.PollSignal(sig))
            {
                LessonSignalCodec.Encode(sig, buf);
                if (LessonSignalCodec.TryDecode(buf, buf.Length, got)) student.ApplySignal(got);
            }
            foreach (var p in pinPackets)
            {
                bool ok = student.Record.ApplyPinPacket(p, p.Length);
                bool dec = PinCodec.TryDecode(p, p.Length, out int no, new Pin(), out bool rm);
                Debug.Log(Tag + $"(핀 전달) 길이 {p.Length} · 풀림 {dec} · 번호 {no} · 지움 {rm} · 반영 {ok} · 수강생 체크포인트 {student.Record.Checkpoints.Count}개");
            }
            pinPackets.Clear();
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
                    Check(tr.Begin(dirA) && sr.Begin(dirB) && tr.IsRecording && sr.IsRecording, "수업 기록 시작 (강사 · 수강생 폴더 따로)");
                    tr.OnPinPacket += b => { pinPackets.Add(b); pinSent++; };
                    sr.OnPinPacket += b => { if (tr.ApplyPinPacket(b, b.Length)) studentPinsIn++; };   // 12/4: 수강생도 핀을 고친다 → 강사에게
                    Next(); return;
                case 1:
                    if (dt < 1.5f) return;
                    Check(tr.StartCheckpoint(0, false) && tr.IsMarking && tr.MarkingNumber == 1, "강사: 체크포인트 시작 → 1번");
                    Next(); return;
                case 2:
                    if (dt < 0.6f) return;
                    Check(sr.IsMarking && sr.MarkingNumber == 1, "신호: 수강생 쪽도 1번을 남기기 시작");
                    Check(!teacher.ViewCheckpoint(1), "남기는 중에는 체크포인트 보기가 안 됨");
                    Next(); return;
                case 3:
                    if (dt < 3.4f) return;
                    {
                        var c = tr.StopCheckpoint();
                        Check(c != null && Mathf.Abs(c.Length - 4f) < 0.3f && tr.Checkpoints.Count == 1, $"강사: 정지 → 길이 {(c != null ? c.Length : 0f):0.00}초 (4초쯤)");
                    }
                    Next(); return;
                case 4:
                    if (dt < 0.6f) return;
                    {
                        var c = sr.Find(1);
                        Check(!sr.IsMarking && c != null && Mathf.Abs(c.Length - 4f) < 0.4f, $"신호: 수강생 쪽에도 1번이 남음 (길이 {(c != null ? c.Length : 0f):0.00}초)");
                        Check(tr.StartCheckpoint(0, false) && tr.StopCheckpoint() == null && tr.Checkpoints.Count == 1, "너무 짧게 누른 것은 남기지 않음");
                        Check(teacher.ViewCheckpoint(1) && teacher.InCheckpoint, "강사: 1번 보기");
                    }
                    Next(); return;
                case 5:
                    if (dt < 1.0f) return;
                    Check(teacher.peerAvatar.IsRecorded && teacher.myAvatar.IsRecorded, "강사 화면: 상대도 나도 녹화 (멈춤 · 0.5×가 둘 다에)");
                    Check(student.InCheckpoint && sr.Viewing.Number == 1 && student.peerAvatar.IsRecorded, "신호: 수강생 쪽도 1번을 봄");
                    Check(Mathf.Abs(tr.Position - sr.Position) < 0.35f, $"보는 자리가 비슷함 (강사 {tr.Position:0.00} · 수강생 {sr.Position:0.00}초)");
                    {
                        ushort seq = teacher.myAvatar.Current.Seq;
                        tr.Pause();
                        frozenAt = tr.Position; frozen = (float[])teacher.peerAvatar.Shown.Xyz.Clone();
                        Check(seq != 0 || teacher.myAvatar.Received > 0, "보는 중에도 내 실시간 자세는 계속 들어옴");
                    }
                    Next(); return;
                case 6:
                    if (dt < 0.8f) return;
                    Check(!tr.Playing && Mathf.Abs(tr.Position - frozenAt) < 1e-4f && Diff(frozen, teacher.peerAvatar.Shown.Xyz) < 1e-5f, "멈추면 녹화 쪽 자세가 그대로");
                    Check(!sr.Playing && Mathf.Abs(sr.Position - tr.Position) < 0.05f, $"신호: 수강생 쪽도 같은 자리에서 멈춤 ({sr.Position:0.00}초)");
                    {
                        // 수강생(= 강사 쪽의 상대 녹화)의 왼손목을 몸 앞쪽으로 잡아 뺀다 (가짜 동작의 팔은 몸 옆 평면에서만 움직여서, 앞쪽은 언제나 90도쯤 다르다)
                        var p = teacher.peerAvatar.Shown.Xyz;
                        int w = Joints17.LWrist * 3, e = Joints17.LElbow * 3, ls = Joints17.LShoulder * 3, rs = Joints17.RShoulder * 3;
                        var fwd = new Vector3(-(p[ls + 2] - p[rs + 2]), 0f, p[ls] - p[rs]).normalized;
                        float before = Mathf.Sqrt(Sq(p[w] - p[e]) + Sq(p[w + 1] - p[e + 1]) + Sq(p[w + 2] - p[e + 2]));
                        bool moved = tr.MovePin(Joints17.LWrist, new Vector3(p[e], p[e + 1], p[e + 2]) + fwd);
                        var pin = tr.ActivePin;
                        Check(moved && pin != null && pin.Has(Joints17.LWrist) && tr.Viewing.Pins.Count == 1, "강사: 왼손목을 잡아 옮김 → 그 순간의 핀");
                        var arm = pin == null ? Vector3.zero : new Vector3(pin.Xyz[w] - p[e], pin.Xyz[w + 1] - p[e + 1], pin.Xyz[w + 2] - p[e + 2]);
                        float after = arm.magnitude;
                        Check(pin != null && Mathf.Abs(after - before) < 1e-3f && Vector3.Dot(arm.normalized, fwd) > 0.99f, $"아래팔 길이는 그대로 ({before:0.000} → {after:0.000}m), 손목은 끈 쪽으로");
                        Check(!tr.MovePin(Joints17.Root, Vector3.zero), "골반처럼 못 옮기는 관절은 거절");
                    }
                    Next(); return;
                case 7:
                    if (dt < 0.6f) return;
                    {
                        var c = sr.Find(1);
                        Check(c != null && c.Pins.Count == 1 && sr.ActivePin != null && sr.ActivePin.Has(Joints17.LWrist),
                            $"핀 패킷: 수강생 쪽에도 같은 핀 (핀 {(c != null ? c.Pins.Count : -1)}개 · 보낸 패킷 {pinSent}개 · 자리 {sr.Position:0.00} · 핀 자리 {(c != null && c.Pins.Count > 0 ? c.Pins[0].AtSec : -1f):0.00})");
                        int w = Joints17.LWrist * 3;
                        Check(Mathf.Abs(teacher.peerAvatar.Shown.Xyz[w + 1] - tr.ActivePin.Xyz[w + 1]) < 1e-4f, "강사 화면: 멈춘 동안 수강생 캐릭터가 잡아 준 자세로 보임");
                        Check(sr.DiffCount > 0 && (sr.DiffMask & (1 << 5)) != 0, $"수강생: 왼쪽 아래팔이 다른 곳으로 뜸 (다른 뼈 {sr.DiffCount}개, {sr.DiffWorstDeg:0}°)");
                        DragCheck();
                    }
                    Next(); return;
                case 8:
                    if (!dragDone)
                    {
                        if (dt < 0.4f) return;
                        // 리타게팅: 놓은 뒤 화면의 수강생 캐릭터 오른손목이 팔꿈치 바로 위로 와 있어야 한다
                        // 화면에서 보면: 팔꿈치 → 손목 방향 = 팔꿈치 → 놓은 마우스 자리
                        bool okE = teacher.JointPosition(true, Joints17.RElbow, out Vector3 e2), okW = teacher.JointPosition(true, Joints17.RWrist, out Vector3 w2);
                        // 12/4: 손목을 잡으면 팔 전체가 따라간다(뼈 두 개 IK) → 손목 자체가 놓은 마우스 자리에 와야 한다
                        float miss = okE && okW ? (StagePx(w2) - dragMouse).magnitude : 999f;
                        float reach = okE && okW ? (StagePx(w2) - StagePx(e2)).magnitude : 0f;
                        Check(miss < Mathf.Max(6f, reach * 0.15f), $"핀 끌기: 리타게팅된 캐릭터 오른손목이 놓은 마우스 자리에 옴 ({miss:0.0}px 차이, 아래팔 {reach:0}px)");
                        Check(tr.ActivePin != null && tr.ActivePin.Has(Joints17.RElbow), "핀 끌기: 손목을 끌면 팔꿈치도 같이 옮겨짐 (팔 전체)");
                        var sp = sr.Find(1);
                        Check(sp != null && sp.Pins.Count == 1 && sr.ActivePin != null && sr.ActivePin.Has(Joints17.RWrist), "핀 끌기: 수강생 쪽 핀에도 오른손목이 들어감");
                        Check(student.myAvatar.IsRecorded && sr.ActivePin != null && !sr.Playing, "수강생 화면: 멈춘 동안 내 캐릭터(수강생)에 잡아 준 자세");
                        // 12/4: 옮기기 전 자리(흰 막대 · 점)와 다른 곳(빨간 막대)이 수강생 몸에 그려진다
                        {
                            bool okB = teacher.BeforePosition(Joints17.RWrist, out Vector3 bw);
                            float moved = okB && okW ? (bw - w2).magnitude : 0f;
                            Check(okB && moved > 0.05f, $"강사 화면: 핀으로 옮기기 전 오른손목 자리가 따로 보임 (지금 손목과 {moved * 100:0}cm, 점 {teacher.BeforeDotsShown}개)");
                            Check(student.BeforeDotsShown > 0, $"수강생 화면: 내 캐릭터에도 옮기기 전 자리 (점 {student.BeforeDotsShown}개)");
                            Check(tr.DiffCount == 0 || teacher.DiffBarsShown == tr.DiffCount, $"강사 화면: 다른 곳 수만큼 빨간 막대 (다른 곳 {tr.DiffCount} · 막대 {teacher.DiffBarsShown})");
                            Check(sr.DiffCount == 0 || student.DiffBarsShown == sr.DiffCount, $"수강생 화면: 다른 곳 수만큼 빨간 막대 (다른 곳 {sr.DiffCount} · 막대 {student.DiffBarsShown})");
                            SaveStage(teacher, "pin_before_teacher"); SaveStage(student, "pin_before_student");
                        }
                        // 수강생도 내 캐릭터를 끌어 핀을 고친다 → 강사 쪽 같은 순간의 핀에 들어간다
                        Check(student.CanGrabPin, "수강생: 멈추면 내 관절을 잡을 수 있음");
                        Check(sr.MovePinToward(Joints17.LKnee, new Vector3(0f, -0.5f, 1f)) && studentPinsIn > 0 && tr.ActivePin != null && tr.ActivePin.Has(Joints17.LKnee),
                            $"수강생이 고친 핀(왼무릎)이 강사에게 감 (받은 것 {studentPinsIn}개)");
                        dragDone = true;
                        tr.SetLoop(1f, 3f); tr.Play(1f);
                        mark = T;
                        return;
                    }
                    if (dt < 4.6f) return;
                    Check(tr.Loops >= 2 && tr.Position >= 1f - 0.01f && tr.Position <= 3f + 0.01f, $"1 ~ 3초만 되풀이 ({tr.Loops}바퀴, 지금 {tr.Position:0.00}초)");
                    Check(Mathf.Abs(sr.LoopFrom - 1f) < 0.01f && Mathf.Abs(sr.LoopTo - 3f) < 0.01f && sr.Playing, "신호: 수강생 쪽도 같은 구간을 되풀이");
                    Check(tr.RemovePin() || tr.Viewing.Pins.Count == 1, "핀 지우기는 그 순간 가까이에서만");
                    teacher.CloseCheckpoint();
                    Next(); return;
                case 9:
                    if (dt < 0.8f) return;
                    Check(!teacher.InCheckpoint && !teacher.peerAvatar.IsRecorded && !student.InCheckpoint && !student.peerAvatar.IsRecorded, "닫으면 둘 다 실시간으로");
                    tr.End(); sr.End();
                    FileChecks();
                    Debug.Log(Tag + (fails.Count == 0 ? $"통과 ({total}개)" : "실패 " + fails.Count + "개: " + string.Join(" / ", fails)));
                    Finish(); return;
            }
        }

        static float Sq(float x) => x * x;

        // 무대 그림을 PNG로 (눈으로 확인용, data/shots/ · git 제외)
        static void SaveStage(LessonStage st, string name)
        {
            var cam = st.viewCamera; var rt = st.Texture;
            if (cam == null || rt == null) return;
            cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../data/shots"));
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
        static float Diff(float[] a, float[] b) { float m = 0f; for (int i = 0; i < a.Length; i++) m = Mathf.Max(m, Mathf.Abs(a[i] - b[i])); return m; }

        static void FileChecks()
        {
            foreach (var dir in new[] { dirA, dirB })
            {
                string who = dir == dirA ? "강사" : "수강생";
                string me = Path.Combine(dir, LessonRecord.MyFile), peer = Path.Combine(dir, LessonRecord.PeerFile), cp = Path.Combine(dir, LessonRecord.CheckpointFile);
                long expect = 0; PoseTrack track = null;
                if (File.Exists(peer)) using (var fs = File.OpenRead(peer)) { expect = (fs.Length - PoseLog.HeaderSize) % PoseLog.RecordSize; track = PoseLogReader.Read(fs, 0f, 3600f); }
                Check(File.Exists(me) && File.Exists(peer) && expect == 0 && track != null && track.Count > 200 && track.End - track.Start > 10f,
                    $"{who} 기록 파일: {(track != null ? track.Count : 0)}칸 · {(track != null ? track.End - track.Start : 0f):0.0}초 · {(File.Exists(peer) ? new FileInfo(peer).Length / 1024 : 0)}KB");
                Check(File.Exists(cp) && File.ReadAllText(cp).Contains("\"number\": 1"), who + " 체크포인트 목록 파일");
            }
        }

        // Unity 없이도 되는 부분: 형식 왕복과 계산
        static void PureChecks()
        {
            var a = new PoseFrame(); var b = new PoseFrame();
            for (int i = 0; i < a.Xyz.Length; i++) a.Xyz[i] = Mathf.Sin(i * 1.3f);
            a.HeldMask = 5; a.SetHand(0, true, false); for (int i = 0; i < 7; i++) a.Hands[i] = 0.1f * i;

            using (var ms = new MemoryStream())
            {
                var w = new PoseLogWriter(ms, 1000.5);
                for (int i = 0; i < 100; i++) { a.Seq = (ushort)i; w.Append(i * 0.1f, a); }
                bool late = w.Append(1f, a);
                w.Flush();
                var all = PoseLogReader.Read(ms, 0f, 100f); var part = PoseLogReader.Read(ms, 3f, 5f);
                Check(!late && w.Count == 100 && ms.Length == PoseLog.HeaderSize + 100 * PoseLog.RecordSize && all != null && all.Count == 100, "수업 기록: 100칸 쓰고 다시 읽음 (시각이 거꾸로면 버림)");
                Check(part != null && part.Count >= 21 && part.Count <= 24 && part.Start <= 3f && part.End >= 5f, $"수업 기록: 3 ~ 5초만 읽기 → {(part != null ? part.Count : 0)}칸");
                bool ok = part != null && part.Sample(4.05f, b);
                Check(ok && b.HeldMask == 5 && b.HasHand(0) && Mathf.Abs(b.Xyz[7] - a.Xyz[7]) < 1e-6f, "수업 기록: 두 칸 사이의 시각도 섞어서 돌려줌 (못 잡은 관절 · 손 값 유지)");
                ms.Position = 4; ms.WriteByte(99);
                Check(PoseLogReader.Read(ms, 0f, 1f) == null, "수업 기록: 자세 형식 버전이 다른 파일은 읽지 않음");
            }

            // 다른 곳: 똑바로 선 사람
            var s = new float[51]; var t = new float[51];
            void J(float[] p, int j, float x, float y, float z) { p[j * 3] = x; p[j * 3 + 1] = y; p[j * 3 + 2] = z; }
            void Stand(float[] p)
            {
                J(p, 0, 0, 1, 0); J(p, 1, 0, 1.2f, 0); J(p, 2, 0, 1.45f, 0); J(p, 3, 0, 1.6f, 0); J(p, 4, 0, 1.7f, 0);
                J(p, 5, .2f, 1.45f, 0); J(p, 6, .2f, 1.15f, 0); J(p, 7, .2f, .9f, 0);
                J(p, 8, -.2f, 1.45f, 0); J(p, 9, -.2f, 1.15f, 0); J(p, 10, -.2f, .9f, 0);
                J(p, 11, .1f, 1, 0); J(p, 12, .1f, .5f, 0); J(p, 13, .1f, 0, 0);
                J(p, 14, -.1f, 1, 0); J(p, 15, -.1f, .5f, 0); J(p, 16, -.1f, 0, 0);
            }
            Stand(s); Stand(t);
            Check(PoseCompare.DiffMask(s, t, 15f, out int n0, out _) == 0 && n0 == 0, "다른 곳: 같은 자세면 없음");
            J(s, 7, .45f, 1.15f, 0);                                   // 수강생의 왼쪽 아래팔을 옆으로 90도
            ushort m1 = PoseCompare.DiffMask(s, t, 15f, out int n1, out float worst);
            Check(m1 == (1 << 5) && n1 == 1 && Mathf.Abs(worst - 90f) < 1f, $"다른 곳: 왼쪽 아래팔만 ({worst:0}°)");
            var r = new float[51];                                      // 같은 자세를 위에서 봤을 때 70도 돌려 선 사람 + 2m 옆 + 키 1.2배
            float c70 = Mathf.Cos(1.22f), s70 = Mathf.Sin(1.22f);
            for (int j = 0; j < 17; j++) J(r, j, (c70 * t[j * 3] - s70 * t[j * 3 + 2]) * 1.2f + 2f, t[j * 3 + 1] * 1.2f, (s70 * t[j * 3] + c70 * t[j * 3 + 2]) * 1.2f);
            Check(PoseCompare.DiffMask(r, t, 15f, out int n2, out float w2) == 0, $"다른 곳: 다른 쪽을 보고 서 있거나 키 · 자리가 달라도 같은 자세면 없음 (가장 큰 차이 {w2:0.0}°)");
            Check(PoseCompare.DiffMask(r, t, 15f, out int n3, out _, false) != 0, "다른 곳: 몸 방향을 안 맞추면 다르게 나옴 (맞추기가 필요한 이유)");
            Check(PoseCompare.DiffMask(s, t, 15f, out int n4, out _, true, 1u << 7) == 0, "다른 곳: 못 잡은 관절에 닿은 뼈는 비교하지 않음");

            // 핀 패킷
            var pin = new Pin { AtSec = 1.25f }; pin.Set(7, .1f, .2f, .3f); pin.Set(10, -1f, 2f, 3f);
            var bytes = PinCodec.Encode(3, pin); var back = new Pin();
            bool okPin = PinCodec.TryDecode(bytes, bytes.Length, out int no, back, out bool rm);
            Check(okPin && no == 3 && !rm && back.JointMask == pin.JointMask && back.Xyz[31] == 2f && Mathf.Abs(back.AtSec - 1.25f) < 1e-6f && bytes.Length == 16 + 24, $"핀 패킷 왕복 ({bytes.Length}바이트)");
            var del = PinCodec.Encode(3, pin, true);
            Check(PinCodec.TryDecode(del, del.Length, out _, back, out bool rm2) && rm2 && del.Length == 16, "핀 지우기 패킷");
            Check(!PinCodec.TryDecode(PoseCodec.Encode(a), PoseCodec.Size, out _, back, out _) && !LessonSignalCodec.TryDecode(bytes, bytes.Length, got), "핀 · 자세 · 레슨 신호 패킷은 서로 받지 않음");

            // 레슨 신호 2판
            var x = new LessonSignal { Seq = 7, Marking = true, InCheckpoint = true, CheckpointNo = 12, CheckpointPos = 3.5f, LoopFrom = 1f, LoopTo = 6f, Playing = true, Speed = 0.5f };
            var sb = LessonSignalCodec.Encode(x); var y = new LessonSignal();
            Check(LessonSignalCodec.TryDecode(sb, sb.Length, y) && y.Marking && y.InCheckpoint && !y.Review && y.CheckpointNo == 12 && y.Playing
                  && Mathf.Abs(y.CheckpointPos - 3.5f) < 1e-6f && y.LoopFrom == 1f && y.LoopTo == 6f && y.Speed == 0.5f && sb.Length == LessonSignalCodec.Size && !y.HasView, $"레슨 신호 2판 왕복 ({sb.Length}바이트)");
            // 4판 (12/14): 강사가 돌리고 확대한 시점
            var v = new LessonSignal { Seq = 8, HasView = true, ViewMirror = true, ViewYaw = 75f, ViewPitch = 12f, ViewDist = 0.4f, PanX = 0.1f, PanY = -0.3f, PanZ = 0.2f };
            var vb = LessonSignalCodec.Encode(v); var vw = new LessonSignal();
            Check(LessonSignalCodec.TryDecode(vb, vb.Length, vw) && vw.HasView && vw.ViewMirror && vw.ViewYaw == 75f && vw.ViewPitch == 12f && vw.ViewDist == 0.4f
                  && vw.PanY == -0.3f && vw.SameView(v) && !vw.SameView(new LessonSignal()), "레슨 신호 4판: 시점 왕복");
            sb[1] = 1;
            Check(!LessonSignalCodec.TryDecode(sb, 16, y) && !LessonSignalCodec.TryDecode(sb, sb.Length, y), "옛 형식(1판 16바이트) 레슨 신호는 받지 않음");
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(fails.Count == 0 && total > 0 ? 0 : 1);
        }
    }
}
