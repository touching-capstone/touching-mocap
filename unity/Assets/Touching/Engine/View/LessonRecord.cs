// 수업 기록 · 체크포인트 · 다른 곳 · 핀 (결정 0023). 3D 무대(LessonStage)가 필요할 때 스스로 붙인다: stage.Record
//
// 1) 수업 기록: Begin()부터 End()까지 내 동작과 상대 동작을 파일 두 개로 쌓는다 (관절 좌표만, me.tpl · peer.tpl)
// 2) 체크포인트: StartCheckpoint() ~ StopCheckpoint() 사이가 목록에 남는다. 기록 파일의 구간만 가리킨다
// 3) 체크포인트 보기: View(번호) → 그 구간을 되풀이한다. 나와 상대 모두 녹화 → 멈춤 · 0.5×가 둘 다에 걸린다 (12/4 시험 뒤 바꿈. myRecorded = false면 나는 지금 추는 춤)
// 4) 다른 곳: 수강생 자세와 강사 자세에서 뼈 방향이 diffThresholdDeg 넘게 다른 뼈 → DiffMask (누가 수강생인지는 teacher로 정한다)
// 5) 핀: 보는 중에 멈추고 MovePin(관절, 자리) · MovePinToward(관절, 방향) → 그 순간의 "바른 자세". 수강생 쪽에서는 그 관절만 핀과 비교한다
//    핀은 언제나 수강생 몸에 붙는다: 멈춰 있으면 양쪽 화면 모두 수강생 캐릭터가 잡아 준 자세로 (강사 = 상대 캐릭터, 수강생 = 내 캐릭터).
//    강사도 수강생도 고칠 수 있다 (12/4 노트북 2대 시험 뒤: 예전에는 수강생 화면에서 강사 캐릭터 자리에 보여서 "강사 몸을 만지는" 것처럼 보였다)
//
// 상대 화면과 맞추기: 체크포인트 시작 · 정지 · 보는 자리 = 레슨 신호(LessonStage.PollSignal · ApplySignal), 핀 = OnPinPacket · ApplyPinPacket
// 박자 맞추기는 하지 않는다: "지금 추는 춤"이 녹화와 같은 박자인지는 사람이 맞춘다 (결정 0023 남은 질문)
using System;
using System.Collections.Generic;
using System.IO;
using Touching.Core;
using Touching.Remote;
using UnityEngine;

namespace Touching.View
{
    public class LessonRecord : MonoBehaviour
    {
        public const string MyFile = "me.tpl", PeerFile = "peer.tpl", CheckpointFile = "checkpoints.json";

        [Header("연결 (LessonStage가 채운다)")]
        public RemoteAvatar myAvatar;
        public RemoteAvatar peerAvatar;
        [Tooltip("내가 강사인가. 강사면 수강생 = 상대, 아니면 수강생 = 나 (다른 곳은 수강생 몸에 표시한다)")]
        public bool teacher;

        [Header("체크포인트")]
        [Tooltip("이보다 짧으면 남기지 않는다 (잘못 누른 것)")]
        public float minCheckpointSec = 2f;
        [Tooltip("보는 중에 나도 녹화로 보인다 (끄면 나는 지금 추는 춤). 12/4 노트북 2대 시험: 멈췄는데 나만 계속 움직이는 게 헷갈려서 켬")]
        public bool myRecorded = true;

        [Header("다른 곳")]
        [Tooltip("체크포인트를 보는 중에는 항상 계산한다. 실시간에서도 계산하려면 켠다")]
        public bool diffInLive = false;
        [Tooltip("뼈 방향이 이 각도(도) 넘게 다르면 다른 곳 (시작값)")]
        public float diffThresholdDeg = PoseCompare.DefaultThresholdDeg;
        [Tooltip("핀 앞뒤 이 시간(초) 안에서는 잡아 준 자세를 쓴다")]
        public float pinNearSec = 0.35f;

        [Header("상태 (보기용)")]
        public string status = "기록 안 함";
        [SerializeField] int frames;

        // ───────────────────────── 1) 수업 기록 ─────────────────────────

