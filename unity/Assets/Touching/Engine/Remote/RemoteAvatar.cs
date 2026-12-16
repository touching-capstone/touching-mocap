// 상대(원격) 캐릭터: PoseFrame을 넣으면 움직인다. (B → C, #66)
//
// 사용법 (C)
//   1) RemoteAvatar.prefab을 씬에 놓는다 (안에 캐릭터 Human_Men이 들어 있음, 12/9)
//   2) LiveKit 데이터를 받으면
//        avatar.TryPush(bytes, length);   // PoseCodec 280바이트 그대로 (터칭 패킷이 아니면 false, 무시됨)
//      또는 이미 풀어 둔 PoseFrame이면
//        avatar.Push(frame);
//   3) 끝. 순서가 뒤집힌 프레임은 버리고, 한 화면 프레임에 여러 개가 오면 마지막 것만 쓴다.
//
// - 다른 스레드에서 불러도 된다 (최신 값만 보관하고 Update에서 적용)
// - 멈춤 · 되감기 · 느리게 (#166): 받은 자세를 최근 historySec초 동안 쌓아 둔다 (PoseHistory)
//     Pause() = 지금 보이는 자세로 정지 · SeekBehind(초) = 가장 새 기록에서 그만큼 앞 · Play(속도) = 거기서부터 다시 재생 · GoLive() = 실시간으로
//     멈춰 둔 동안은 기록이 흐르지 않는다 (오래 멈춰 두어도 그 앞 장면이 남는다). 재생 중에는 다시 쌓인다 → 1배로 재생하면 그만큼 늦은 화면이 이어진다
//     돌려 보는 동안에도 Current(보낼 자세)와 IsConnected는 실시간 그대로다. 화면에 보이는 자세는 Shown
// - character(Humanoid 리타게터)가 없으면 막대 인형으로 그린다
// - 캐릭터 교체: Human_Men 자리에 다른 Humanoid 캐릭터 + BodycheckRetargeter를 넣고 character에 연결
using Touching.Core;
using Touching.Retarget;
using UnityEngine;

namespace Touching.Remote
{
    public class RemoteAvatar : MonoBehaviour
    {
        [Header("캐릭터")]
        [Tooltip("Humanoid 캐릭터의 리타게터. 비우면 막대 인형만 그린다")]
        public BodycheckRetargeter character;
        [Tooltip("캐릭터가 있어도 막대 인형을 같이 그린다 (비교·디버그용)")]
        public bool alwaysShowStick = false;
        [Tooltip("거울처럼 좌우를 뒤집는다 (내 오른손 = 화면 오른쪽)")]
        public bool mirror = false;

        [Header("연결")]
        [Tooltip("이 시간(초) 동안 프레임이 안 오면 '끊김'으로 본다. 다시 오면 순서 번호를 새로 시작한다")]
        public float timeoutSec = 1f;

        [Header("자세 기록 (멈춤 · 되감기)")]
        [Tooltip("최근 이 시간(초)만큼의 자세를 쌓아 둔다. 0이면 쌓지 않는다 (멈춤 · 되감기 안 됨)")]
        public float historySec = 30f;

        [Header("막대 인형")]
        public Color stickColor = new Color(0.25f, 0.8f, 1f, 1f);
        [Tooltip("못 잡아서 이전 값을 유지 중인 관절")]
        public Color heldColor = new Color(1f, 0.3f, 0.3f, 1f);
        [Tooltip("강사와 다른 곳(diffMask)인 뼈의 색")]
        public Color diffColor = new Color32(0xFF, 0x4D, 0x5E, 0xFF);
        public float jointSize = 0.06f;
        public float boneWidth = 0.035f;

        [Header("상태 (보기용)")]
        [SerializeField] bool connected;
        [SerializeField] int received;
        [Tooltip("순서가 뒤집혀 버린 프레임 수")]
        [SerializeField] int droppedLate;
        [Tooltip("못 잡아 이전 값을 유지 중인 관절 수 (17개 중)")]
        [SerializeField] int heldJoints;

        /// <summary>마지막 프레임이 timeoutSec 안에 왔는가</summary>
        public bool IsConnected => connected;

