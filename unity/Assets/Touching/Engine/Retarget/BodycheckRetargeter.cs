// bodycheck 3D 관절(17개) → Unity Humanoid(Mixamo 등) 실시간 리타게팅
//
// 사용법
//   1) 캐릭터(FBX) Import Settings → Rig → Animation Type: Humanoid → Apply
//   2) 씬에 캐릭터를 놓고 Animator의 Controller는 비워 둔다
//   3) 이 컴포넌트를 캐릭터 루트(Animator가 있는 오브젝트)에 추가
//   4) Clip Json에 변환된 bodycheck_*.json(TextAsset)을 넣고 Play
//
// 원리
//   - 몸통(골반·가슴): 좌우 축(오른쪽 관절 - 왼쪽 관절)과 위쪽 축으로 방향(기저)을 만들어 그대로 회전
//   - 팔·다리·목: 부모의 회전을 먼저 반영한 뒤, "휴식 자세의 뼈 방향 → 데이터의 뼈 방향"으로 꺾는다(swing)
//   - 발: 데이터에 발끝이 없어 골반의 좌우 회전(yaw)만 따라가고 바닥과 평평하게 유지
//   - 접지: 가장 낮은 발을 휴식 자세의 발 높이에 맞춘다
//   - 점프: 두 발이 다 데이터의 바닥보다 5cm 넘게 뜨면 그만큼 캐릭터도 띄운다 (바닥 = 낮은 발의 최저값, 발이 바닥 근처일 때만 초당 5cm씩 올라가며 따라감)
using System;
using System.Collections.Generic;
using Touching.Core;
using UnityEngine;

namespace Touching.Retarget
{
    [Serializable]
    public class BodycheckFrame
    {
        public float t;
        public float[] vision;
        public float[] lidar;
    }

    [Serializable]
    public class BodycheckClip
    {
        public string label;
        public string[] joints;
        public int lidarFilled;
        public BodycheckFrame[] frames;
    }

    // Vision: Apple Vision 3D 그대로 / Lidar: LiDAR 3D 그대로
// Hybrid: 상하·좌우(x, y)는 Vision, 카메라 앞뒤 깊이(z)는 LiDAR — 무릎·팔이 카메라 쪽으로 나오는 동작에 유리
    public enum PoseSource { Vision, Lidar, Hybrid }

    [RequireComponent(typeof(Animator))]
    public class BodycheckRetargeter : MonoBehaviour
    {
        [Header("데이터")]
        [Tooltip("bodycheck_to_unity.py로 변환한 JSON, 또는 mocap.py 녹화 CSV(recordings/mocap_*.csv)")]
        public TextAsset clipJson;
        public PoseSource source = PoseSource.Hybrid;

        [Header("재생")]
        public bool play = true;
        public bool loop = true;
        [Range(0.1f, 2f)] public float speed = 1f;

        [Header("리타게팅")]
        [Tooltip("0 = 그대로, 값이 클수록 부드럽지만 늦게 따라온다")]
        [Range(0f, 0.95f)] public float smoothing = 0.4f;
        [Tooltip("사람이 좌우·앞뒤로 움직인 만큼 캐릭터도 이동")]
        public bool rootMotion = true;
        [Tooltip("가장 낮은 발을 바닥에 붙인다")]
        public bool groundFeet = true;
        [Tooltip("두 발이 다 바닥에서 뜨면(점프) 캐릭터도 그만큼 뜬다. 끄면 언제나 바닥에 붙는다")]
        public bool jump = true;
        [Tooltip("거울처럼 좌우를 뒤집는다 (내 오른손 = 화면 오른쪽)")]
        public bool mirror = false;
        [Tooltip("캐릭터를 옆으로 옮겨 놓는다 (월드 미터, x·z만 씀). Play 중에 바꿔도 된다 — 나란히 보기에서 두 캐릭터를 벌릴 때 (LessonStage)")]
        public Vector3 placeOffset = Vector3.zero;