        public bool IsRecording => myLog != null;
        /// <summary>수업 시작부터 흐른 시간 (초). 기록 중이 아니면 0</summary>
        public float LessonSeconds => IsRecording ? (float)(Now() - startedAt) : 0f;
        /// <summary>이 수업의 기록 폴더 (me.tpl · peer.tpl · checkpoints.json)</summary>
        public string Folder { get; private set; }
        public string MyPath => Folder == null ? null : Path.Combine(Folder, MyFile);
        public string PeerPath => Folder == null ? null : Path.Combine(Folder, PeerFile);

        /// <summary>기록 폴더들이 모이는 곳. 에디터 = 저장소의 data/lessons (git 제외), 빌드한 앱 = 앱 데이터 폴더</summary>
        public static string Root => Application.isEditor
            ? Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/lessons"))
            : Path.Combine(Application.persistentDataPath, "lessons");

        /// <summary>수업 기록을 시작한다. folder를 비우면 Root 아래에 시각 이름으로 만든다</summary>
        public bool Begin(string folder = null)
        {
            if (IsRecording) return true;
            try
            {
                Folder = string.IsNullOrEmpty(folder) ? Path.Combine(Root, "lesson_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")) : folder;
                Directory.CreateDirectory(Folder);
                double unix = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
                myLog = new PoseLogWriter(new FileStream(MyPath, FileMode.Create, FileAccess.Write, FileShare.Read), unix);
                peerLog = new PoseLogWriter(new FileStream(PeerPath, FileMode.Create, FileAccess.Write, FileShare.Read), unix);
            }
            catch (Exception e)
            {
                Debug.LogError("[수업 기록] 시작하지 못했습니다: " + e.Message);
                CloseLogs();
                return false;
            }
            startedAt = Now();
            lastMine = myAvatar != null ? myAvatar.Received : 0;
            lastPeer = peerAvatar != null ? peerAvatar.Received : 0;
            checkpoints.Clear(); marking = null; frames = 0;
            status = "기록 중";
            return true;
        }

        /// <summary>수업 기록을 끝낸다 (남기던 체크포인트는 여기까지로 남긴다)</summary>
        public void End()
        {
            if (!IsRecording) return;
            if (IsMarking) StopCheckpoint();
            Close();
            SaveCheckpoints();
            CloseLogs();
            status = "기록 끝 · " + frames + "프레임";
        }

        void CloseLogs()
        {
            try { myLog?.Dispose(); } catch (Exception) { }
            try { peerLog?.Dispose(); } catch (Exception) { }
            myLog = null; peerLog = null;
        }

        // ───────────────────────── 2) 체크포인트 남기기 ─────────────────────────

        public IReadOnlyList<Checkpoint> Checkpoints => checkpoints;
        public bool IsMarking => marking != null;
        public int MarkingNumber => marking != null ? marking.Number : 0;
        public float MarkingSeconds => marking != null ? LessonSeconds - marking.StartSec : 0f;
        /// <summary>체크포인트를 새로 남겼다 (정지를 눌렀을 때)</summary>
        public event Action<Checkpoint> OnCheckpoint;

        public Checkpoint Find(int number)
        {
            for (int i = 0; i < checkpoints.Count; i++) if (checkpoints[i].Number == number) return checkpoints[i];
            return null;
        }

        /// <summary>체크포인트 시작. number를 비우면 다음 번호. 기록 중이 아니거나 이미 남기는 중이거나 보는 중이면 false</summary>
        public bool StartCheckpoint(int number = 0)
        {
            if (!IsRecording || IsMarking || IsViewing) return false;
            if (number <= 0) { number = 1; for (int i = 0; i < checkpoints.Count; i++) number = Mathf.Max(number, checkpoints[i].Number + 1); }
            if (Find(number) != null) return false;
            marking = new Checkpoint { Number = number, StartSec = LessonSeconds };
            return true;
        }

        /// <summary>체크포인트 정지 → 목록에 남는다. 너무 짧으면 남기지 않고 null</summary>
        public Checkpoint StopCheckpoint()
        {
            if (!IsMarking) return null;
            var c = marking; marking = null;
            c.EndSec = LessonSeconds;
            if (c.Length < minCheckpointSec) return null;
            checkpoints.Add(c);
            SaveCheckpoints();
            OnCheckpoint?.Invoke(c);
            return c;
        }

        // ───────────────────────── 3) 체크포인트 보기 ─────────────────────────