        /// <summary>
        /// 캐릭터 바꾸기 (12/8): Humanoid 모델(FBX 프리팹)을 새로 놓고 리타게터 설정을 옮긴 뒤 예전 캐릭터를 지운다.
        /// 받는 자세 · 기록은 그대로라 바로 이어서 움직인다. 바꾼 뒤 LessonStage는 색 · 뼈를 다시 읽어야 한다 (stage.SetCharacter가 한다).
        /// </summary>
        public BodycheckRetargeter SetCharacter(GameObject model)
        {
            if (model == null) return character;
            var old = character;
            var go = Instantiate(model, transform);
            go.name = model.name;
            go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            var anim = go.GetComponent<Animator>();
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman)
            {
                Debug.LogError($"[캐릭터] {model.name}은 Humanoid가 아닙니다 (FBX Import Settings → Rig → Humanoid)");
                Destroy(go);
                return character;
            }
            anim.runtimeAnimatorController = null;
            var rt = go.AddComponent<BodycheckRetargeter>();
            rt.clipJson = null;
            if (old != null)
            {
                rt.source = old.source; rt.smoothing = old.smoothing; rt.rootMotion = old.rootMotion; rt.homeAtOrigin = old.homeAtOrigin; rt.homeRange = old.homeRange;
                rt.groundFeet = old.groundFeet; rt.jump = old.jump; rt.mirror = old.mirror; rt.placeOffset = old.placeOffset;
                rt.hands = old.hands; rt.forearmTwist = old.forearmTwist; rt.wristLimit = old.wristLimit;
                rt.kneePlane = old.kneePlane; rt.kneeTwistLimit = old.kneeTwistLimit;
                rt.feet = old.feet; rt.footLimit = old.footLimit; rt.fingers = old.fingers; rt.handSmoothing = old.handSmoothing; rt.handFadeSec = old.handFadeSec;
                rt.shoulderGain = old.shoulderGain; rt.shoulderUpMax = old.shoulderUpMax; rt.shoulderDownMax = old.shoulderDownMax; rt.shoulderForget = old.shoulderForget;
                rt.drawJoints = old.drawJoints; rt.jointColor = old.jointColor; rt.heldColor = old.heldColor;
                rt.enabled = old.enabled;
                Destroy(old.gameObject);
            }
            character = rt;
            return rt;
        }
        /// <summary>받은(적용 대기 포함) 프레임 수</summary>
        public int Received => received;
        /// <summary>마지막으로 받은 자세 = 실시간 (읽기 전용으로 쓸 것). 돌려 보는 중에도 실시간 값이다 → 상대에게 보낼 때 쓴다</summary>
        public PoseFrame Current => current;
        /// <summary>지금 화면에 보이는 자세 (실시간이면 Current와 같다)</summary>
        public PoseFrame Shown => showRecorded ? recorded : live ? current : review;

        // ───────── 멈춤 · 되감기 · 느리게 (#166) ─────────
        /// <summary>실시간을 보여 주는 중인가 (false = 기록을 돌려 보는 중)</summary>
        public bool IsLive => live;
        /// <summary>기록을 돌려 보다가 멈춰 있는가</summary>
        public bool IsPaused => !live && !playing;
        /// <summary>돌려 보는 속도 (1 = 그대로, 0.5 = 느리게). 실시간이면 1</summary>
        public float Speed => live ? 1f : speed;
        /// <summary>보이는 자세가 가장 새 기록보다 몇 초 앞인가 (실시간이면 0)</summary>
        public float Behind { get { if (live) return 0f; lock (gate) return history == null ? 0f : Mathf.Max(0f, (float)(history.Newest - reviewTime)); } }
        /// <summary>되감을 수 있는 길이 (초)</summary>
        public float HistorySeconds { get { lock (gate) return history == null ? 0f : (float)history.Span; } }

        /// <summary>지금 보이는 자세로 멈춘다. 쌓인 기록이 없으면 false</summary>
        public bool Pause()
        {
            lock (gate)
            {
                if (history == null || history.Count == 0) return false;
                if (live) { live = false; reviewTime = history.Newest; history.Sample(reviewTime, review); }
                playing = false;
                Freeze(true);
            }
            reviewDirty = true;
            return true;
        }