        [Header("손 (결정 0021: 손바닥 뒤집힘 + 주먹)")]
        [Tooltip("손 값이 오면 손목을 돌리고 손가락을 쥔다. 끄면 손은 팔만 따라간다")]
        public bool hands = true;
        [Tooltip("손바닥을 뒤집을 때 아래팔이 같이 도는 비율 (0 = 손목만 돈다 → 손목 살이 꼬여 보인다)")]
        [Range(0f, 1f)] public float forearmTwist = 0.4f;
        [Tooltip("손이 아래팔에서 꺾일 수 있는 최대 각도(도). 넘는 값은 측정 오류로 보고 이 각도에서 멈춘다")]
        [Range(30f, 120f)] public float wristLimit = 80f;

        [Header("디버그")]
        public bool drawJoints = true;
        public Color jointColor = new Color(0.25f, 0.8f, 1f, 1f);
        [Tooltip("실시간에서 카메라가 못 잡아 이전 값을 유지 중인 관절")]
        public Color heldColor = new Color(1f, 0.3f, 0.3f, 1f);

        // 변환기(JOINTS)와 같은 순서
        public static readonly string[] JointNames =
        {
            "root", "spine", "center_shoulder", "center_head", "top_head",
            "left_shoulder", "left_elbow", "left_wrist",
            "right_shoulder", "right_elbow", "right_wrist",
            "left_hip", "left_knee", "left_ankle",
            "right_hip", "right_knee", "right_ankle",
        };
        const int ROOT = 0, SPINE = 1, CSH = 2, CHEAD = 3, THEAD = 4;
        const int LSH = 5, LEL = 6, LWR = 7, RSH = 8, REL = 9, RWR = 10;
        const int LHIP = 11, LKN = 12, LAN = 13, RHIP = 14, RKN = 15, RAN = 16;
        const int N = 17;
        static readonly int[] MirrorOf = { 0, 1, 2, 3, 4, 8, 9, 10, 5, 6, 7, 14, 15, 16, 11, 12, 13 };

        class Seg
        {
            public Transform bone;
            public Vector3 restDir;     // 휴식 자세에서 이 뼈 → 자식 뼈 방향 (월드)
            public Quaternion restRot;  // 휴식 자세 월드 회전
        }

        // 손: 손목 뼈 + 손가락 뼈(엄지 포함 5개 × 3마디)를 쥐는 축
        class Curl { public Transform bone; public Quaternion restLocal; public Vector3 axis; public float deg; }
        class HandRig
        {
            public Transform hand;
            public Quaternion restLocal, restRot, restBasisInv;
            public bool ok;                 // 손가락 뿌리 뼈가 있어 손바닥 방향을 알 수 있다
            public Curl[] curls;
        }
        HandRig lHandRig, rHandRig;
        readonly float[] handTarget = new float[PoseFrame.HandFloats * 2], handSmooth = new float[PoseFrame.HandFloats * 2];
        readonly bool[] handShown = new bool[2];
        byte handMask;
        static readonly float[] FingerDeg = { 75f, 95f, 65f }, ThumbDeg = { 15f, 25f, 45f };   // 주먹일 때 마디별 굽힘 (뿌리 · 중간 · 끝)

        Animator anim;
        Transform hips, spine, chest, lFoot, rFoot;
        Quaternion restHipsRot, restSpineRot, restChestRot, restLFootRot, restRFootRot;
        Quaternion restHipsBasis, restChestBasis;
        Vector3 restHipsPos;
        float restFootY, rigLegLen;
        Seg neck, lUA, lLA, rUA, rLA, lUL, lLL, rUL, rLL;

        BodycheckClip clip;
        readonly Vector3[] target = new Vector3[N];
        readonly Vector3[] smooth = new Vector3[N];
        bool hasSmooth;
        Vector3 root0, lastRoot;
        bool recenter;
        const float JumpSqr = 1f;   // 한 프레임에 1m 넘게 움직이면 사람이 아니라 입력이 바뀐 것 (점프 기능과 상관없음)