        public bool IsViewing => viewing != null;
        public Checkpoint Viewing => viewing;
        /// <summary>체크포인트 시작부터 몇 초 자리인가</summary>
        public float Position => pos;
        public bool Playing => IsViewing && playing;
        public float Speed => speed;
        public float LoopFrom => loopFrom;
        /// <summary>되풀이 구간의 끝 (초). 체크포인트 길이를 넘지 않는다</summary>
        public float LoopTo => IsViewing ? (loopTo > 0f ? Mathf.Min(loopTo, viewing.Length) : viewing.Length) : 0f;
        /// <summary>이 체크포인트를 몇 바퀴 돌았나 (보기 시작 · 구간 바꿈 뒤부터)</summary>
        public int Loops => loops;
        /// <summary>다른 곳 없이 돈 바퀴 수 (수강생의 "통과" 판단용)</summary>
        public int CleanLoops => cleanLoops;

        /// <summary>체크포인트를 본다: 그 구간을 처음부터 되풀이. 없는 번호거나 남기는 중이면 false</summary>
        public bool View(int number)
        {
            var c = Find(number);
            if (c == null || IsMarking || Folder == null) return false;
            myLog?.Flush(); peerLog?.Flush();
            var pt = Load(PeerPath, c);
            if (pt == null || pt.Count == 0) { Debug.LogWarning("[수업 기록] 체크포인트 " + number + "의 상대 기록이 없습니다"); return false; }
            Close();
            peerTrack = pt;
            myTrack = Load(MyPath, c);
            viewing = c;
            pos = 0f; playing = true; speed = 1f; loopFrom = 0f; loopTo = 0f;
            loops = 0; cleanLoops = 0; dirtyThisLoop = false;
            status = "체크포인트 " + number + " 보는 중";
            return true;
        }