        /// <summary>돌려 보는 자리에서 재생한다 (speed 1 = 그대로, 0.5 = 느리게, 2 = 빠르게). 실시간이었으면 지금부터 그 속도로. 가장 새 기록을 따라잡으면 실시간으로 돌아간다</summary>
        public bool Play(float playSpeed = 1f)
        {
            lock (gate)
            {
                if (history == null || history.Count == 0) return false;
                if (live) { live = false; reviewTime = history.Newest; history.Sample(reviewTime, review); }
                speed = Mathf.Clamp(playSpeed, 0.05f, 4f);
                playing = true;
                Freeze(false);
            }
            reviewDirty = true;
            return true;
        }

        /// <summary>가장 새 기록에서 seconds초 앞으로 간다 (0 = 가장 새 것). 멈춤 · 재생 상태는 그대로, 실시간이었으면 멈춘 채로</summary>
        public bool SeekBehind(float seconds)
        {
            lock (gate)
            {
                if (history == null || history.Count == 0) return false;
                if (live) { live = false; playing = false; Freeze(true); }
                reviewTime = System.Math.Max(history.Oldest, history.Newest - System.Math.Max(0f, seconds));
                history.Sample(reviewTime, review);
            }
            reviewDirty = true;
            return true;
        }

        // ── 수업 기록에서 꺼낸 자세 보기 (체크포인트, 결정 0023) ──
        /// <summary>수업 기록에서 꺼낸 자세를 보여 주는 중인가</summary>
        public bool IsRecorded => showRecorded;

        /// <summary>
        /// 수업 기록에서 꺼낸 자세를 화면에 보인다 (매 프레임 불러 준다). 실시간 자세는 계속 받아서 Current와 최근 기록에 쌓인다.
        /// 최근 30초 돌려 보기(Pause · Play)보다 먼저다. EndRecorded()로 돌아간다. 메인 스레드에서 부른다
        /// </summary>
        public void ShowRecorded(PoseFrame f)
        {
            if (f == null) return;
            recorded.CopyFrom(f);
            showRecorded = true; recordedDirty = true;
        }

        public void EndRecorded()
        {
            if (!showRecorded) return;
            showRecorded = false;
            liveDirty = true; reviewDirty = true;
        }

        /// <summary>강사와 "다른 곳"인 뼈 (PoseCompare의 뼈 번호 비트). 막대 인형에서 그 뼈를 diffColor로 칠한다. 0 = 없음</summary>
        [System.NonSerialized] public ushort diffMask;

        /// <summary>실시간으로 돌아간다 (최신 자세부터 이어진다)</summary>
        public void GoLive()
        {
            lock (gate)
            {
                if (live) return;
                live = true; playing = false; speed = 1f;
                Freeze(false);
            }
            liveDirty = true;
        }

        // 멈춰 둔 동안은 기록 시계가 흐르지 않게 한다 (gate 안에서 부른다)
        void Freeze(bool on)
        {
            if (on == frozen) return;
            double now = Clock();
            if (on) frozenAt = now; else frozenTotal += now - frozenAt;
            frozen = on;
        }

        static readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        static double Clock() => watch.Elapsed.TotalSeconds;

        const int N = Joints17.Count;

        // 받는 쪽(다른 스레드 가능) → Update 사이에 최신 1개만 보관
        readonly object gate = new object();
        readonly PoseFrame pending = new PoseFrame();
        readonly PoseFrame decodeBuf = new PoseFrame();
        bool hasPending, hasSeq;
        ushort lastSeq;
        float lastRecvTime = -999f;   // Update에서만 읽고 쓴다
        volatile bool gotSinceUpdate;

        readonly PoseFrame current = new PoseFrame();
        readonly PoseFrame review = new PoseFrame();   // 돌려 보는 중에 화면에 보이는 자세
        readonly PoseFrame recorded = new PoseFrame(); // 수업 기록에서 꺼낸 자세 (체크포인트 보기)
        bool showRecorded, recordedDirty;
        PoseHistory history;                            // gate 안에서만 만진다
        bool live = true, playing, frozen;
        float speed = 1f;
        double reviewTime, frozenAt, frozenTotal;       // 기록 시각 = Clock() - frozenTotal (멈춰 둔 시간을 뺀 것)
        volatile bool reviewDirty, liveDirty;
        readonly float[] joints51 = new float[N * 3];
        readonly bool[] held = new bool[N];
        bool hasCurrent;