        // 점프: 데이터의 바닥 높이를 따라가다가 두 발이 다 뜨면 캐릭터를 띄운다
        // 11/23 · 11/26 녹화(폰 3대): 춤 · 빠른 춤 · 스쿼트 · 한 발 서기에서 낮은 발은 최대 1.5~2.8cm, 점프는 85~95cm 떴다 → 5cm부터 띄운다
        const float AirDead = 0.05f;    // 이보다 낮게 뜬 건 떨림으로 보고 바닥에 붙인다. 5~10cm는 0에서 부드럽게 이어 붙인다
        const float FloorRise = 0.05f;  // 바닥이 위로 따라가는 빠르기 (m/초). 떨림으로 한 번 내려간 바닥 · 바닥이 살짝 기운 보정을 따라간다
        float floorY, lastPushAt;
        bool hasFloor;
        float dataLegLen = 1f, clipTime;
        int frameIndex;
        bool ready;

        // 실시간 입력 (MocapStreamClient가 PushLive로 넣어 줌)
        bool live;
        readonly BodycheckFrame liveFrame = new BodycheckFrame();
        readonly bool[] liveHeld = new bool[N];
        int liveCount;
        float legSum;

        public BodycheckClip Clip => clip;
        public float ClipTime => clipTime;
        public bool IsLive => live;

        void Start()
        {
            Init();
            if (clipJson != null && !live) SetClip(LoadClip(clipJson.text, clipJson.name));
        }

        /// <summary>텍스트 내용으로 형식을 판별해 읽는다: '{'로 시작하면 bodycheck JSON, 아니면 mocap.py CSV.</summary>
        public static BodycheckClip LoadClip(string text, string name)
        {
            return text.TrimStart().StartsWith("{")
                ? JsonUtility.FromJson<BodycheckClip>(text)
                : MocapJoints.ClipFromCsv(text, name);
        }

        /// <summary>뼈대를 찾고 휴식 자세(T-pose)를 기록한다. Start에서 자동 호출.</summary>
        public void Init()
        {
            anim = GetComponent<Animator>();
            if (anim == null || !anim.isHuman)
            {
                Debug.LogError("[BodycheckRetargeter] Humanoid Animator가 필요합니다. FBX Rig 설정을 Humanoid로 바꾸세요.");
                return;
            }
            hips = B(HumanBodyBones.Hips);
            spine = B(HumanBodyBones.Spine);
            chest = B(HumanBodyBones.UpperChest);              // 리그에 따라 없을 수 있음
            if (chest == null) chest = B(HumanBodyBones.Chest);
            if (chest == null) chest = spine;
            Transform neckBone = B(HumanBodyBones.Neck);
            Transform head = B(HumanBodyBones.Head);
            lFoot = B(HumanBodyBones.LeftFoot);
            rFoot = B(HumanBodyBones.RightFoot);

            // 우리가 직접 뼈를 움직이므로 Animator는 끈다 (컨트롤러가 덮어쓰지 않게)
            anim.enabled = false;

            restHipsRot = hips.rotation;
            restSpineRot = spine.rotation;
            restChestRot = chest.rotation;
            restLFootRot = lFoot.rotation;
            restRFootRot = rFoot.rotation;
            restHipsPos = hips.position;
            restFootY = Mathf.Min(lFoot.position.y, rFoot.position.y);

            Transform lUL_ = B(HumanBodyBones.LeftUpperLeg), rUL_ = B(HumanBodyBones.RightUpperLeg);
            Transform lUA_ = B(HumanBodyBones.LeftUpperArm), rUA_ = B(HumanBodyBones.RightUpperArm);
            restHipsBasis = Basis(rUL_.position - lUL_.position, Vector3.up);
            restChestBasis = Basis(rUA_.position - lUA_.position, Vector3.up);

            neck = neckBone != null ? MakeSeg(neckBone, head) : MakeSeg(head, null, Vector3.up);
            lUA = MakeSeg(lUA_, B(HumanBodyBones.LeftLowerArm));
            lLA = MakeSeg(B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.LeftHand));
            rUA = MakeSeg(rUA_, B(HumanBodyBones.RightLowerArm));
            rLA = MakeSeg(B(HumanBodyBones.RightLowerArm), B(HumanBodyBones.RightHand));
            lUL = MakeSeg(lUL_, B(HumanBodyBones.LeftLowerLeg));
            lLL = MakeSeg(B(HumanBodyBones.LeftLowerLeg), lFoot);
            rUL = MakeSeg(rUL_, B(HumanBodyBones.RightLowerLeg));
            rLL = MakeSeg(B(HumanBodyBones.RightLowerLeg), rFoot);

