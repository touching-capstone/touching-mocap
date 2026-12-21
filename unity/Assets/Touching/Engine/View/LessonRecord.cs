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
//
// 수정안 5 (12/9, 최종 시나리오):
//   - 체크포인트 시작은 3·2·1 뒤 (countdownSec). 음악이 있으면 녹화와 함께 튼다(LessonMusic), 음악 자리는 Checkpoint.MusicStart
//   - 보기 = 따라 추기 (followLive): 강사는 녹화, 수강생은 지금 추는 춤. 다른 곳 = 수강생 실시간 vs 강사 녹화, 한 번에 diffShowMax개만
//   - 재생은 준비 preRollSec(1초) 뒤에 시작하고, 끝까지 가면 멈춘다(autoRepeat 끔). 다시 재생 = 다음 시도 (시도 1, 2, 3…)
//   - 시도마다 뼈별로 틀린 시간 비율을 남긴다 → MissRate · FrequentLine (자주 틀린 곳). 시도가 끝나 멈춰 있으면 무대가 진하기로 보인다
//   - 혼자 모드 (전시 체험): BeginSolo(폴더) → 강사 녹화 체크포인트를 혼자 따라 춘다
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
        [Tooltip("보는 중에 나도 녹화로 보인다 (끄면 나는 지금 추는 춤). 12/4 노트북 2대 시험: 멈췄는데 나만 계속 움직이는 게 헷갈려서 켬. followLive가 켜져 있으면 쓰지 않는다")]
        public bool myRecorded = true;
        [Tooltip("수정안 5 따라 추기: 보는 중에 강사는 녹화, 수강생은 지금 추는 춤 (다른 곳 = 수강생 실시간 vs 강사 녹화). 끄면 예전처럼 둘 다 녹화 + 핀")]
        public bool followLive = true;
        [Tooltip("체크포인트 시작을 누르면 이 시간(초) 세고 시작한다 (3·2·1)")]
        public float countdownSec = 3f;
        [Tooltip("재생을 누르면 이 시간(초) 뒤에 녹화 · 음악이 시작된다 (양쪽 화면이 같이 시작하게)")]
        public float preRollSec = 1f;
        [Tooltip("끝까지 가면 처음부터 되풀이한다. 끄면 멈추고, 다시 재생 = 다음 시도")]
        public bool autoRepeat = false;

        [Header("다른 곳")]
        [Tooltip("체크포인트를 보는 중에는 항상 계산한다. 실시간에서도 계산하려면 켠다")]
        public bool diffInLive = false;
        [Tooltip("뼈 방향이 이 각도(도) 넘게 다르면 다른 곳 (시작값)")]
        public float diffThresholdDeg = PoseCompare.DefaultThresholdDeg;
        [Tooltip("한 번에 보여 줄 다른 곳 수 (가장 많이 다른 것부터). 안무가: 한 번에 2~3개 핵심만")]
        public int diffShowMax = 3;
        [Tooltip("다른 곳 표시가 깜빡이지 않게 한 번 뜨면 이 시간(초)은 남긴다")]
        public float diffHoldSec = 0.3f;
        [Tooltip("시도 하나에서 이 비율 넘게 틀린 뼈를 \"틀린 뼈\"로 센다 (자주 틀린 곳)")]
        public float missRateMin = 0.15f;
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
        /// <summary>자동 확인용: 수업 폴더 자리를 바꾼다</summary>
        public static string RootOverride;
        public static string Root => RootOverride ?? (Application.isEditor
            ? Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/lessons"))
            : Path.Combine(Application.persistentDataPath, "lessons"));

        /// <summary>수업 기록을 시작한다. folder를 비우면 Root 아래에 시각 이름으로 만든다</summary>
        public bool Begin(string folder = null)
        {
            if (IsRecording) return true;
            if (solo) EndSolo();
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
            checkpoints.Clear(); marking = null; frames = 0; attempts.Clear(); countdownLeft = -1f; nextMusic = -1f;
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
        public int MarkingNumber => marking != null ? marking.Number : IsCountingDown ? countdownNumber : 0;
        /// <summary>남기는 중인 체크포인트 (음악 자리를 보려고). 없으면 null</summary>
        public Checkpoint Marking => marking;
        public float MarkingSeconds => marking != null ? LessonSeconds - marking.StartSec : 0f;
        /// <summary>체크포인트를 새로 남겼다 (정지를 눌렀을 때)</summary>
        public event Action<Checkpoint> OnCheckpoint;

        public Checkpoint Find(int number)
        {
            for (int i = 0; i < checkpoints.Count; i++) if (checkpoints[i].Number == number) return checkpoints[i];
            return null;
        }

        /// <summary>3·2·1을 세는 중인가 (그 뒤에 체크포인트가 시작된다)</summary>
        public bool IsCountingDown => countdownLeft >= 0f;
        /// <summary>시작까지 남은 초 (세는 중이 아니면 0)</summary>
        public float CountdownLeft => countdownLeft > 0f ? countdownLeft : 0f;
        /// <summary>다음 체크포인트를 녹화할 때 음악을 틀 자리(초). 앞 체크포인트가 끝난 자리에서 이어 간다. ResetMusic()으로 0</summary>
        public float NextMusicStart
        {
            get
            {
                if (nextMusic >= 0f) return nextMusic;
                Checkpoint last = null;
                for (int i = 0; i < checkpoints.Count; i++) if (last == null || checkpoints[i].Number > last.Number) last = checkpoints[i];
                return last != null ? last.MusicStart + last.Length : 0f;
            }
        }
        /// <summary>다음 체크포인트는 음악 처음(또는 그 자리)부터</summary>
        public void ResetMusic(float at = 0f) => nextMusic = Mathf.Max(0f, at);

        /// <summary>
        /// 체크포인트 시작. number를 비우면 다음 번호. countdown이면 countdownSec 세고 시작한다 (세는 중에 다시 부르면 취소).
        /// musicStart = 음악을 틀 자리 (음수면 NextMusicStart). 기록 중이 아니거나 이미 남기는 중이거나 보는 중이면 false
        /// </summary>
        public bool StartCheckpoint(int number = 0, bool countdown = true, float musicStart = -1f)
        {
            if (IsCountingDown) { countdownLeft = -1f; return false; }
            if (!IsRecording || IsMarking || IsViewing) return false;
            if (number <= 0) { number = 1; for (int i = 0; i < checkpoints.Count; i++) number = Mathf.Max(number, checkpoints[i].Number + 1); }
            if (Find(number) != null) return false;
            if (countdown && countdownSec > 0f) { countdownLeft = countdownSec; countdownNumber = number; countdownMusic = musicStart; return true; }
            marking = new Checkpoint { Number = number, StartSec = LessonSeconds, MusicStart = musicStart >= 0f ? musicStart : NextMusicStart };
            nextMusic = -1f;
            return true;
        }

        /// <summary>남기는 중인 체크포인트를 버린다 (목록에 남기지 않음). 3·2·1 중이면 그것도 취소. 버린 게 있으면 true</summary>
        public bool CancelCheckpoint()
        {
            if (IsCountingDown) { countdownLeft = -1f; return true; }
            if (!IsMarking) return false;
            marking = null;
            return true;
        }

        /// <summary>체크포인트 정지 → 목록에 남는다. 너무 짧으면 남기지 않고 null</summary>
        public Checkpoint StopCheckpoint()
        {
            if (IsCountingDown) { countdownLeft = -1f; return null; }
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
        /// <summary>끝낸 시도 수 = 지금 시도 번호 - 1 (보기 시작 · 구간 바꿈 뒤부터). 예전 이름 그대로 (화면이 "Loops + 1번째"로 보여 준다)</summary>
        public int Loops => loops;
        /// <summary>지금 시도 번호 (1부터)</summary>
        public int Attempt => loops + 1;
        /// <summary>시도를 끝까지 추고 멈춰 있다 (다시 재생 = 다음 시도)</summary>
        public bool AttemptDone => IsViewing && attemptDone;
        /// <summary>준비 시간(재생 전 1초) 중인가</summary>
        public bool InPreRoll => IsViewing && pos < loopFrom;
        /// <summary>혼자 모드 (강사 없이 녹화된 체크포인트를 따라 추기)</summary>
        public bool Solo => solo;
        /// <summary>다른 곳 없이 돈 바퀴 수 (수강생의 "통과" 판단용)</summary>
        public int CleanLoops => cleanLoops;

        /// <summary>체크포인트를 본다: 그 구간을 처음부터 되풀이. 없는 번호거나 남기는 중이면 false</summary>
        public bool View(int number)
        {
            var c = Find(number);
            if (c == null || IsMarking || Folder == null) return false;
            myLog?.Flush(); peerLog?.Flush();
            PoseTrack pt, mt;
            reviewTimes = null;
            if (solo)
            {
                pt = Load(soloTeacherPath, c); mt = null;
                if (review)
                {
                    // 내 동작 = 그 구간을 마지막으로 따라 춘 시도. 없으면(예전 기록) 강사가 시범을 남기던 순간의 내 동작
                    AttemptResult last = null;
                    foreach (var a in attempts) if (a.Number == number && a.Times != null && a.Times.Length > 0) last = a;
                    if (last != null)
                    {
                        float lo = float.MaxValue, hi = -1f;
                        foreach (float t in last.Times) if (t >= 0f) { lo = Mathf.Min(lo, t); hi = Mathf.Max(hi, t); }
                        if (hi > lo) mt = LoadRange(soloOtherPath, lo - 0.5f, hi + 0.5f);
                        if (mt != null && mt.Count > 0) { reviewTimes = last.Times; reviewFrom = last.From; } else mt = null;
                    }
                    if (mt == null) mt = Load(soloOtherPath, c);
                }
            }
            else { pt = Load(PeerPath, c); mt = Load(MyPath, c); }
            // 따라 추기에서는 강사 녹화만 있으면 된다 (수강생은 지금 추는 춤)
            var need = followLive && !solo && teacher ? mt : pt;
            if (need == null || need.Count == 0) { Debug.LogWarning("[수업 기록] 체크포인트 " + number + "의 " + (followLive ? "강사" : "상대") + " 기록이 없습니다"); return false; }
            Close();
            peerTrack = pt;
            myTrack = mt;
            viewing = c;
            pos = -preRollSec; playing = true; speed = 1f; loopFrom = 0f; loopTo = 0f;
            loops = 0; cleanLoops = 0; dirtyThisLoop = false; attemptDone = false;
            ResetAttemptCount();
            status = "체크포인트 " + number + " 보는 중";
            return true;
        }

        // 앞뒤 0.5초를 더 읽어서 다듬을 때 구간 끝도 자연스럽게
        PoseTrack Load(string path, Checkpoint c) => LoadRange(path, c.StartSec - 0.5f, c.EndSec + 0.5f);

        [Tooltip("체크포인트를 볼 때 녹화된 동작을 앞뒤 프레임까지 보고 다듬는다: 튐 · 못 본 관절 메우기, 떨림 줄이기, 뼈 길이 고정 (12/11)")]
        public bool smoothRecorded = true;
        /// <summary>다듬는 정도. null = 기본. 전시의 가상 강사는 이미 다듬은 자료라 거의 그대로 튼다 (기본값은 빠른 손동작을 튄 것으로 보고 깎는다, 12/17)</summary>
        public PoseTrackSmoother.Options smoothOptions;

        /// <summary>이미 다듬은 자료를 거의 그대로 트는 값 (기본값은 빠른 손동작을 튄 것으로 보고 깎아서 춤이 죽는다, 12/17)</summary>
        public static readonly PoseTrackSmoother.Options AsIs = new PoseTrackSmoother.Options { SpikeMeters = 10f, Sigma = 0.015f };
        /// <summary>tools/refine_lesson.py가 다듬어 둔 수업인가 (폴더에 refined 파일). 강사 자리의 원점 = 춤추는 자리 가운데</summary>
        public static bool IsRefined(string folder) => !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "refined"));

        PoseTrack LoadRange(string path, float from, float to)
        {
            if (path == null || !File.Exists(path)) return null;
            try
            {
                PoseTrack tr;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    tr = PoseLogReader.Read(fs, Mathf.Max(0f, from), to);
                if (smoothRecorded && tr != null)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    PoseTrackSmoother.Smooth(tr, IsRefined(Path.GetDirectoryName(path)) ? AsIs : smoothOptions);
                    Debug.Log($"[수업 기록] 녹화 다듬기 {tr.Count}칸 · {sw.ElapsedMilliseconds}ms");
                }
                return tr;
            }
            catch (Exception e) { Debug.LogWarning("[수업 기록] 읽지 못했습니다: " + e.Message); return null; }
        }

        /// <summary>체크포인트 보기를 끝내고 실시간으로</summary>
        public void Close()
        {
            if (!IsViewing) return;
            FinishAttempt();
            attemptDone = false;
            viewing = null; peerTrack = null; myTrack = null; reviewTimes = null;
            if (peerAvatar != null) { peerAvatar.EndRecorded(); peerAvatar.diffMask = 0; }
            if (myAvatar != null) { myAvatar.EndRecorded(); myAvatar.diffMask = 0; }
            DiffMask = 0; DiffCount = 0;
            status = IsRecording ? "기록 중" : "기록 안 함";
        }

        /// <summary>재생. 시도를 끝까지 추고 멈춰 있었으면 다음 시도를 준비 시간부터 시작한다</summary>
        public void Play(float playSpeed = 1f)
        {
            if (!IsViewing) return;
            if (attemptDone) NextAttempt();
            playing = true; speed = Mathf.Clamp(playSpeed, 0.1f, 4f);
        }
        public void Pause() { if (IsViewing) playing = false; }
        public void Seek(float seconds)
        {
            if (!IsViewing) return;
            pos = Mathf.Clamp(seconds, loopFrom - preRollSec, LoopTo);
            if (pos < LoopTo - 0.01f) attemptDone = false;
            dirtyThisLoop = true;
        }

        /// <summary>다음 시도: 준비 시간부터 다시 (상대 화면은 신호의 시도 번호로 따라온다)</summary>
        public void NextAttempt()
        {
            if (!IsViewing) return;
            FinishAttempt();
            loops++;
            pos = loopFrom - preRollSec; attemptDone = false; dirtyThisLoop = false;
            ResetAttemptCount();
        }

        /// <summary>지금 시도를 끝까지 춘 것으로 하고 멈춘다 (강사가 끝에 도착했다는 신호를 받았을 때)</summary>
        public void EndAttempt()
        {
            if (!IsViewing || attemptDone) return;
            pos = LoopTo; playing = false;
            FinishAttempt();
            attemptDone = true;
        }

        /// <summary>상대(강사)의 시도 번호에 맞춘다 (레슨 신호)</summary>
        public void FollowAttempt(int attempt, float position)
        {
            if (!IsViewing || attempt <= 0 || attempt == Attempt) return;
            if (attempt > Attempt && !attemptDone) FinishAttempt();
            loops = attempt - 1;
            pos = Mathf.Clamp(position, loopFrom - preRollSec, LoopTo); attemptDone = false; dirtyThisLoop = false;
            ResetAttemptCount();
        }

        /// <summary>그 안에서 되풀이할 구간 (초). to가 0 이하면 끝까지. 구간은 1초보다 짧아지지 않는다</summary>
        public void SetLoop(float from, float to)
        {
            if (!IsViewing) return;
            float len = viewing.Length;
            from = Mathf.Clamp(from, 0f, Mathf.Max(0f, len - 1f));
            to = to <= 0f || to >= len ? 0f : Mathf.Max(to, from + 1f);
            if (Mathf.Approximately(from, loopFrom) && Mathf.Approximately(to, loopTo)) return;
            loopFrom = from; loopTo = to;
            pos = Mathf.Clamp(pos, loopFrom - preRollSec, LoopTo);
            loops = 0; cleanLoops = 0; dirtyThisLoop = true; attemptDone = false;
            ResetAttemptCount();
        }

        // ───────────────────────── 4) 다른 곳 ─────────────────────────

        /// <summary>강사와 다른 뼈 (PoseCompare의 뼈 번호 비트). 수강생 몸 기준</summary>
        public ushort DiffMask { get; private set; }
        /// <summary>문턱을 넘은 뼈 전부 (보여 주는 것은 그중 diffShowMax개 = DiffMask). 시도 기록에 쓴다</summary>
        public ushort FullDiffMask { get; private set; }
        public int DiffCount { get; private set; }
        public float DiffWorstDeg { get; private set; }

        // ───────────────────────── 시도 기록 · 자주 틀린 곳 (수정안 5) ─────────────────────────

        public sealed class AttemptResult
        {
            public int Number, Attempt, Frames;
            /// <summary>뼈마다 틀린 프레임 수 (PoseCompare 뼈 번호)</summary>
            public int[] BoneFrames;
            /// <summary>구간의 어디서부터 췄는가 (초, 구간 시작 = 0)</summary>
            public float From;
            /// <summary>그 시도를 춘 때의 수업 시각: 구간 0.1초마다 하나 (없는 칸 = -1). 복습에서 "그때의 내 동작"을 찾는 데 쓴다</summary>
            public float[] Times;
            public float Rate(int bone) => Frames > 0 ? (float)BoneFrames[bone] / Frames : 0f;
        }

        /// <summary>뼈 이름 (PoseCompare 뼈 순서)</summary>
        public static readonly string[] BoneNames =
        {
            "허리", "등", "고개", "왼쪽 어깨", "왼팔 위", "왼팔 아래", "오른쪽 어깨", "오른팔 위", "오른팔 아래",
            "왼쪽 골반", "왼쪽 허벅지", "왼쪽 종아리", "오른쪽 골반", "오른쪽 허벅지", "오른쪽 종아리",
        };

        /// <summary>시도를 하나 끝냈다</summary>
        public event Action<AttemptResult> OnAttempt;
        /// <summary>남긴 시도 전부 (이 수업 · 혼자 모드면 이번 체험)</summary>
        public IReadOnlyList<AttemptResult> AllAttempts => attempts;

        /// <summary>그 체크포인트의 시도 수</summary>
        public int AttemptCount(int number) { int n = 0; foreach (var a in attempts) if (a.Number == number) n++; return n; }

        /// <summary>뼈마다 "시도 전체에서 틀린 시간 비율"의 평균 (0~1). into 길이 = PoseCompare.Bones. 시도가 없으면 false</summary>
        public bool MissRate(int number, float[] into)
        {
            Array.Clear(into, 0, into.Length);
            int n = 0;
            foreach (var a in attempts)
            {
                if (a.Number != number) continue;
                n++;
                for (int k = 0; k < PoseCompare.Bones; k++) into[k] += a.Rate(k);
            }
            if (n == 0) return false;
            for (int k = 0; k < PoseCompare.Bones; k++) into[k] /= n;
            return true;
        }

        /// <summary>그 뼈가 "많이 틀린"(missRateMin 넘게) 시도 수</summary>
        public int MissCount(int number, int bone) { int c = 0; foreach (var a in attempts) if (a.Number == number && a.Rate(bone) > missRateMin) c++; return c; }

        /// <summary>자주 틀린 곳 한 줄 ("자주 틀린 곳: 왼팔 아래 3번 중 2번 · …"). 시도가 없으면 빈 글</summary>
        public string FrequentLine(int number, int max = 3)
        {
            if (!MissRate(number, rateScratch)) return "";
            int total = AttemptCount(number);
            var sb = new System.Text.StringBuilder();
            ushort used = 0;
            for (int n = 0; n < max; n++)
            {
                int best = -1;
                for (int k = 0; k < PoseCompare.Bones; k++)
                    if ((used & (1 << k)) == 0 && rateScratch[k] > missRateMin && (best < 0 || rateScratch[k] > rateScratch[best])) best = k;
                if (best < 0) break;
                used |= (ushort)(1 << best);
                sb.Append(sb.Length == 0 ? "자주 틀린 곳: " : " · ").Append(BoneNames[best]).Append(' ').Append(MissCount(number, best)).Append('/').Append(total).Append("번");
            }
            return sb.Length == 0 ? $"시도 {total}번 · 크게 틀린 곳 없이 잘 맞았어요" : sb.ToString();
        }

        /// <summary>시도를 끝내고 멈춰 있어 "자주 틀린 곳"을 몸에 진하기로 보여 줄 때인가</summary>
        public bool ShowHeat => IsViewing && attemptDone && AttemptCount(viewing.Number) > 0;
        /// <summary>ShowHeat일 때 그 뼈의 진하기 (0~1 = 틀린 시간 비율 평균)</summary>
        public float Heat(int bone) => IsViewing && MissRate(viewing.Number, rateScratch) ? rateScratch[bone] : 0f;

        /// <summary>시도 기록을 지운다 (혼자 모드에서 다음 관람객)</summary>
        public void ClearAttempts() { attempts.Clear(); loops = 0; cleanLoops = 0; ResetAttemptCount(); }

        // ───────────────────────── 혼자 모드 (전시 체험, 수정안 5) ─────────────────────────

        [Header("혼자 모드")]
        [Tooltip("혼자 모드에서 쓸 수업 기록 폴더 (비우면 data/lessons에서 강사 녹화가 있는 가장 최근 것)")]
        public string soloFolder = "";

        /// <summary>
        /// 강사 없이, 예전에 강사가 남긴 체크포인트를 혼자 따라 춘다. folder를 비우면 soloFolder → 가장 최근 강사 기록.
        /// 그 뒤로는 View(번호) · Play() · NextAttempt()를 그대로 쓴다. 수업 기록 중이면 못 한다
        /// </summary>
        public bool BeginSolo(string folder = null)
        {
            if (IsRecording) { status = "수업 중에는 혼자 모드를 못 켜요"; return false; }
            if (string.IsNullOrEmpty(folder)) folder = string.IsNullOrEmpty(soloFolder) ? LatestTeacherFolder() : soloFolder;
            if (string.IsNullOrEmpty(folder) || !ReadFolder(folder, out var list, out string track)) { status = "강사가 남긴 체크포인트가 없어요 (data/lessons)"; return false; }
            Close();
            checkpoints.Clear(); checkpoints.AddRange(list);
            Folder = folder; soloTeacherPath = Path.Combine(folder, track);
            solo = true; attempts.Clear();
            status = "혼자 모드 · 체크포인트 " + checkpoints.Count + "개";
            return true;
        }

        /// <summary>복습 모드인가 (BeginReview)</summary>
        public bool Review => review;
        bool review;
        string soloOtherPath;

        /// <summary>
        /// 복습: 예전 수업의 구간을 다시 본다. 강사 시범(녹화)과 그때의 수강생 동작(녹화)을 같이 재생한다.
        /// 따라 추기가 아니다 — 카메라가 필요 없고 시도를 세지 않는다. 끝내기 = EndSolo()
        /// </summary>
        public bool BeginReview(string folder = null)
        {
            if (!BeginSolo(folder)) return false;
            review = true;
            ReadFolder(Folder, out _, out _, attempts);   // 그 수업의 시도 기록 (교정 횟수 · 내 동작 찾기)
            string teacherFile = Path.GetFileName(soloTeacherPath);
            soloOtherPath = Path.Combine(Folder, teacherFile == MyFile ? PeerFile : MyFile);
            status = "복습 · 구간 " + checkpoints.Count + "개";
            return true;
        }

        public void EndSolo()
        {
            review = false; soloOtherPath = null;
            if (!solo) return;
            Close();
            solo = false; checkpoints.Clear(); attempts.Clear(); Folder = null; soloTeacherPath = null;
            status = "기록 안 함";
        }

        /// <summary>복습 목록의 한 줄 = 수업 하나</summary>
        public sealed class LessonInfo
        {
            public string Folder;
            public DateTime When;
            /// <summary>그 수업에서 남긴 구간(체크포인트) 수</summary>
            public int Parts;
        }

        /// <summary>복습할 수 있는 수업들 (강사 녹화와 구간이 있는 것), 최근 것부터</summary>
        public static List<LessonInfo> ListLessons()
        {
            var result = new List<LessonInfo>();
            try
            {
                if (!Directory.Exists(Root)) return result;
                var dirs = Directory.GetDirectories(Root);
                Array.Sort(dirs, StringComparer.Ordinal);
                for (int i = dirs.Length - 1; i >= 0; i--)
                {
                    if (!ReadFolder(dirs[i], out var list, out _)) continue;
                    string name = Path.GetFileName(dirs[i]);   // lesson_yyyyMMdd_HHmmss…
                    if (name.Length < 22 || !DateTime.TryParseExact(name.Substring(7, 15), "yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var when))
                        when = Directory.GetCreationTime(dirs[i]);
                    result.Add(new LessonInfo { Folder = dirs[i], When = when, Parts = list.Count });
                }
                // 다듬어 둔 수업이 있으면(전시 PC) 그것만 보여 준다 → 같은 날의 원본 · 시험 수업을 잘못 열지 않게
                if (result.Exists(l => IsRefined(l.Folder))) result.RemoveAll(l => !IsRefined(l.Folder));
            }
            catch (Exception e) { Debug.LogWarning("[수업 기록] 수업 목록을 읽지 못했습니다: " + e.Message); }
            return result;
        }

        /// <summary>data/lessons(또는 앱 데이터)에서 강사 녹화와 체크포인트가 있는 가장 최근 폴더. 없으면 null</summary>
        public static string LatestTeacherFolder()
        {
            try
            {
                if (!Directory.Exists(Root)) return null;
                var dirs = Directory.GetDirectories(Root);
                Array.Sort(dirs, StringComparer.Ordinal);
                for (int i = dirs.Length - 1; i >= 0; i--)
                    if (ReadFolder(dirs[i], out var list, out _) && list.Count > 0) return dirs[i];
            }
            catch (Exception e) { Debug.LogWarning("[수업 기록] 혼자 모드 폴더를 찾지 못했습니다: " + e.Message); }
            return null;
        }

        // 기록 폴더의 체크포인트 목록과 강사 녹화 파일 이름 (예전 형식 = 강사 정보가 없어서 못 쓴다)
        static bool ReadFolder(string folder, out List<Checkpoint> list, out string teacherTrack) => ReadFolder(folder, out list, out teacherTrack, null);

        static bool ReadFolder(string folder, out List<Checkpoint> list, out string teacherTrack, List<AttemptResult> tries)
        {
            list = new List<Checkpoint>(); teacherTrack = null;
            string path = Path.Combine(folder, CheckpointFile);
            if (!File.Exists(path)) return false;
            try
            {
                var f = JsonUtility.FromJson<FileDto>(File.ReadAllText(path));
                if (f == null || f.checkpoints == null || string.IsNullOrEmpty(f.teacherTrack)) return false;
                var tp = Path.Combine(folder, f.teacherTrack);
                if (!File.Exists(tp) || new FileInfo(tp).Length < 64) return false;
                teacherTrack = f.teacherTrack;
                foreach (var d in f.checkpoints) list.Add(new Checkpoint { Number = d.number, StartSec = d.startSec, EndSec = d.endSec, MusicStart = d.musicStart });
                if (tries != null && f.attempts != null)
                    foreach (var a in f.attempts)
                        if (a.boneFrames != null && a.boneFrames.Length == PoseCompare.Bones)
                            tries.Add(new AttemptResult { Number = a.number, Attempt = a.attempt, Frames = a.frames, BoneFrames = a.boneFrames, From = a.from, Times = a.times });
                return list.Count > 0;
            }
            catch (Exception) { return false; }
        }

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
        readonly float[] degs = new float[PoseCompare.Bones], holdUntil = new float[PoseCompare.Bones], rateScratch = new float[PoseCompare.Bones];
        readonly int[] boneFrames = new int[PoseCompare.Bones];
        readonly List<AttemptResult> attempts = new List<AttemptResult>();
        int attemptFrames, countdownNumber;
        bool attemptRecorded, attemptDone, solo;
        const float AttemptStep = 0.1f;
        readonly List<float> attemptTimes = new List<float>();
        float[] reviewTimes;
        float reviewFrom;
        float countdownLeft = -1f, nextMusic = -1f, countdownMusic = -1f;
        string soloTeacherPath;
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
            if (countdownLeft >= 0f)
            {
                countdownLeft -= Time.unscaledDeltaTime;
                if (countdownLeft < 0f) { countdownLeft = -1f; StartCheckpoint(countdownNumber, false, countdownMusic); }   // 3·2·1 뒤에도 정한 음악 자리 (12/14 고침: 예전엔 버려서 다음 자리로 감)
            }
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
                    FinishAttempt();
                    if (autoRepeat)
                    {
                        pos = loopFrom + Mathf.Min(pos - to, Mathf.Max(0f, to - loopFrom));
                        loops++;
                        dirtyThisLoop = false;
                        ResetAttemptCount();
                    }
                    else { pos = to; playing = false; attemptDone = true; }
                }
            }
            float at = viewing.StartSec + Mathf.Max(pos, loopFrom);
            if (review) { StepReview(at); return; }
            if (followLive || solo) { StepFollow(at); return; }
            if (peerTrack == null || !peerTrack.Sample(at, shownPeer)) return;
            var pin = ActivePin;
            // 멈춰 있고 핀이 있으면 "잡아 준 자세"를 수강생 캐릭터에 보인다 (리타게팅으로 팔 · 다리가 그 자리로 간다)
            //   강사 화면: 상대(수강생) 캐릭터 = 수강생 녹화 + 핀 · 수강생 화면: 내 캐릭터 = 내 녹화 + 핀
            bool showPin = pin != null && !playing;
            if (showPin && teacher) { pin.ApplyTo(shownPeer.Xyz, scratch.Xyz); CopyExtras(shownPeer, scratch); }
            if (peerAvatar != null) peerAvatar.ShowRecorded(showPin && teacher ? scratch : shownPeer);

            float myAt = review && reviewTimes != null ? ReviewTime(Mathf.Max(pos, loopFrom)) : at;
            bool mineRec = (myRecorded || review || (showPin && !teacher)) && myTrack != null && myTrack.Sample(myAt, shownMine);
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
            if (FullDiffMask != 0 && playing && pos >= loopFrom) dirtyThisLoop = true;
            if (playing && pos >= loopFrom && !review) CountAttempt();
        }

        // 복습: 강사 녹화(peerTrack) + 수강생 녹화(myTrack)를 같이 튼다. 캐릭터는 역할을 따른다:
        // 내가 수강생이면 강사 = 상대 캐릭터 · 수강생 = 내 캐릭터, 내가 강사면 그 반대 (색이 역할과 맞게, 12/10)
        void StepReview(float at)
        {
            var tAv = teacher ? myAvatar : peerAvatar;
            var sAv = teacher ? peerAvatar : myAvatar;
            float sAt = reviewTimes != null ? ReviewTime(Mathf.Max(pos, loopFrom)) : at;
            bool tOk = peerTrack != null && peerTrack.Sample(at, shownPeer);
            bool sOk = myTrack != null && myTrack.Sample(sAt, shownMine);
            if (tAv != null) { if (tOk) tAv.ShowRecorded(shownPeer); else tAv.EndRecorded(); }
            if (sAv != null) { if (sOk) sAv.ShowRecorded(shownMine); else sAv.EndRecorded(); }
            if (tOk && sOk) Compare(shownMine, shownPeer, null);
            else { DiffMask = 0; FullDiffMask = 0; DiffCount = 0; }
        }

        // 복습: 구간의 자리(pos) → 그 시도를 춘 때의 수업 시각
        float ReviewTime(float p)
        {
            float x = Mathf.Max(0f, (p - reviewFrom) / AttemptStep);
            int i = Mathf.Min(Mathf.FloorToInt(x), reviewTimes.Length - 1);
            float frac = Mathf.Clamp01(x - i);
            while (i > 0 && reviewTimes[i] < 0f) { i--; frac = 1f; }
            while (i < reviewTimes.Length - 1 && reviewTimes[i] < 0f) { i++; frac = 0f; }
            return reviewTimes[i] + frac * AttemptStep;
        }

        // 따라 추기 (수정안 5): 강사 캐릭터 = 녹화, 수강생 캐릭터 = 지금 추는 춤. 수강생 실시간을 강사 녹화와 비교한다
        void StepFollow(float at)
        {
            bool iTeach = teacher && !solo;
            var tTrack = iTeach ? myTrack : peerTrack;
            var tAv = iTeach ? myAvatar : peerAvatar;
            var sAv = iTeach ? peerAvatar : myAvatar;
            if (tTrack == null || !tTrack.Sample(at, shownPeer)) return;
            if (tAv != null) tAv.ShowRecorded(shownPeer);
            if (sAv != null && sAv.IsRecorded) sAv.EndRecorded();
            if (sAv == null || !sAv.IsConnected)
            {
                DiffMask = 0; FullDiffMask = 0; DiffCount = 0;
                if (sAv != null) sAv.diffMask = 0;
                return;
            }
            Compare(sAv.Current, shownPeer, null);
            bool counting = playing && pos >= loopFrom;
            if (FullDiffMask != 0 && counting) dirtyThisLoop = true;
            if (counting) CountAttempt();
        }

        /// <summary>
        /// 지금(또는 마지막) 시도에서 강사와 가장 오래 달랐던 팔 · 다리 뼈 (PoseCompare 번호). 다른 곳이 없으면 -1.
        /// 강사가 어디를 짚어 줄지 고를 때 쓴다 (12/16). 몸통 · 어깨 · 골반은 짚기 어려워서 뺀다
        /// </summary>
        public int WorstLimb()
        {
            if (viewing == null) return -1;
            int[] f = attemptFrames >= 10 ? boneFrames : null;
            if (f == null) foreach (var a in attempts) if (a.Number == viewing.Number) f = a.BoneFrames;
            if (f == null) return -1;
            int best = -1;
            foreach (int k in Limbs) if (f[k] > 0 && (best < 0 || f[k] > f[best])) best = k;
            return best;
        }
        static readonly int[] Limbs = { 4, 5, 7, 8, 10, 11, 13, 14 };

        // ── 시도 기록 (수정안 5): 시도마다 뼈별로 "틀린 시간" 프레임 수를 센다 ──
        void CountAttempt()
        {
            attemptFrames++;
            if (IsRecording)
            {
                int ti = Mathf.FloorToInt((pos - loopFrom) / AttemptStep);
                if (ti >= 0 && ti < 6000) { while (attemptTimes.Count <= ti) attemptTimes.Add(-1f); attemptTimes[ti] = LessonSeconds; }
            }
            for (int k = 0; k < PoseCompare.Bones; k++) if ((FullDiffMask & (1 << k)) != 0) boneFrames[k]++;
        }

        void ResetAttemptCount()
        {
            attemptFrames = 0; attemptRecorded = false; attemptTimes.Clear();
            Array.Clear(boneFrames, 0, boneFrames.Length);
        }

        // 지금 시도를 남긴다 (한 번만). 너무 짧으면(10프레임 미만) 남기지 않는다
        void FinishAttempt()
        {
            if (attemptRecorded || viewing == null) return;
            attemptRecorded = true;
            if (review || attemptFrames < 10) return;   // 복습은 시도가 아니다
            var a = new AttemptResult { Number = viewing.Number, Attempt = Attempt, Frames = attemptFrames, BoneFrames = (int[])boneFrames.Clone(), From = loopFrom, Times = attemptTimes.ToArray() };
            attempts.Add(a);
            if (!dirtyThisLoop) cleanLoops++;
            if (!solo) SaveCheckpoints();
            OnAttempt?.Invoke(a);
        }

        void LiveDiff()
        {
            if (myAvatar == null || peerAvatar == null) return;
            Compare(teacher ? peerAvatar.Current : myAvatar.Current, teacher ? myAvatar.Current : peerAvatar.Current, null);
        }

        void Compare(PoseFrame student, PoseFrame teach, Pin pin)
        {
            float yaw = PoseCompare.BodyYaw(teach.Xyz) - PoseCompare.BodyYaw(student.Xyz);
            uint skip = student.HeldMask | teach.HeldMask;
            ushort full = 0; float worst = 0f;
            for (int k = 0; k < PoseCompare.Bones; k++)
            {
                degs[k] = 0f;
                if ((skip & ((1u << PoseCompare.BoneA[k]) | (1u << PoseCompare.BoneB[k]))) != 0) continue;
                float deg = pin != null && pin.Has(PoseCompare.BoneB[k])
                    ? PoseCompare.Angle(student.Xyz, pinned, k)                      // 같은 사람 · 같은 자리라 몸 방향은 맞추지 않는다
                    : PoseCompare.Angle(student.Xyz, teach.Xyz, k, yaw);
                degs[k] = deg;
                if (deg > worst) worst = deg;
                if (deg > diffThresholdDeg) full |= (ushort)(1 << k);
            }
            FullDiffMask = full;
            // 보여 줄 것: 한 번에 diffShowMax개까지 (안무가: 2~3개). 깜빡이지 않게 이미 떠 있는 뼈는 diffHoldSec 동안
            // (아직 어느 정도 다르면) 먼저 남기고, 남은 자리를 가장 많이 다른 뼈로 채운다
            float now = Time.unscaledTime;
            int max = Mathf.Max(1, diffShowMax);
            ushort mask = 0; int count = 0;
            while (count < max)
            {
                int best = -1;
                for (int k = 0; k < PoseCompare.Bones; k++)
                    if ((mask & (1 << k)) == 0 && holdUntil[k] > now && degs[k] > diffThresholdDeg * 0.7f && (best < 0 || degs[k] > degs[best])) best = k;
                if (best < 0) break;
                mask |= (ushort)(1 << best); count++;
                if ((full & (1 << best)) != 0) holdUntil[best] = now + diffHoldSec;
            }
            while (count < max)
            {
                int best = -1;
                for (int k = 0; k < PoseCompare.Bones; k++)
                    if ((full & (1 << k)) != 0 && (mask & (1 << k)) == 0 && (best < 0 || degs[k] > degs[best])) best = k;
                if (best < 0) break;
                mask |= (ushort)(1 << best); count++;
                holdUntil[best] = now + diffHoldSec;
            }
            DiffMask = mask; DiffCount = count; DiffWorstDeg = worst;
            var stu = teacher ? peerAvatar : myAvatar; var tch = teacher ? myAvatar : peerAvatar;
            if (stu != null) stu.diffMask = mask;
            if (tch != null) tch.diffMask = 0;
        }

        // ── 체크포인트 목록 저장 (기록 폴더의 checkpoints.json). 서버에 올릴 때도 이 내용을 쓴다 ──
        [Serializable] class PinDto { public float atSec; public int[] joints; public float[] xyz; }
        [Serializable] class CheckpointDto { public int number; public float startSec, endSec, musicStart; public PinDto[] pins; }
        [Serializable] class AttemptDto { public int number, attempt, frames; public int[] boneFrames; public float from; public float[] times; }
        [Serializable] class FileDto
        {
            public string format = "touching-checkpoints-1";
            /// <summary>강사 동작이 든 파일 (me.tpl = 이 컴퓨터가 강사, peer.tpl = 상대가 강사). 혼자 모드가 쓴다</summary>
            public string teacherTrack;
            public CheckpointDto[] checkpoints;
            public AttemptDto[] attempts;
        }

        void SaveCheckpoints()
        {
            if (Folder == null || solo) return;
            try
            {
                var f = new FileDto { teacherTrack = teacher ? MyFile : PeerFile, checkpoints = new CheckpointDto[checkpoints.Count], attempts = new AttemptDto[attempts.Count] };
                for (int i = 0; i < attempts.Count; i++)
                    f.attempts[i] = new AttemptDto { number = attempts[i].Number, attempt = attempts[i].Attempt, frames = attempts[i].Frames, boneFrames = attempts[i].BoneFrames, from = attempts[i].From, times = attempts[i].Times };
                for (int i = 0; i < checkpoints.Count; i++)
                {
                    var c = checkpoints[i];
                    var d = new CheckpointDto { number = c.Number, startSec = c.StartSec, endSec = c.EndSec, musicStart = c.MusicStart, pins = new PinDto[c.Pins.Count] };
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