        // 막대 인형
        Transform stickRoot;
        Transform[] jointObjs, boneObjs;
        Renderer[] jointRs, boneRs;
        MaterialPropertyBlock mpb;
        Vector3 root0;
        bool hasRoot0;

        /// <summary>LiveKit 데이터 패킷을 그대로 넣는다. PoseCodec 형식이 아니면 false (무시).</summary>
        public bool TryPush(byte[] data, int length)
        {
            lock (gate)
            {
                if (!PoseCodec.TryDecode(data, length, decodeBuf)) return false;
                PushLocked(decodeBuf);
                return true;
            }
        }

        /// <summary>자세 한 프레임을 넣는다. 늦게 온(순서가 뒤집힌) 프레임은 버린다.</summary>
        public void Push(PoseFrame f)
        {
            if (f == null) return;
            lock (gate) PushLocked(f);
        }

        void PushLocked(PoseFrame f)
        {
            // 끊겼다 다시 오면(상대 앱 재시작 등) 순서 번호를 새로 받는다
            if (hasSeq && connected && !PoseCodec.IsNewer(f.Seq, lastSeq))
            {
                droppedLate++;
                return;
            }
            hasSeq = true;
            lastSeq = f.Seq;
            pending.CopyFrom(f);
            if (historySec > 0f && !frozen)
            {
                if (history == null) history = new PoseHistory(Mathf.Clamp(Mathf.CeilToInt(historySec * 120f), 120, 14400));   // 폰 3대는 초당 120번 안팎까지 나온다
                history.Add(f, Clock() - frozenTotal);
            }
            hasPending = true;
            gotSinceUpdate = true;
            received++;
        }

        void Update()
        {
            if (gotSinceUpdate) { gotSinceUpdate = false; lastRecvTime = Time.unscaledTime; }
            bool was = connected;
            connected = Time.unscaledTime - lastRecvTime <= timeoutSec;
            // 끊겼다 다시 오면 좌표 원점이 다를 수 있다(상대 앱 재시작 · 입력 바꿈) → 놓인 자리에서 다시 시작
            if (connected && !was && character != null) character.Recenter();

            bool apply;
            lock (gate)
            {
                apply = hasPending;
                if (apply) { current.CopyFrom(pending); hasPending = false; }
            }
            if (apply) hasCurrent = true;
            if (showRecorded)
            {
                if (recordedDirty) { recordedDirty = false; hasCurrent = true; Show(recorded); }
                UpdateStick();
                return;
            }
            if (live)
            {
                if (apply || (liveDirty && hasCurrent)) Show(current);
                liveDirty = false;
            }
            else
            {
                bool show = reviewDirty, caughtUp = false;
                reviewDirty = false;
                lock (gate)
                {
                    if (playing && history != null)
                    {
                        reviewTime += Time.unscaledDeltaTime * speed;
                        if (reviewTime < history.Oldest) reviewTime = history.Oldest;      // 느리게 보다가 기록 끝에서 밀려남
                        if (reviewTime >= history.Newest) caughtUp = true;
                        else { history.Sample(reviewTime, review); show = true; }
                    }
                }
                if (caughtUp) { GoLive(); liveDirty = false; if (hasCurrent) Show(current); }
                else if (show) Show(review);
            }
            UpdateStick();
        }

        void Show(PoseFrame f)
        {
            System.Array.Copy(f.Xyz, joints51, joints51.Length);
            heldJoints = 0;
            for (int j = 0; j < N; j++) { held[j] = f.IsHeld(j); if (held[j]) heldJoints++; }
            if (character != null)
            {
                character.mirror = mirror;
                character.PushLive(joints51, held);
                character.PushHands(f.Hands, f.HandMask);
                character.PushExtra(f.Feet, f.FootMask, f.Fingers, f.FingerMask);   // 발 방향 · 손가락별 (12/9)
            }
        }