            lHandRig = MakeHand(false);
            rHandRig = MakeHand(true);

            rigLegLen = Vector3.Distance(lUL_.position, lLL.bone.position) + Vector3.Distance(lLL.bone.position, lFoot.position);
            ready = true;
        }

        Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);

        // 휴식 자세(T자세)에서 손의 기준을 잡는다: 손가락 방향 · 손바닥 방향 · 손가락 마디가 굽는 축
        HandRig MakeHand(bool right)
        {
            Transform hand = B(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            if (hand == null) return null;
            var r = new HandRig { hand = hand, restLocal = hand.localRotation, restRot = hand.rotation, curls = new Curl[0] };
            int first = (int)(right ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal);   // 엄지 · 검지 · 중지 · 약지 · 새끼 × 3마디 순서
            Transform idx = B((HumanBodyBones)(first + 3)), mid = B((HumanBodyBones)(first + 6)), pky = B((HumanBodyBones)(first + 12));
            if (idx == null || pky == null) return r;              // 손가락 뼈가 없는 캐릭터: 손은 팔만 따라간다
            Vector3 w = hand.position;
            Vector3 knuckle = mid != null ? (idx.position + pky.position + mid.position) / 3f : (idx.position + pky.position) * 0.5f;
            Vector3 f = (knuckle - w).normalized;
            // 손바닥이 향하는 쪽. Unity는 왼손 좌표계라 곱하는 순서가 데이터(MocapJoints.Hand)와 반대다
            Vector3 n = right ? Vector3.Cross(pky.position - w, idx.position - w) : Vector3.Cross(idx.position - w, pky.position - w);
            n -= f * Vector3.Dot(n, f);
            if (n.sqrMagnitude < 1e-12f) return r;
            n.Normalize();
            r.restBasisInv = Quaternion.Inverse(Quaternion.LookRotation(f, n));
            r.ok = true;

            var list = new List<Curl>();
            Vector3 across = (pky.position - idx.position).normalized;
            for (int finger = 0; finger < 5; finger++)
            {
                Vector3 dir = f;
                for (int k = 0; k < 3; k++)
                {
                    Transform bone = B((HumanBodyBones)(first + finger * 3 + k));
                    if (bone == null) continue;
                    Transform next = k < 2 ? B((HumanBodyBones)(first + finger * 3 + k + 1)) : null;
                    if (next != null && (next.position - bone.position).sqrMagnitude > 1e-10f) dir = (next.position - bone.position).normalized;
                    // 손가락은 손바닥 쪽으로, 엄지는 손바닥을 가로질러(새끼 쪽으로) 접힌다
                    Vector3 toward = finger == 0 ? (n * 0.5f + across * 0.85f).normalized : n;
                    Vector3 axis = Vector3.Cross(dir, toward);
                    if (axis.sqrMagnitude < 1e-8f) continue;
                    list.Add(new Curl
                    {
                        bone = bone, restLocal = bone.localRotation,
                        axis = Quaternion.Inverse(bone.rotation) * axis.normalized,
                        deg = finger == 0 ? ThumbDeg[k] : FingerDeg[k],
                    });
                }
            }
            r.curls = list.ToArray();
            return r;
        }

        static Seg MakeSeg(Transform bone, Transform child, Vector3 fallbackDir = default)
        {
            Vector3 dir = child != null ? (child.position - bone.position).normalized : fallbackDir.normalized;
            return new Seg { bone = bone, restDir = dir, restRot = bone.rotation };
        }

        /// <summary>재생할 클립을 바꾼다.</summary>
        public void SetClip(BodycheckClip c)
        {
            if (c == null || c.frames == null || c.frames.Length == 0)
            {
                Debug.LogError("[BodycheckRetargeter] 클립이 비어 있습니다.");
                return;
            }
            if (c.joints == null || c.joints.Length != N || c.joints[0] != JointNames[0] || c.joints[N - 1] != JointNames[N - 1])
                Debug.LogWarning("[BodycheckRetargeter] 관절 순서가 예상과 다릅니다. bodycheck_to_unity.py로 다시 변환하세요.");
            clip = c;
            clipTime = 0f;
            frameIndex = 0;
            hasSmooth = false;
            ReadFrame(0, 0f, target);
            root0 = target[ROOT];
            hasFloor = false;
            float l = Vector3.Distance(target[LHIP], target[LKN]) + Vector3.Distance(target[LKN], target[LAN]);
            float r = Vector3.Distance(target[RHIP], target[RKN]) + Vector3.Distance(target[RKN], target[RAN]);
            dataLegLen = Mathf.Max(0.1f, (l + r) * 0.5f);
        }

        void LateUpdate()
        {
            if (!ready) return;
            if (live) { StepLive(); return; }
            if (clip == null) { HoldPlace(); return; }
            if (play) Advance(Time.deltaTime * speed);
            Step();
        }

        /// <summary>
        /// 실시간 자세 한 프레임 입력 (17관절 × xyz, bodycheck 순서·좌표).
        /// 처음 호출되면 클립 재생을 멈추고 실시간 모드로 바뀐다. held = 이번 프레임에 못 잡아 이전 값을 쓴 관절.
        /// </summary>
        public void PushLive(float[] joints51, bool[] held = null)
        {
            if (!ready || joints51 == null || joints51.Length != N * 3) return;
            liveFrame.vision = joints51;
            liveFrame.lidar = null;
            for (int j = 0; j < N; j++) liveHeld[j] = held != null && held[j];
            ReadSingle(liveFrame, target);
            if (!live || recenter)
            {
                live = true;
                recenter = false;
                hasSmooth = false;
                liveCount = 0;
                legSum = 0f;
                root0 = target[ROOT];
                hasFloor = false;
            }
            else if ((target[ROOT] - lastRoot).sqrMagnitude > JumpSqr)
            {
                // 입력이 바뀌었다(가짜 동작 → 영상 춤 → 폰 3대, 상대가 입력을 바꿈 등): 좌표 원점이 달라 캐릭터가 멀리 튄다 → 지금 자리에서 이어 간다
                root0 += target[ROOT] - lastRoot;
                floorY += target[ROOT].y - lastRoot.y;
            }
            lastRoot = target[ROOT];
            // 바닥은 새 자세가 들어올 때만 따라간다 (멈춤 화면에서 같은 자세를 계속 보여 줄 때 공중의 캐릭터가 내려오지 않게)
            float now = Time.unscaledTime;
            TrackFloor(target, now - lastPushAt);
            lastPushAt = now;
            // 다리 길이(이동량 환산용)는 처음 60프레임 평균으로 고정
            if (liveCount < 60)
            {
                float l = Vector3.Distance(target[LHIP], target[LKN]) + Vector3.Distance(target[LKN], target[LAN]);
                float r = Vector3.Distance(target[RHIP], target[RKN]) + Vector3.Distance(target[RKN], target[RAN]);
                legSum += (l + r) * 0.5f;
                liveCount++;
                dataLegLen = Mathf.Max(0.1f, legSum / liveCount);
            }
        }

        /// <summary>
        /// 실시간 손 값 (PoseFrame.Hands 14개 + HandMask). PushLive와 같이 부른다. 값이 없는 손은 팔만 따라가고 편 손이 된다
        /// </summary>
        public void PushHands(float[] hands14, byte mask)
        {
            if (hands14 == null || hands14.Length != handTarget.Length) { handMask = 0; return; }
            System.Array.Copy(hands14, handTarget, handTarget.Length);
            handMask = mask;
        }

        /// <summary>다음에 들어오는 자세를 "시작 자리"로 삼는다 (입력을 바꾸거나 연결이 다시 됐을 때. 캐릭터가 놓인 자리로 돌아온다)</summary>
        public void Recenter() => recenter = true;

        // 자세가 아직 안 들어온 캐릭터도 놓인 자리(placeOffset)는 지킨다
        void HoldPlace()
        {
            if (hips == null) return;
            Vector3 p = hips.position;
            hips.position = new Vector3(restHipsPos.x + placeOffset.x, p.y, restHipsPos.z + placeOffset.z);
        }

        /// <summary>실시간 모드를 끝내고 클립 재생으로 돌아간다.</summary>
        public void StopLive()
        {
            live = false;
            hasSmooth = false;
            if (clip != null) SetClip(clip);
        }

        /// <summary>마지막으로 받은 실시간 자세를 캐릭터에 적용한다.</summary>
        public void StepLive()
        {
            float k = hasSmooth ? 1f - smoothing : 1f;
            for (int j = 0; j < N; j++) smooth[j] = Vector3.Lerp(smooth[j], target[j], k);
            hasSmooth = true;
            for (int side = 0; side < 2; side++)
            {
                bool has = hands && (handMask & (1 << side)) != 0;
                int o = side * PoseFrame.HandFloats;
                for (int i = o; i < o + PoseFrame.HandFloats; i++)
                    handSmooth[i] = has && handShown[side] ? Mathf.Lerp(handSmooth[i], handTarget[i], k) : handTarget[i];
                handShown[side] = has;
            }
            ApplyPose(smooth, true);
        }

        /// <summary>재생 시간을 dt초 진행한다.</summary>
        public void Advance(float dt)
        {
            float dur = clip.frames[clip.frames.Length - 1].t;
            clipTime += dt;
            if (clipTime > dur)
            {
                if (loop && dur > 0f)
                {
                    clipTime %= dur;
                    frameIndex = 0;
                }
                else clipTime = dur;
            }
        }

        /// <summary>현재 시간의 자세를 캐릭터에 적용한다.</summary>
        public void Step()
        {
            var fr = clip.frames;
            while (frameIndex < fr.Length - 2 && fr[frameIndex + 1].t <= clipTime) frameIndex++;
            while (frameIndex > 0 && fr[frameIndex].t > clipTime) frameIndex--;
            int i1 = Mathf.Min(frameIndex + 1, fr.Length - 1);
            float span = fr[i1].t - fr[frameIndex].t;
            float a = span > 1e-5f ? Mathf.Clamp01((clipTime - fr[frameIndex].t) / span) : 0f;
            ReadFrame(frameIndex, a, target);
            TrackFloor(target, play ? Time.deltaTime * speed : 0f);

            float k = hasSmooth ? 1f - smoothing : 1f;
            for (int j = 0; j < N; j++) smooth[j] = Vector3.Lerp(smooth[j], target[j], k);
            hasSmooth = true;
            ApplyPose(smooth);
        }

        // 원본: 미터, +x 오른쪽, +y 위, 카메라 앞쪽이 -z (오른손 좌표계)
        // Unity: +x 오른쪽, +y 위, +z 앞 (왼손 좌표계) → z 부호를 뒤집는다.
        // 결과적으로 사람은 -Z(씬 카메라 쪽)를 바라본다.
        void ReadFrame(int i, float a, Vector3[] outP)
        {
            var f0 = clip.frames[i];
            var f1 = clip.frames[Mathf.Min(i + 1, clip.frames.Length - 1)];
            for (int j = 0; j < N; j++)
            {
                int s = (mirror ? MirrorOf[j] : j) * 3;
                var v0 = Raw(f0, s);
                var v1 = Raw(f1, s);
                var v = Vector3.Lerp(v0, v1, a);
                if (mirror) v.x = -v.x;
                outP[j] = v;
            }
        }

        void ReadSingle(BodycheckFrame f, Vector3[] outP)
        {
            for (int j = 0; j < N; j++)
            {
                var v = Raw(f, (mirror ? MirrorOf[j] : j) * 3);
                if (mirror) v.x = -v.x;
                outP[j] = v;
            }
        }

        Vector3 Raw(BodycheckFrame f, int s)
        {
            bool hasLidar = f.lidar != null && f.lidar.Length == N * 3;
            float[] xy = source == PoseSource.Lidar && hasLidar ? f.lidar : f.vision;
            float[] z = source != PoseSource.Vision && hasLidar ? f.lidar : f.vision;
            return new Vector3(xy[s], xy[s + 1], -z[s + 2]);
        }

        void ApplyPose(Vector3[] p, bool withHands = false)
        {
            // 골반: 좌우축(오른쪽 골반 - 왼쪽 골반) + 위쪽(목 아래 - 골반 중심)
            Quaternion dHips = Basis(p[RHIP] - p[LHIP], p[CSH] - p[ROOT]) * Quaternion.Inverse(restHipsBasis);
            hips.rotation = dHips * restHipsRot;

            // 가슴: 좌우축(오른쪽 어깨 - 왼쪽 어깨) + 위쪽(목 아래 - 척추)
            Quaternion dChest = Basis(p[RSH] - p[LSH], p[CSH] - p[SPINE]) * Quaternion.Inverse(restChestBasis);
            if (spine != chest) spine.rotation = Quaternion.Slerp(dHips, dChest, 0.5f) * restSpineRot;
            chest.rotation = dChest * restChestRot;

            Chain(neck, dChest, p[CHEAD] - p[CSH]);

            Quaternion d = Chain(lUA, dChest, p[LEL] - p[LSH]);
            d = Chain(lLA, d, p[LWR] - p[LEL]);
            ApplyHand(lHandRig, lLA, d, withHands, 0);
            d = Chain(rUA, dChest, p[REL] - p[RSH]);
            d = Chain(rLA, d, p[RWR] - p[REL]);
            ApplyHand(rHandRig, rLA, d, withHands, 1);

            d = Chain(lUL, dHips, p[LKN] - p[LHIP]);
            Chain(lLL, d, p[LAN] - p[LKN]);
            d = Chain(rUL, dHips, p[RKN] - p[RHIP]);
            Chain(rLL, d, p[RAN] - p[RKN]);

            Quaternion yaw = YawOnly(dHips);
            lFoot.rotation = yaw * restLFootRot;
            rFoot.rotation = yaw * restRFootRot;

            // 위치: 좌우·앞뒤 이동은 다리 길이 비율로 환산, 높이는 접지로 결정
            Vector3 pos = restHipsPos + new Vector3(placeOffset.x, 0f, placeOffset.z);
            if (rootMotion)
            {
                Vector3 m = (p[ROOT] - root0) * (rigLegLen / dataLegLen);
                pos.x += m.x;
                pos.z += m.z;
            }
            hips.position = pos;
            if (groundFeet)
            {
                float minY = Mathf.Min(lFoot.position.y, rFoot.position.y);
                hips.position = pos + Vector3.up * (restFootY - minY + AirLift(p));
            }
        }

        void TrackFloor(Vector3[] t, float dt)
        {
            float low = Mathf.Min(t[LAN].y, t[RAN].y);
            if (!hasFloor) { floorY = low; hasFloor = true; return; }
            if (low - floorY < AirDead) floorY += FloorRise * Mathf.Clamp(dt, 0f, 0.1f);   // 공중에 있는 동안은 바닥을 올리지 않는다
            floorY = Mathf.Min(floorY, low);
        }

        // 두 발이 다 뜬 높이 (캐릭터 크기로 환산). 낮게 뜬 건 0
        float AirLift(Vector3[] p)
        {
            if (!jump || !hasFloor) return 0f;
            float h = Mathf.Min(p[LAN].y, p[RAN].y) - floorY;
            if (h < AirDead) return 0f;
            if (h < 2f * AirDead) h = (h - AirDead) * 2f;
            return h * (rigLegLen / dataLegLen);
        }

        // 손목 회전 + 주먹. side = 캐릭터의 손(0 왼손, 1 오른손). 거울 모드면 반대쪽 손 값을 좌우로 뒤집어 쓴다
        void ApplyHand(HandRig r, Seg fore, Quaternion foreDelta, bool withHands, int side)
        {
            if (r == null) return;
            int src = mirror ? 1 - side : side;
            int o = src * PoseFrame.HandFloats;
            bool has = withHands && r.ok && handShown[src];
            float fist = 0f;
            if (!has) r.hand.localRotation = r.restLocal;
            else
            {
                // 데이터 좌표(오른손) → Unity: z 부호를 뒤집는다 (관절과 같은 규칙)
                var f = new Vector3(handSmooth[o], handSmooth[o + 1], -handSmooth[o + 2]);
                var n = new Vector3(handSmooth[o + 3], handSmooth[o + 4], -handSmooth[o + 5]);
                if (mirror) { f.x = -f.x; n.x = -n.x; }
                fist = Mathf.Clamp01(handSmooth[o + 6]);
                if (f.sqrMagnitude < 1e-6f || n.sqrMagnitude < 1e-6f || Vector3.Cross(f, n).sqrMagnitude < 1e-6f) r.hand.localRotation = r.restLocal;
                else
                {
                    Vector3 arm = foreDelta * fore.restDir;
                    if (Vector3.Angle(arm, f) > wristLimit) f = Vector3.RotateTowards(arm, f.normalized, wristLimit * Mathf.Deg2Rad, 0f);
                    Quaternion handDelta = Quaternion.LookRotation(f, n) * r.restBasisInv;
                    if (forearmTwist > 0f)
                    {
                        // 손이 아래팔 축 둘레로 돈 만큼(비틀림)의 일부를 아래팔이 나눠 가진다. 축 둘레로만 돌리므로 손목 위치는 그대로다
                        Quaternion rel = handDelta * Quaternion.Inverse(foreDelta);
                        float along = Vector3.Dot(new Vector3(rel.x, rel.y, rel.z), arm);
                        var twist = new Quaternion(arm.x * along, arm.y * along, arm.z * along, rel.w);
                        float mag = Mathf.Sqrt(along * along + rel.w * rel.w);
                        if (mag > 1e-5f)
                        {
                            twist = new Quaternion(twist.x / mag, twist.y / mag, twist.z / mag, twist.w / mag);
                            fore.bone.rotation = Quaternion.Slerp(Quaternion.identity, twist, forearmTwist) * foreDelta * fore.restRot;
                        }
                    }
                    r.hand.rotation = handDelta * r.restRot;
                }
            }
            for (int i = 0; i < r.curls.Length; i++)
            {
                var c = r.curls[i];
                c.bone.localRotation = fist > 0.001f ? c.restLocal * Quaternion.AngleAxis(fist * c.deg, c.axis) : c.restLocal;
            }
        }

        // 부모 회전(parentDelta)을 먼저 적용한 휴식 방향을 데이터 방향으로 꺾는다. 반환값은 이 뼈의 회전 변화량.
        static Quaternion Chain(Seg s, Quaternion parentDelta, Vector3 dataDir)
        {
            if (s == null || s.bone == null) return parentDelta;
            if (dataDir.sqrMagnitude < 1e-8f)
            {
                s.bone.rotation = parentDelta * s.restRot;
                return parentDelta;
            }
            Vector3 from = parentDelta * s.restDir;
            Quaternion delta = Quaternion.FromToRotation(from, dataDir.normalized) * parentDelta;
            s.bone.rotation = delta * s.restRot;
            return delta;
        }

        // 좌우축과 위쪽 축으로 회전을 만든다. Unity(왼손 좌표계)에서 앞 = Cross(오른쪽, 위)
        static Quaternion Basis(Vector3 right, Vector3 up)
        {
            Vector3 fwd = Vector3.Cross(right, up);
            if (fwd.sqrMagnitude < 1e-10f) return Quaternion.identity;
            return Quaternion.LookRotation(fwd.normalized, up);
        }

        static Quaternion YawOnly(Quaternion q)
        {
            Vector3 f = q * Vector3.forward;
            f.y = 0f;
            return f.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        void OnDrawGizmos()
        {
            if (!drawJoints || !Application.isPlaying || !ready || (clip == null && !live) || !hasSmooth) return;
            // 데이터 관절을 캐릭터 크기에 맞춰 골반 기준으로 겹쳐 그린다. 실시간에서 못 잡은 관절은 빨간색
            float s = rigLegLen / dataLegLen;
            for (int j = 0; j < N; j++)
            {
                Gizmos.color = live && liveHeld[j] ? heldColor : jointColor;
                Gizmos.DrawSphere(hips.position + (smooth[j] - smooth[ROOT]) * s, 0.025f);
            }
        }
    }
}
