// 시나리오 리허설 (12/9, B 개발 도구): 노트북 1대에서 수정안 5의 4~8단계 + 전시 체험을 한 화면으로 시험한다.
// Sandbox_B를 열고 Play만 누르면 된다 (장면에 놓여 있음, 메뉴 Touching > 엔진 > Sandbox_B에 시나리오 리허설 놓기).
//   왼쪽 = 강사 화면, 오른쪽 = 수강생 화면. 두 무대(LessonStage)를 LiveKit 대신 이 안에서 이어 준다:
//   자세(내 것 → 상대 칸) · 레슨 신호(강사 → 수강생, 실제 앱과 같은 32바이트 형식으로 바꿨다 되돌림).
//   움직이는 것: 가짜 동작 · 폰 3대(+웹캠, 웹캠 프로그램은 스스로 켠다 #241) 실시간 · 영상 춤 · 폰 녹화(.tmr). 폰 실시간은 한쪽에만 (수신 포트가 하나).
// 키: Space = 강사 버튼(3·2·1 녹화 / 끝 · 재생 / 멈춤 · 다음 시도) · T = 체크포인트 열기 · L = 실시간 · ← → = 2초
//     F / S / B = 정면 / 옆 / 뒤 · M = 거울 · V = 겹쳐/나란히 · C = 캐릭터 · 1 / 2 = 강사 / 수강생 움직이는 것 바꾸기
//     F10 = 혼자 연습(전시 체험, 오른쪽 칸) · F11 = 다음 곡 · H = 도움말
// 음악은 강사 칸만 소리를 낸다 (같은 노트북에서 두 번 들리지 않게). 혼자 연습 중에는 수강생 칸이 낸다.
// 창 없는 자동 확인(batchmode)에서는 스스로 꺼진다 → LessonFlowCheck 등이 Sandbox_B를 그대로 쓴다.
using System.IO;
using Touching.Core;
using Touching.Remote;
using Touching.Sources;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Touching.View
{
    public class ScenarioRehearsal : MonoBehaviour
    {
        public enum Mover { Fake, Mocap, Dance, Replay, None }

        public GameObject stagePrefab;
        public Mover teacherMover = Mover.Fake;
        public Mover studentMover = Mover.Mocap;
        [Tooltip("처음 캐릭터 번호 (무대의 characters: 0 = 남자, 1 = 여자)")]
        public int startCharacter = 0;
        [Tooltip("가짜 수강생을 강사보다 이만큼(초) 어긋나게 → 빨간 관절이 보인다")]
        public float fakeStudentLag = 0.5f;
        public bool showHelp = true;

        LessonStage teacher, student;
        FakePoseSource teacherFake, studentFake;
        readonly LessonSignal sig = new LessonSignal(), got = new LessonSignal();
        readonly byte[] sigBuf = new byte[LessonSignalCodec.Size];
        readonly byte[] poseBuf = new byte[PoseCodec.Size];
        readonly PoseFrame sendT = new PoseFrame(), sendS = new PoseFrame();
        ushort lastT = 0xFFFF, lastS = 0xFFFF, seqT, seqS;
        int angle, sw, sh;
        bool mirror = true, side;
        string toast = ""; float toastUntil;

        // 시나리오 진행판 (본 적 있으면 ✓)
        bool sawCountdown, sawStudentCp, sawFollow, sawSyncPause, sawBack, sawAttempt2, sawHeat, sawSolo;

        void Start()
        {
            if (Application.isBatchMode || stagePrefab == null) { enabled = false; return; }
            teacher = Instantiate(stagePrefab, new Vector3(500f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            student = Instantiate(stagePrefab, new Vector3(540f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            teacher.name = "리허설 · 강사 무대"; student.name = "리허설 · 수강생 무대";
            foreach (var s in new[] { teacher, student })
            {
                s.devKeys = false;
                s.SetView(LessonStage.View.Overlay);
                if (startCharacter > 0 && startCharacter < s.characters.Length) s.SetCharacter(startCharacter);
            }
            teacher.SetRole(true); student.SetRole(false);
            SetMirror(true);
            SetMover(true, teacherMover);
            SetMover(false, studentMover);
            BeginLesson();
            Layout();
        }

        void BeginLesson()
        {
            string stamp = System.DateTime.Now.ToString("yyyyMMdd_HHmmss");
            // 이름 순서: _S < _T → 혼자 연습이 "가장 최근 강사 기록"으로 강사 폴더를 고른다
            teacher.Record.Begin(Path.Combine(LessonRecord.Root, "lesson_" + stamp + "_rehearsal_T"));
            student.Record.Begin(Path.Combine(LessonRecord.Root, "lesson_" + stamp + "_rehearsal_S"));
        }

        // ───────── 움직이는 것 ─────────

        void SetMover(bool isTeacher, Mover m)
        {
            var stage = isTeacher ? teacher : student;
            var other = isTeacher ? student : teacher;
            if (m == Mover.Mocap || m == Mover.Replay)   // 폰 수신은 하나 → 다른 쪽이 쓰고 있으면 가짜로
            {
                var om = isTeacher ? studentMover : teacherMover;
                if (om == Mover.Mocap || om == Mover.Replay) SetMover(!isTeacher, Mover.Fake);
            }
            var fake = isTeacher ? teacherFake : studentFake;
            if (fake != null) Destroy(fake.gameObject);
            if (stage.Current != LessonStage.Source.None || stage.Replaying) stage.UseNothing();
            switch (m)
            {
                case Mover.Fake:
                    fake = new GameObject(isTeacher ? "가짜 강사" : "가짜 수강생").AddComponent<FakePoseSource>();
                    fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;
                    fake.timeOffset = isTeacher ? 0f : -fakeStudentLag;
                    fake.target = stage.myAvatar;
                    break;
                case Mover.Mocap: stage.UseMocap(); break;
                case Mover.Dance: stage.UseDance(); break;
                case Mover.Replay: if (!stage.UseReplay()) Toast("틀 녹화가 없어요 (data/recordings)"); break;
            }
            if (isTeacher) { teacherFake = m == Mover.Fake ? fake : null; teacherMover = m; }
            else { studentFake = m == Mover.Fake ? fake : null; studentMover = m; }
        }

        static string MoverName(Mover m) => m switch
        {
            Mover.Fake => "가짜 동작", Mover.Mocap => "폰·웹캠 실시간", Mover.Dance => "영상 춤", Mover.Replay => "폰 녹화", _ => "없음",
        };

        // ───────── 키 ─────────

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool solo = student.Record.Solo;
            var main = solo ? student : teacher;   // 혼자 연습 중에는 수강생 칸을 조작한다
            var r = main.Record;

            if (kb.spaceKey.wasPressedThisFrame) MainButton();
            if (kb.tKey.wasPressedThisFrame) OpenCheckpoint();
            if (kb.lKey.wasPressedThisFrame && !solo) { main.CloseCheckpoint(); if (!main.IsLive) main.GoLive(); }
            if (kb.leftArrowKey.wasPressedThisFrame && r.IsViewing) r.Seek(r.Position - 2f);
            if (kb.rightArrowKey.wasPressedThisFrame && r.IsViewing) r.Seek(r.Position + 2f);
            if (kb.fKey.wasPressedThisFrame) SetAngle(0);
            if (kb.sKey.wasPressedThisFrame) SetAngle(1);
            if (kb.bKey.wasPressedThisFrame) SetAngle(2);
            if (kb.mKey.wasPressedThisFrame) SetMirror(!mirror);
            if (kb.vKey.wasPressedThisFrame)
            {
                side = !side;
                foreach (var s in new[] { teacher, student }) s.SetView(side ? LessonStage.View.SideBySide : LessonStage.View.Overlay);
            }
            if (kb.cKey.wasPressedThisFrame) { teacher.NextCharacter(); student.SetCharacter(teacher.CharacterIndex); SetMirror(mirror); Toast("캐릭터: " + teacher.CharacterName); }
            if (kb.digit1Key.wasPressedThisFrame) SetMover(true, NextMover(teacherMover));
            if (kb.digit2Key.wasPressedThisFrame) SetMover(false, NextMover(studentMover));
            if (kb.f10Key.wasPressedThisFrame) ToggleSolo();
            if (kb.f11Key.wasPressedThisFrame) { teacher.Music?.Next(); student.Music?.Next(); Toast("다음 곡을 읽어요"); }
            if (kb.hKey.wasPressedThisFrame) showHelp = !showHelp;

            // 폰·웹캠 실시간을 쓰는 칸이 있으면 웹캠 보내기 프로그램도 켠다 (#241, 설정 data/webcam.json)
            WebcamLauncher.Instance.Want(teacherMover == Mover.Mocap || studentMover == Mover.Mocap);

            var tm = teacher.Music; var sm = student.Music;
            if (tm != null) tm.mute = solo;
            if (sm != null) sm.mute = !solo;
            Track();
        }

        /// <summary>Space: 강사 버튼 (혼자 연습 중에는 수강생 칸). 3·2·1 녹화 / 끝 · 재생 / 멈춤 · 끝났으면 다음 시도</summary>
        public void MainButton()
        {
            bool solo = student.Record.Solo;
            var r = (solo ? student : teacher).Record;
            if (r.IsViewing) { if (r.Playing) r.Pause(); else r.Play(1f); }
            else if (!solo)
            {
                if (r.IsMarking) { var c = r.StopCheckpoint(); Toast(c != null ? $"체크포인트 {c.Number} 남김 · {c.Length:0.0}초" : $"너무 짧아요 ({r.minCheckpointSec:0}초 이상)"); }
                else r.StartCheckpoint();   // 세는 중에 다시 누르면 취소
            }
        }

        /// <summary>T: 가장 최근 체크포인트 열고 재생 (혼자 연습 중에는 다음 체크포인트)</summary>
        public void OpenCheckpoint() => OpenCheckpoint(student.Record.Solo ? student : teacher);

        public LessonStage Teacher => teacher;
        public LessonStage Student => student;

        static Mover NextMover(Mover m) => m switch
        {
            Mover.Fake => Mover.Mocap, Mover.Mocap => Mover.Dance, Mover.Dance => Mover.Replay, Mover.Replay => Mover.None, _ => Mover.Fake,
        };

        void OpenCheckpoint(LessonStage stage)
        {
            var r = stage.Record;
            var list = r.Checkpoints;
            if (list.Count == 0) { Toast("체크포인트가 아직 없어요 · Space로 남겨요"); return; }
            if (r.IsMarking) r.StopCheckpoint();
            int number = list[list.Count - 1].Number;
            if (r.Solo && r.IsViewing)   // 혼자 연습: T = 다음 체크포인트
            {
                int idx = 0;
                for (int i = 0; i < list.Count; i++) if (list[i].Number == r.Viewing.Number) idx = (i + 1) % list.Count;
                number = list[idx].Number;
            }
            if (stage.ViewCheckpoint(number)) r.Play(1f);
            else Toast("체크포인트 " + number + "을 열지 못했어요");
        }

        public void ToggleSolo()
        {
            var r = student.Record;
            if (r.Solo)
            {
                student.StopSolo();
                student.Record.Begin(Path.Combine(LessonRecord.Root, "lesson_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_rehearsal_S"));
                Toast("혼자 연습 끝 · 다시 수업");
                return;
            }
            teacher.Record.End();   // 강사 체크포인트를 파일로 남기고 → 혼자 연습이 그걸 읽는다
            r.End();
            if (student.StartSolo()) Toast("혼자 연습: 강사가 남긴 체크포인트 · Space = 시작 / 다음 시도 · T = 다음 체크포인트");
            else Toast(r.status);
            teacher.Record.Begin(Path.Combine(LessonRecord.Root, "lesson_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_rehearsal_T2"));
        }

        public void SetAngle(int which)
        {
            angle = which;
            float yaw = which == 1 ? 90f : which == 2 ? 180f : 0f;
            teacher.ViewFrom(yaw); student.ViewFrom(yaw);
        }

        void SetMirror(bool on)
        {
            mirror = on;
            foreach (var s in new[] { teacher, student })
            {
                if (s.myAvatar != null) s.myAvatar.mirror = on;
                if (s.peerAvatar != null) s.peerAvatar.mirror = on;
            }
        }

        void Toast(string s) { toast = s; toastUntil = Time.unscaledTime + 3.5f; }

        // ───────── LiveKit 대신: 자세 · 레슨 신호 ─────────

        void LateUpdate()
        {
            Relay(teacher, student, sendT, ref lastT, ref seqT);
            Relay(student, teacher, sendS, ref lastS, ref seqS);
            if (teacher.PollSignal(sig))
            {
                LessonSignalCodec.Encode(sig, sigBuf);
                if (LessonSignalCodec.TryDecode(sigBuf, sigBuf.Length, got)) student.ApplySignal(got);
            }
        }

        void Relay(LessonStage from, LessonStage to, PoseFrame send, ref ushort last, ref ushort seq)
        {
            var me = from.myAvatar;
            if (me == null || me.Received == 0) return;
            var cur = me.Current;
            if (cur.Seq == last || cur.Xyz[1] == 0f) return;
            last = cur.Seq;
            send.CopyFrom(cur);
            send.Seq = seq++;
            send.Time = Time.realtimeSinceStartupAsDouble;
            PoseCodec.Encode(send, poseBuf);
            to.peerAvatar.TryPush(poseBuf, poseBuf.Length);
        }

        // ───────── 진행판 ─────────

        void Track()
        {
            var tr = teacher.Record; var sr = student.Record;
            sawCountdown |= tr.IsCountingDown;
            sawStudentCp |= !sr.Solo && sr.Checkpoints.Count > 0;
            sawFollow |= student.InCheckpoint && sr.Playing && !sr.InPreRoll && student.peerAvatar.IsRecorded;
            sawSyncPause |= tr.IsViewing && !tr.Playing && !tr.AttemptDone && sr.IsViewing && !sr.Playing && !sr.Solo;
            sawBack |= angle == 2 && (tr.IsViewing || sr.IsViewing);
            sawAttempt2 |= (tr.IsViewing && tr.Attempt >= 2) || (sr.IsViewing && sr.Attempt >= 2);
            sawHeat |= tr.ShowHeat || sr.ShowHeat;
            sawSolo |= sr.Solo && sr.AllAttempts.Count > 0;
        }

        void Layout()
        {
            sw = Screen.width; sh = Screen.height;
            int w = Mathf.Max(64, sw / 2), h = Mathf.Max(64, sh - 150);
            teacher.Resize(w, h); student.Resize(w, h);
            float top = 60f / sh, hh = (float)h / sh;
            teacher.SetViewport(new Rect(0f, 1f - top - hh, 0.5f, hh));
            student.SetViewport(new Rect(0.5f, 1f - top - hh, 0.5f, hh));
        }

        GUIStyle big, small, line;

        void OnGUI()
        {
            if (teacher == null || student == null) return;
            if (Screen.width != sw || Screen.height != sh) Layout();
            if (big == null)
            {
                big = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, richText = true };
                small = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true, wordWrap = true };
                line = new GUIStyle(GUI.skin.label) { fontSize = 17, richText = true, wordWrap = true, alignment = TextAnchor.UpperCenter };
                big.normal.textColor = small.normal.textColor = line.normal.textColor = Color.white;
            }
            GUI.color = Color.black; GUI.DrawTexture(new Rect(0, 0, sw, sh), Texture2D.whiteTexture); GUI.color = Color.white;
            float w = sw / 2f, top = 60f, h = sh - 150f;
            Panel(new Rect(0, top, w, h), teacher, "강사 화면", teacherMover);
            Panel(new Rect(w, top, w, h), student, student.Record.Solo ? "전시 체험 (혼자 연습)" : "수강생 화면", studentMover);
            var wl = WebcamLauncher.Instance;
            if (wl.State != WebcamLauncher.Status.Off) GUI.Label(new Rect(10, sh - 112, sw - 20, 24), "웹캠: " + wl.State + " · " + wl.Message, small);

            // 위: 진행판
            string ck(bool b, string s) => (b ? "<color=#9BE36A>✓</color> " : "<color=#777777>○</color> ") + s;
            GUI.Label(new Rect(10, 6, sw - 20, 50),
                ck(sawCountdown, "5 3·2·1 녹화") + "   " + ck(sawStudentCp, "수강생에 ① 뜸") + "   " + ck(sawFollow, "6 따라 추기") + "   " +
                ck(sawSyncPause, "7 동시 멈춤") + "   " + ck(sawBack, "뒤 보기") + "   " + ck(sawAttempt2, "8 시도 2+") + "   " +
                ck(sawHeat, "자주 틀린 곳") + "   " + ck(sawSolo, "전시 혼자 연습") + "      " + MusicLine(), small);

            // 아래: 도움말
            var bottom = new Rect(10, sh - 86, sw - 20, 80);
            if (showHelp)
                GUI.Label(bottom,
                    "<b>Space</b> 강사 버튼 (3·2·1 녹화 / 끝 · 재생 / 멈춤 · 끝나면 다음 시도)   <b>T</b> 체크포인트 열기   <b>L</b> 실시간   <b>← →</b> 2초\n" +
                    "<b>F S B</b> 정면 · 옆 · 뒤   <b>M</b> 거울 " + (mirror ? "켬" : "끔") + "   <b>V</b> 겹쳐/나란히   <b>C</b> 캐릭터 (" + teacher.CharacterName + ")   " +
                    "<b>1</b> 강사 움직임   <b>2</b> 수강생 움직임   <b>F10</b> 혼자 연습   <b>F11</b> 다음 곡   <b>H</b> 도움말 숨김\n" +
                    "음악: data/music 에 mp3 · 3D 칸은 끌어서 돌리기 · 휠 확대", small);
            if (Time.unscaledTime < toastUntil)
                GUI.Label(new Rect(sw * 0.2f, sh - 130, sw * 0.6f, 40), "<b>" + toast + "</b>", line);
        }

        void Panel(Rect r, LessonStage s, string title, Mover m)
        {
            if (s.Texture != null) GUI.DrawTexture(r, s.Texture, ScaleMode.ScaleAndCrop, false);
            GUI.Label(new Rect(r.x + 12, r.y + 8, r.width - 24, 30), title + "  <size=14>· " + MoverName(m) + " · " + s.status + "</size>", big);
            string l = s.LessonLine;
            if (!string.IsNullOrEmpty(l)) GUI.Label(new Rect(r.x + 12, r.y + 40, r.width - 24, 60), l, line);
            var rec = s.Record;
            if (rec.IsCountingDown)
            {
                var st = new GUIStyle(big) { fontSize = 120, alignment = TextAnchor.MiddleCenter };
                GUI.Label(r, Mathf.CeilToInt(rec.CountdownLeft).ToString(), st);
            }
            if (!rec.IsViewing && rec.Checkpoints.Count > 0)
            {
                string cps = "체크포인트: ";
                foreach (var c in rec.Checkpoints) cps += "①②③④⑤⑥⑦⑧⑨"[Mathf.Clamp(c.Number - 1, 0, 8)] + " ";
                GUI.Label(new Rect(r.x + 12, r.yMax - 30, r.width - 24, 26), cps, small);
            }
        }

        string MusicLine()
        {
            var mu = student.Record.Solo ? student.Music : teacher.Music;
            if (mu == null) return "";
            return "♪ " + (mu.Loaded ? mu.Name + (mu.IsPlaying ? " (재생 중)" : "") : mu.status);
        }
    }
}