        // ───────────────────────── 막대 인형 ─────────────────────────
        // 데이터 좌표(오른손, 카메라 앞쪽이 -z) → Unity: z 부호를 뒤집는다 (BodycheckRetargeter와 같은 규칙)
        // 첫 프레임의 골반 위치를 이 오브젝트 위치에 맞추고, 발목이 바닥(y=0) 근처에 오게 한다.

        void UpdateStick()
        {
            bool show = hasCurrent && (character == null || !character.isActiveAndEnabled || alwaysShowStick);
            if (!show) { if (stickRoot != null) stickRoot.gameObject.SetActive(false); return; }
            if (stickRoot == null) BuildStick();
            stickRoot.gameObject.SetActive(true);

            var p = Shown.Xyz;
            if (!hasRoot0) { root0 = Data(p, Joints17.Root); hasRoot0 = true; }
            float floorY = Mathf.Min(Data(p, Joints17.LAnkle).y, Data(p, Joints17.RAnkle).y) - 0.08f;
            Vector3 shift = new Vector3(-root0.x, -floorY, -root0.z);

            for (int j = 0; j < N; j++)
            {
                jointObjs[j].localPosition = Data(p, j) + shift;
                Paint(jointRs[j], held[Src(j)] ? heldColor : stickColor);
            }
            for (int j = 1; j < N; j++)
            {
                var a = jointObjs[Joints17.Parent[j]].localPosition;
                var b = jointObjs[j].localPosition;
                var d = b - a;
                var t = boneObjs[j];
                float len = d.magnitude;
                t.gameObject.SetActive(len > 1e-4f);
                if (len <= 1e-4f) continue;
                t.localPosition = (a + b) * 0.5f;
                t.localRotation = Quaternion.FromToRotation(Vector3.up, d / len);
                t.localScale = new Vector3(boneWidth, len * 0.5f, boneWidth);   // 실린더 기본 높이 2
                Paint(boneRs[j], DiffBone(j) ? diffColor : held[Src(j)] ? heldColor : stickColor);
            }
        }

        int Src(int j) => mirror ? Joints17.MirrorOf[j] : j;

        // 막대 j(부모 → j)가 "다른 곳"인가. PoseCompare의 뼈는 (BoneA → BoneB)라 BoneB가 j인 것을 찾는다
        bool DiffBone(int j)
        {
            if (diffMask == 0) return false;
            int src = Src(j);
            for (int k = 0; k < PoseCompare.Bones; k++)
                if (PoseCompare.BoneB[k] == src) return (diffMask & (1 << k)) != 0;
            return false;
        }

        Vector3 Data(float[] p, int j)
        {
            int s = Src(j) * 3;
            var v = new Vector3(p[s], p[s + 1], -p[s + 2]);
            if (mirror) v.x = -v.x;
            return v;
        }

        void BuildStick()
        {
            stickRoot = new GameObject("Stick (막대 인형)").transform;
            stickRoot.SetParent(transform, false);
            mpb = new MaterialPropertyBlock();
            jointObjs = new Transform[N]; jointRs = new Renderer[N];
            boneObjs = new Transform[N]; boneRs = new Renderer[N];
            for (int j = 0; j < N; j++)
            {
                var g = Prim(PrimitiveType.Sphere, Joints17.Names[j]);
                g.transform.localScale = Vector3.one * jointSize;
                jointObjs[j] = g.transform; jointRs[j] = g.GetComponent<Renderer>();
                if (j == 0) continue;   // 뼈 = 부모 → j
                var c = Prim(PrimitiveType.Cylinder, "bone_" + Joints17.Names[j]);
                boneObjs[j] = c.transform; boneRs[j] = c.GetComponent<Renderer>();
            }
        }

        GameObject Prim(PrimitiveType type, string name)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(stickRoot, false);
            return g;
        }

        void Paint(Renderer r, Color c)
        {
            mpb.SetColor("_BaseColor", c);   // URP Lit
            mpb.SetColor("_Color", c);       // Built-in (혹시 몰라)
            r.SetPropertyBlock(mpb);
        }
    }
}