        static PoseTrack Load(string path, Checkpoint c)
        {
            if (path == null || !File.Exists(path)) return null;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    return PoseLogReader.Read(fs, c.StartSec, c.EndSec);
            }
            catch (Exception e) { Debug.LogWarning("[수업 기록] 읽지 못했습니다: " + e.Message); return null; }
        }

        /// <summary>체크포인트 보기를 끝내고 실시간으로</summary>
        public void Close()
        {
            if (!IsViewing) return;
            viewing = null; peerTrack = null; myTrack = null;
            if (peerAvatar != null) { peerAvatar.EndRecorded(); peerAvatar.diffMask = 0; }
            if (myAvatar != null) { myAvatar.EndRecorded(); myAvatar.diffMask = 0; }
            DiffMask = 0; DiffCount = 0;
            status = IsRecording ? "기록 중" : "기록 안 함";
        }

        public void Play(float playSpeed = 1f) { if (!IsViewing) return; playing = true; speed = Mathf.Clamp(playSpeed, 0.1f, 4f); }
        public void Pause() { if (IsViewing) playing = false; }
        public void Seek(float seconds) { if (IsViewing) { pos = Mathf.Clamp(seconds, loopFrom, LoopTo); dirtyThisLoop = true; } }

        /// <summary>그 안에서 되풀이할 구간 (초). to가 0 이하면 끝까지. 구간은 1초보다 짧아지지 않는다</summary>
        public void SetLoop(float from, float to)
        {
            if (!IsViewing) return;
            float len = viewing.Length;
            from = Mathf.Clamp(from, 0f, Mathf.Max(0f, len - 1f));
            to = to <= 0f || to >= len ? 0f : Mathf.Max(to, from + 1f);
            if (Mathf.Approximately(from, loopFrom) && Mathf.Approximately(to, loopTo)) return;
            loopFrom = from; loopTo = to;
            pos = Mathf.Clamp(pos, loopFrom, LoopTo);
            loops = 0; cleanLoops = 0; dirtyThisLoop = true;
        }

        // ───────────────────────── 4) 다른 곳 ─────────────────────────

        /// <summary>강사와 다른 뼈 (PoseCompare의 뼈 번호 비트). 수강생 몸 기준</summary>
        public ushort DiffMask { get; private set; }
        public int DiffCount { get; private set; }
        public float DiffWorstDeg { get; private set; }

        // ───────────────────────── 5) 핀 ─────────────────────────

        /// <summary>지금 자리 가까이에 있는 핀 (없으면 null)</summary>
        public Pin ActivePin => IsViewing ? viewing.PinNear(pos, pinNearSec) : null;
        /// <summary>핀이 바뀌었다 → 이 바이트(PinCodec)를 상대에게 보낸다 (LiveKit 토픽 lesson, 확실히 도착하는 전송)</summary>
        public event Action<byte[]> OnPinPacket;
        /// <summary>핀이 바뀌었다 (내가 고쳤든 상대에게서 받았든): 체크포인트, 핀, 지웠는가</summary>
        public event Action<Checkpoint, Pin, bool> OnPin;

        /// <summary>수강생의 녹화 (강사 = 상대 녹화, 수강생 = 내 녹화)</summary>
        PoseTrack StudentTrack => teacher ? peerTrack : myTrack;

        /// <summary>
        /// 보는 중에 멈춘 채로, 수강생의 관절 하나를 그 자리(관절과 같은 데이터 좌표)로 옮긴다 → 지금 자리의 핀에 담긴다.
        /// 강사 · 수강생 모두 쓴다 (언제나 수강생의 녹화 위에). 옮길 수 있는 것은 팔꿈치 · 손목 · 무릎 · 발목
        /// </summary>
        public bool MovePin(int joint, Vector3 dataPos)
        {
            var track = StudentTrack;
            if (!IsViewing || playing || track == null) return false;
            if (!track.Sample(viewing.StartSec + pos, scratch)) return false;
            var pin = ActivePin;
            bool fresh = pin == null;
            if (fresh) pin = new Pin { AtSec = pos };
            if (!pin.Move(scratch.Xyz, joint, dataPos.x, dataPos.y, dataPos.z)) return false;
            if (fresh) pin = viewing.PutPin(pin);
            SaveCheckpoints();
            OnPinPacket?.Invoke(PinCodec.Encode(viewing.Number, pin));
            OnPin?.Invoke(viewing, pin, false);
            return true;
        }

        /// <summary>
        /// 관절을 부모 관절에서 이 방향(데이터 좌표)으로 향하게 핀을 고친다. 뼈 길이는 그대로 (화면에서 관절을 잡아 끌 때, LessonStage.DragPin이 부른다)
        /// </summary>
        public bool MovePinToward(int joint, Vector3 dataDir)
        {
            var track = StudentTrack;
            if (!IsViewing || playing || track == null || !Pin.Movable(joint)) return false;
            if (!track.Sample(viewing.StartSec + pos, scratch)) return false;
            int parent = Joints17.Parent[joint];
            var pin = ActivePin;
            var src = pin != null && pin.Has(parent) ? pin.Xyz : scratch.Xyz;
            var at = new Vector3(src[parent * 3], src[parent * 3 + 1], src[parent * 3 + 2]) + dataDir.normalized;
            return MovePin(joint, at);
        }

        /// <summary>지금 자리의 수강생 녹화 자세 (핀을 입히기 전 = "옮기기 전"). 보는 중이 아니면 false</summary>
        public bool SampleStudent(PoseFrame into)
        {
            var track = StudentTrack;
            return IsViewing && track != null && into != null && track.Sample(viewing.StartSec + pos, into);
        }

        /// <summary>지금 자리의 핀을 지운다</summary>
        public bool RemovePin()
        {
            var pin = ActivePin;
            if (pin == null) return false;
            viewing.Pins.Remove(pin);
            SaveCheckpoints();
            OnPinPacket?.Invoke(PinCodec.Encode(viewing.Number, pin, true));
            OnPin?.Invoke(viewing, pin, true);
            return true;
        }

        /// <summary>상대가 보낸 핀 패킷을 반영한다. 핀 패킷이 아니거나 모르는 체크포인트면 false</summary>
        public bool ApplyPinPacket(byte[] data, int length)
        {
            if (!PinCodec.TryDecode(data, length, out int number, pinScratch, out bool remove)) return false;
            var c = Find(number);
            if (c == null) return false;
            if (remove) { c.RemovePinNear(pinScratch.AtSec, 0.05f); OnPin?.Invoke(c, pinScratch, true); }
            else { var put = c.PutPin(pinScratch); OnPin?.Invoke(c, put, false); }   // 듣는 쪽이 없어도 핀은 넣는다
            SaveCheckpoints();
            return true;
        }

        // ───────────────────────── 돌아가는 부분 ─────────────────────────

        readonly List<Checkpoint> checkpoints = new List<Checkpoint>();
        readonly PoseFrame scratch = new PoseFrame(), shownPeer = new PoseFrame(), shownMine = new PoseFrame(), pinShown = new PoseFrame();

        static void CopyExtras(PoseFrame from, PoseFrame to)
        {
            to.HeldMask = from.HeldMask; to.HandMask = from.HandMask;
            Array.Copy(from.Hands, to.Hands, to.Hands.Length);
            to.FootMask = from.FootMask; Array.Copy(from.Feet, to.Feet, to.Feet.Length);
            to.FingerMask = from.FingerMask; Array.Copy(from.Fingers, to.Fingers, to.Fingers.Length);
        }
        readonly Pin pinScratch = new Pin();
        readonly float[] pinned = new float[Joints17.Count * 3];
        PoseLogWriter myLog, peerLog;
        Checkpoint marking, viewing;
        PoseTrack peerTrack, myTrack;
        double startedAt;
        int lastMine, lastPeer;
        float pos, speed = 1f, loopFrom, loopTo;
        bool playing, dirtyThisLoop;
        int loops, cleanLoops;

        static readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        static double Now() => watch.Elapsed.TotalSeconds;

        void Update()
        {
            Record();
            if (IsViewing) StepView();
            else if (diffInLive) LiveDiff();
            else if (DiffMask != 0) { DiffMask = 0; DiffCount = 0; if (myAvatar != null) myAvatar.diffMask = 0; if (peerAvatar != null) peerAvatar.diffMask = 0; }
        }

        // 새 자세가 온 캐릭터만 한 칸씩 쌓는다 (화면 프레임마다 최신 1개 — 기록도 그만큼만)
        void Record()
        {
            if (!IsRecording) return;
            float t = LessonSeconds;
            try
            {
                if (myAvatar != null && myAvatar.Received != lastMine) { lastMine = myAvatar.Received; if (myLog.Append(t, myAvatar.Current)) frames++; }
                if (peerAvatar != null && peerAvatar.Received != lastPeer) { lastPeer = peerAvatar.Received; if (peerLog.Append(t, peerAvatar.Current)) frames++; }
            }
            catch (Exception e)
            {
                Debug.LogError("[수업 기록] 쓰지 못해 기록을 멈춥니다: " + e.Message);
                CloseLogs();
                status = "기록 실패";
            }
        }

        void StepView()
        {
            float to = LoopTo;
            if (playing)
            {
                pos += Time.unscaledDeltaTime * speed;
                if (pos >= to)
                {
                    pos = loopFrom + Mathf.Min(pos - to, Mathf.Max(0f, to - loopFrom));
                    loops++;
                    if (!dirtyThisLoop) cleanLoops++;
                    dirtyThisLoop = false;
                }
            }
            float at = viewing.StartSec + pos;
            if (!peerTrack.Sample(at, shownPeer)) return;
            var pin = ActivePin;
            // 멈춰 있고 핀이 있으면 "잡아 준 자세"를 수강생 캐릭터에 보인다 (리타게팅으로 팔 · 다리가 그 자리로 간다)
            //   강사 화면: 상대(수강생) 캐릭터 = 수강생 녹화 + 핀 · 수강생 화면: 내 캐릭터 = 내 녹화 + 핀
            bool showPin = pin != null && !playing;
            if (showPin && teacher) { pin.ApplyTo(shownPeer.Xyz, scratch.Xyz); CopyExtras(shownPeer, scratch); }
            if (peerAvatar != null) peerAvatar.ShowRecorded(showPin && teacher ? scratch : shownPeer);

            bool mineRec = (myRecorded || (showPin && !teacher)) && myTrack != null && myTrack.Sample(at, shownMine);
            if (mineRec && showPin && !teacher) { pin.ApplyTo(shownMine.Xyz, pinShown.Xyz); CopyExtras(shownMine, pinShown); }
            if (myAvatar != null) { if (mineRec) myAvatar.ShowRecorded(showPin && !teacher ? pinShown : shownMine); else myAvatar.EndRecorded(); }
            PoseFrame mine = mineRec ? shownMine : myAvatar != null ? myAvatar.Current : null;
            if (mine == null) return;

            // 수강생 자세 · 강사 자세. 핀이 있으면 그 관절에 닿은 뼈는 "수강생의 녹화에 핀을 입힌 자세"와 비교한다
            PoseFrame student = teacher ? shownPeer : mine, teach = teacher ? mine : shownPeer;
            float[] pinBase = null;
            if (pin != null)
            {
                if (teacher) pinBase = shownPeer.Xyz;
                else if (myTrack != null && myTrack.Sample(at, scratch)) pinBase = scratch.Xyz;
                if (pinBase != null) pin.ApplyTo(pinBase, pinned);
            }
            Compare(student, teach, pin != null && pinBase != null ? pin : null);
            if (DiffCount > 0 && playing) dirtyThisLoop = true;
        }

        void LiveDiff()
        {
            if (myAvatar == null || peerAvatar == null) return;
            Compare(teacher ? peerAvatar.Current : myAvatar.Current, teacher ? myAvatar.Current : peerAvatar.Current, null);
        }

        void Compare(PoseFrame student, PoseFrame teach, Pin pin)
        {
            ushort mask = PoseCompare.DiffMask(student.Xyz, teach.Xyz, diffThresholdDeg, out int count, out float worst, true, student.HeldMask, teach.HeldMask);
            if (pin != null)
                for (int k = 0; k < PoseCompare.Bones; k++)
                {
                    if (!pin.Has(PoseCompare.BoneB[k])) continue;
                    float deg = PoseCompare.Angle(student.Xyz, pinned, k);          // 같은 사람 · 같은 자리라 몸 방향은 맞추지 않는다
                    bool was = (mask & (1 << k)) != 0, now = deg > diffThresholdDeg;
                    if (was && !now) { mask &= (ushort)~(1 << k); count--; }
                    else if (!was && now) { mask |= (ushort)(1 << k); count++; }
                    if (deg > worst) worst = deg;
                }
            DiffMask = mask; DiffCount = count; DiffWorstDeg = worst;
            var stu = teacher ? peerAvatar : myAvatar; var tch = teacher ? myAvatar : peerAvatar;
            if (stu != null) stu.diffMask = mask;
            if (tch != null) tch.diffMask = 0;
        }

        // ── 체크포인트 목록 저장 (기록 폴더의 checkpoints.json). 서버에 올릴 때도 이 내용을 쓴다 ──
        [Serializable] class PinDto { public float atSec; public int[] joints; public float[] xyz; }
        [Serializable] class CheckpointDto { public int number; public float startSec, endSec; public PinDto[] pins; }
        [Serializable] class FileDto { public string format = "touching-checkpoints-1"; public CheckpointDto[] checkpoints; }

        void SaveCheckpoints()
        {
            if (Folder == null) return;
            try
            {
                var f = new FileDto { checkpoints = new CheckpointDto[checkpoints.Count] };
                for (int i = 0; i < checkpoints.Count; i++)
                {
                    var c = checkpoints[i];
                    var d = new CheckpointDto { number = c.Number, startSec = c.StartSec, endSec = c.EndSec, pins = new PinDto[c.Pins.Count] };
                    for (int p = 0; p < c.Pins.Count; p++)
                    {
                        var pin = c.Pins[p];
                        var js = new List<int>(); var xs = new List<float>();
                        for (int j = 0; j < Joints17.Count; j++)
                            if (pin.Has(j)) { js.Add(j); xs.Add(pin.Xyz[j * 3]); xs.Add(pin.Xyz[j * 3 + 1]); xs.Add(pin.Xyz[j * 3 + 2]); }
                        d.pins[p] = new PinDto { atSec = pin.AtSec, joints = js.ToArray(), xyz = xs.ToArray() };
                    }
                    f.checkpoints[i] = d;
                }
                File.WriteAllText(Path.Combine(Folder, CheckpointFile), JsonUtility.ToJson(f, true));
            }
            catch (Exception e) { Debug.LogWarning("[수업 기록] 체크포인트 목록을 저장하지 못했습니다: " + e.Message); }
        }

        void OnDisable() { End(); }
    }
}
