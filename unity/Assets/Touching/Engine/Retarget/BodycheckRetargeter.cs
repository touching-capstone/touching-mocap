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
        [Tooltip("제자리 = 위치 맞추기의 가운데(데이터 원점). 끄면 처음 보인 자리가 제자리가 된다 (원점을 모르는 입력: 상대 · 녹화 · 영상 춤)")]
        public bool homeAtOrigin = false;
        [Tooltip("homeAtOrigin일 때 제자리에서 이만큼까지만 움직인다 (m). 노트북 앞까지 와도 화면 밖으로 나가지 않게")]
        public float homeRange = 1.5f;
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
        [Tooltip("무릎이 앞으로만 굽게 허벅지 비틀림을 맞춘다 (0 = 끔, 1 = 다 맞춤). 끄면 허벅지 · 정강이를 따로 꺾어서 무릎을 들 때 옆으로 꺾인 것처럼 보였다 (12/8)")]
        [Range(0f, 1f)] public float kneePlane = 1f;
        [Tooltip("허벅지를 축 둘레로 최대 몇 도까지 비트나 (사람 엉덩이 안쪽 · 바깥쪽 돌림은 약 40~45°)")]
        [Range(0f, 90f)] public float kneeTwistLimit = 60f;
        [Tooltip("발 방향 따라가기 (발뒤꿈치 → 발가락). 끄면 발은 골반 방향만 따라간다 (12/9)")]
        public bool feet = true;
        [Tooltip("발을 골반 방향에서 최대 몇 도까지 돌리나")]
        [Range(10f, 90f)] public float footLimit = 60f;
        [Tooltip("손가락을 하나씩 굽힌다 (값이 없으면 주먹 값 하나로 다섯 손가락을 같이) (12/9)")]
        public bool fingers = false;   // 12/9 시험: 손가락 하나하나는 데이터가 못 따라가서 끔 (주먹 값으로 같이 굽힘)
        [Tooltip("손 방향 · 주먹을 몸보다 더 부드럽게 (0 = 몸과 같게, 0.9 = 아주 부드럽게). 손 점은 몸보다 많이 튄다")]
        [Range(0f, 0.95f)] public float handSmoothing = 0.5f;
        [Tooltip("손을 잡았다 놓쳤다 할 때 손목 · 손가락이 뚝 바뀌지 않게 이 시간(초)에 걸쳐 넘긴다")]
        [Range(0f, 1f)] public float handFadeSec = 0.3f;
        [Tooltip("어깨(쇄골) 따라가기: 으쓱 · 한쪽 어깨 올리기. 머리에서 각 어깨까지 높이가 평소보다 줄어든 만큼 쇄골을 올린다. 0 = 끔")]
        [Range(0f, 4f)] public float shoulderGain = 2.2f;   // 2 → 1.2(12/10) → 0.6(12/11 어깨가 자꾸 솟음) → 2.2 (12/17 솟던 원인 = 평소 높이를 잘못 잡던 것을 고침)
        [Tooltip("쇄골을 올리는 최대 각도 / 내리는 최대 각도 (도)")]
        public float shoulderUpMax = 30f, shoulderDownMax = 8f;
        [Tooltip("이만큼(m)까지의 어깨 높이 변화는 떨림으로 보고 무시한다")]
        public float shoulderDead = 0.012f;
        [Tooltip("평소 어깨 높이를 잊는 속도 (m/초). 느릴수록 오래 으쓱해도 유지되지만 자세가 바뀌면 늦게 맞춘다")]
        public float shoulderForget = 0.003f;
        /// <summary>쇄골을 늘 이만큼 내림 · 팔을 내렸을 때 더 내림 (도). 캐릭터는 팔을 벌린 자세로 만들어져서, 안 내리면 서 있을 때 어깨가 각지게 솟아 보인다 (12/17)</summary>
        [System.NonSerialized] public float shoulderDrop, shoulderRhythm = 12f;
        [Tooltip("보기용: 머리 ↔ 어깨 거리가 평소보다 준 만큼 (cm, + = 올림). 0 근처에서 안 움직이면 데이터에 신호가 없는 것")]
        [SerializeField] float shrugLeftCm, shrugRightCm;

        [Header("몸통 뚫지 않기 (12/17)")]
        [Tooltip("팔꿈치 · 아래팔 · 손이 캐릭터 몸통 안으로 들어가면 겉면까지 밀어낸다. 팔 길이는 그대로")]
        public bool bodyCollide = true;
        /// <summary>팔 · 손의 굵기(반지름, m)와 한 번에 밀어내는 최대 거리</summary>
        [System.NonSerialized] public float armRadius = 0.035f, handRadius = 0.025f, collideMax = 0.25f;
        BodyShell shell;
        public BodyShell Shell => shell;
        readonly float[] armSide = new float[2];   // 팔이 몸통에 안 닿았을 때 손목이 있던 쪽: 앞 +1 · 뒤 -1
        float lUpLen, lLoLen, rUpLen, rLoLen, handLen;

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
        class Curl { public Transform bone; public Quaternion restLocal; public Vector3 axis; public float deg; public int finger; }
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
        readonly float[] handW = new float[2];   // 손 값을 얼마나 쓰나 (0 = 팔만 따라감 ~ 1), handFadeSec에 걸쳐 바뀐다
        // 발 방향 · 손가락별 굽힘 (12/9, PoseCodec Version 3)
        readonly float[] footTarget = new float[PoseFrame.FootFloats * 2], footSmooth = new float[PoseFrame.FootFloats * 2];
        readonly float[] fingerTarget = new float[PoseFrame.Fingers5 * 2], fingerSmooth = new float[PoseFrame.Fingers5 * 2];
        readonly bool[] footShown = new bool[2], fingerShown = new bool[2];
        byte footMask, fingerMask;
        Vector3 restLToe, restRToe;   // 휴식 자세 발끝 방향 (발목 뼈 → 발가락 뼈, 월드)
        byte handMask;
        static readonly float[] FingerDeg = { 75f, 95f, 65f }, ThumbDeg = { 15f, 25f, 45f };   // 주먹일 때 마디별 굽힘 (뿌리 · 중간 · 끝)

        Animator anim;
        Transform hips, spine, chest, lFoot, rFoot;
        Quaternion restHipsRot, restSpineRot, restChestRot, restLFootRot, restRFootRot;
        Quaternion restHipsBasis, restChestBasis;
        Vector3 lKneeAxis, rKneeAxis;   // 휴식 자세에서 무릎이 굽는 축 (월드) = 허벅지 방향 × 뒤쪽
        Vector3 restHipsPos;
        float restFootY, rigLegLen;
        Seg neck, lUA, lLA, rUA, rLA, lUL, lLL, rUL, rLL;
        Seg lClav, rClav;      // 쇄골 (없는 캐릭터면 null)
        float lHead0 = -1f, rHead0 = -1f;   // 평소(어깨를 내렸을 때) 머리 ↔ 어깨 높이 (m)
        float lShrug, rShrug, lAge, rAge, lOff, rOff;   // 지금 쇄골 각도 · 평소 높이를 잰 시간 · 벗어나 있던 시간
        float shrugDt;                      // TrackFloor가 넣는 이번 프레임 시간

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
            Transform lc = B(HumanBodyBones.LeftShoulder), rc = B(HumanBodyBones.RightShoulder);
            lClav = lc != null ? MakeSeg(lc, lUA_) : null;
            rClav = rc != null ? MakeSeg(rc, rUA_) : null;
            lUL = MakeSeg(lUL_, B(HumanBodyBones.LeftLowerLeg));
            lLL = MakeSeg(B(HumanBodyBones.LeftLowerLeg), lFoot);
            rUL = MakeSeg(rUL_, B(HumanBodyBones.RightLowerLeg));
            rLL = MakeSeg(B(HumanBodyBones.RightLowerLeg), rFoot);

            Vector3 back = -(restHipsBasis * Vector3.forward);
            Transform lToe = B(HumanBodyBones.LeftToes), rToe = B(HumanBodyBones.RightToes);
            // 발목 뼈 → 발가락 뼈는 앞-아래로 기운다(발목이 높다). 데이터 발끝 방향(발뒤꿈치 → 발가락)은 서 있으면 수평이라
            // 그대로 맞추면 발끝이 위로 들렸다 (12/9) → 휴식 방향을 수평으로 눕혀 비교한다
            restLToe = Flat(lToe != null ? lToe.position - lFoot.position : -back, -back);
            restRToe = Flat(rToe != null ? rToe.position - rFoot.position : -back, -back);
            lKneeAxis = Vector3.Cross(lUL.restDir, back).normalized;
            rKneeAxis = Vector3.Cross(rUL.restDir, back).normalized;

            lHandRig = MakeHand(false);
            rHandRig = MakeHand(true);

            shell = BodyShell.Make(anim, hips, chest, lUA_, rUA_, restChestBasis);
            lUpLen = Vector3.Distance(lUA_.position, lLA.bone.position); rUpLen = Vector3.Distance(rUA_.position, rLA.bone.position);
            Transform lh = B(HumanBodyBones.LeftHand), rh = B(HumanBodyBones.RightHand);
            lLoLen = lh != null ? Vector3.Distance(lLA.bone.position, lh.position) : 0f;
            rLoLen = rh != null ? Vector3.Distance(rLA.bone.position, rh.position) : 0f;
            handLen = lLoLen * 0.4f;     // 손목 → 손가락 마디 근처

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
                        deg = finger == 0 ? ThumbDeg[k] : FingerDeg[k], finger = finger,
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
            else if (!homeAtOrigin && (target[ROOT] - lastRoot).sqrMagnitude > JumpSqr)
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
        /// <summary>발 방향 · 손가락별 굽힘 (12/9). RemoteAvatar가 PushHands 뒤에 부른다</summary>
        public void PushExtra(float[] feet6, byte feetMask, float[] fingers10, byte fingersMask)
        {
            if (feet6 != null && feet6.Length == footTarget.Length) { System.Array.Copy(feet6, footTarget, footTarget.Length); footMask = feetMask; } else footMask = 0;
            if (fingers10 != null && fingers10.Length == fingerTarget.Length) { System.Array.Copy(fingers10, fingerTarget, fingerTarget.Length); fingerMask = fingersMask; } else fingerMask = 0;
        }

        public void PushHands(float[] hands14, byte mask)
        {
            if (hands14 == null || hands14.Length != handTarget.Length) { handMask = 0; return; }
            System.Array.Copy(hands14, handTarget, handTarget.Length);
            handMask = mask;
        }

        /// <summary>다음에 들어오는 자세를 "시작 자리"로 삼는다 (입력을 바꾸거나 연결이 다시 됐을 때. 캐릭터가 놓인 자리로 돌아온다)</summary>
        public void Recenter() => recenter = true;

        /// <summary>캐릭터의 제자리 (서 있을 때 골반 자리 + placeOffset). 무대가 바닥 표시 · 카메라 기준으로 쓴다 (12/11)</summary>
        public bool HasHome => ready;
        public Vector3 Home => restHipsPos + new Vector3(placeOffset.x, 0f, placeOffset.z);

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
            float kh = hasSmooth ? 1f - Mathf.Max(smoothing, handSmoothing) : 1f;
            float fade = handFadeSec > 0f ? Time.deltaTime / handFadeSec : 1f;
            for (int side = 0; side < 2; side++)
            {
                bool has = hands && (handMask & (1 << side)) != 0;
                int o = side * PoseFrame.HandFloats;
                // 값이 없으면 마지막 값을 그대로 두고(손이 뚝 돌아가지 않게) 쓰는 정도만 줄인다. 다시 잡히면 처음엔 그 값에서 시작
                if (has)
                    for (int i = o; i < o + PoseFrame.HandFloats; i++)
                        handSmooth[i] = handW[side] > 0f ? Mathf.Lerp(handSmooth[i], handTarget[i], kh) : handTarget[i];
                handW[side] = Mathf.MoveTowards(handW[side], has ? 1f : 0f, fade);
                handShown[side] = has || handW[side] > 0f;
                bool hf = feet && (footMask & (1 << side)) != 0;
                for (int i = side * PoseFrame.FootFloats; i < (side + 1) * PoseFrame.FootFloats; i++)
                    footSmooth[i] = hf && footShown[side] ? Mathf.Lerp(footSmooth[i], footTarget[i], k) : footTarget[i];
                footShown[side] = hf;
                bool hg = fingers && has && (fingerMask & (1 << side)) != 0;
                for (int i = side * PoseFrame.Fingers5; i < (side + 1) * PoseFrame.Fingers5; i++)
                    fingerSmooth[i] = hg && fingerShown[side] ? Mathf.Lerp(fingerSmooth[i], fingerTarget[i], k) : fingerTarget[i];
                fingerShown[side] = hg;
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

            Leg(lUL, lLL, dHips, p[LKN] - p[LHIP], p[LAN] - p[LKN], lKneeAxis);
            Leg(rUL, rLL, dHips, p[RKN] - p[RHIP], p[RAN] - p[RKN], rKneeAxis);   // 팔보다 먼저: 손이 허벅지를 뚫는지 봐야 한다

            if (shell != null) shell.Pose(hips.position, dHips, chest.position, dChest);
            Vector3 up = p[LEL] - p[LSH], lo = p[LWR] - p[LEL];
            Quaternion d = Clavicle(lClav, dChest, p, p[LSH], -1f, up);
            KeepOut(lUA, lUpLen, lLoLen, ref up, ref lo, withHands, 0);
            d = Chain(lUA, d, up);
            d = Chain(lLA, d, lo);
            ApplyHand(lHandRig, lLA, d, withHands, 0);
            up = p[REL] - p[RSH]; lo = p[RWR] - p[REL];
            d = Clavicle(rClav, dChest, p, p[RSH], 1f, up);
            KeepOut(rUA, rUpLen, rLoLen, ref up, ref lo, withHands, 1);
            d = Chain(rUA, d, up);
            d = Chain(rLA, d, lo);
            ApplyHand(rHandRig, rLA, d, withHands, 1);

            Quaternion yaw = YawOnly(dHips);
            lFoot.rotation = FootRot(yaw, restLToe, withHands, 0) * restLFootRot;
            rFoot.rotation = FootRot(yaw, restRToe, withHands, 1) * restRFootRot;

            // 위치: 좌우·앞뒤 이동은 다리 길이 비율로 환산, 높이는 접지로 결정
            Vector3 pos = restHipsPos + new Vector3(placeOffset.x, 0f, placeOffset.z);
            if (rootMotion)
            {
                // 12/16: 방에 들어갈 때 노트북 앞에 서 있으면 거기가 제자리가 되어, 뒤로 가면 캐릭터가 2m 넘게 멀어졌다 → 폰 3D는 맞춘 가운데가 늘 제자리
                Vector3 m = (p[ROOT] - (homeAtOrigin && live ? Vector3.zero : root0)) * (rigLegLen / dataLegLen);
                if (homeAtOrigin && live) { m.x = Mathf.Clamp(m.x, -homeRange, homeRange); m.z = Mathf.Clamp(m.z, -homeRange, homeRange); }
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

        // 팔이 몸통을 뚫지 않게 (12/17): 캐릭터의 실제 어깨 자리 · 팔 길이로 팔꿈치 → 손목 → 손 자리를 구해 보고,
        // 몸통 안이면 겉면까지 민 자리를 향하도록 위팔 · 아래팔 방향을 고친다. 안 닿는 자세는 그대로다
        void KeepOut(Seg ua, float upLen, float loLen, ref Vector3 up, ref Vector3 lo, bool withHands, int side)
        {
            if (!bodyCollide || shell == null || ua == null || ua.bone == null || upLen <= 0f || loLen <= 0f) return;
            if (up.sqrMagnitude < 1e-8f || lo.sqrMagnitude < 1e-8f) return;
            Vector3 s = ua.bone.position, u = up.normalized, f = lo.normalized;
            Vector3 want = s + u * upLen + f * loLen;       // 원래 손목 자리
            bool moved = false, clear = true;
            for (int k = 0; k <= 4 && clear; k++)
                clear = shell.Push(s + u * upLen + f * (loLen * k * 0.25f), handRadius, collideMax).sqrMagnitude < 1e-10f;
            if (clear || armSide[side] == 0f) armSide[side] = shell.SideOf(want);
            float way = armSide[side];
            for (int i = 0; i < 2; i++)
            {
                Vector3 m = shell.Push(s + u * upLen, armRadius, collideMax), h = shell.Push(s + u * (upLen * 0.75f), armRadius, collideMax) / 0.75f;
                if (h.sqrMagnitude > m.sqrMagnitude) m = h;
                if (m.sqrMagnitude < 1e-10f) break;
                u = (u * upLen + m).normalized; moved = true;
            }
            Vector3 e = s + u * upLen;
            if (moved) f = (want - e).normalized;
            // 손 방향 (값이 있으면 손 값, 없으면 아래팔 방향)
            int src = mirror ? 1 - side : side, o = src * PoseFrame.HandFloats;
            Vector3 hand = Vector3.zero;
            if (withHands && handShown[src])
            {
                hand = new Vector3(mirror ? -handSmooth[o] : handSmooth[o], handSmooth[o + 1], -handSmooth[o + 2]);
                hand = hand.sqrMagnitude > 1e-6f ? hand.normalized * handW[src] : Vector3.zero;
            }
            for (int i = 0; i < 5; i++)
            {
                Vector3 best = Vector3.zero, w = e + f * loLen;
                for (int k = 0; k < 4; k++)
                {
                    float at = k == 0 ? 0.35f : k == 1 ? 0.6f : k == 2 ? 0.8f : 1f;
                    Vector3 m = shell.Push(e + f * (loLen * at), Mathf.Lerp(armRadius, handRadius, at), collideMax, way) / at;
                    if (m.sqrMagnitude > best.sqrMagnitude) best = m;
                }
                Vector3 dir = (f * 0.3f + hand).normalized;
                for (int k = 1; k <= 2; k++)
                {
                    Vector3 m = shell.Push(w + dir * (handLen * 0.5f * k), handRadius, collideMax, way);
                    if (m.sqrMagnitude > best.sqrMagnitude) best = m;
                }
                if (best.sqrMagnitude < 1e-8f) break;
                f = (f * loLen + best).normalized; moved = true;
            }
            if (!moved) return;
            up = u; lo = f;
        }

        void TrackFloor(Vector3[] t, float dt)
        {
            shrugDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (!hasFloor) { lHead0 = rHead0 = -1f; lShrug = rShrug = 0f; }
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

        static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-8f ? v.normalized : fallback.normalized;
        }

        // 발 (12/9): 골반 방향으로 돌린 휴식 발끝을 데이터 발끝 방향(발뒤꿈치 → 발가락)으로 꺾는다. footLimit까지만.
        // side = 캐릭터의 발. 거울 모드면 반대쪽 발 값을 좌우로 뒤집어 쓴다. 값이 없으면 골반 방향만
        Quaternion FootRot(Quaternion yaw, Vector3 restToe, bool live, int side)
        {
            int src = mirror ? 1 - side : side;
            if (!live || !feet || !footShown[src]) return yaw;
            int o = src * PoseFrame.FootFloats;
            var f = new Vector3(footSmooth[o], footSmooth[o + 1], -footSmooth[o + 2]);   // 데이터(오른손) → Unity: z 부호
            if (mirror) f.x = -f.x;
            if (f.sqrMagnitude < 1e-6f) return yaw;
            Vector3 from = yaw * restToe;
            f = Vector3.RotateTowards(from, f.normalized, footLimit * Mathf.Deg2Rad, 0f);
            return Quaternion.FromToRotation(from, f) * yaw;
        }

        // 손목 회전 + 주먹. side = 캐릭터의 손(0 왼손, 1 오른손). 거울 모드면 반대쪽 손 값을 좌우로 뒤집어 쓴다
        void ApplyHand(HandRig r, Seg fore, Quaternion foreDelta, bool withHands, int side)
        {
            if (r == null) return;
            int src = mirror ? 1 - side : side;
            int o = src * PoseFrame.HandFloats;
            bool has = withHands && r.ok && handShown[src];
            float w = has ? handW[src] : 0f;
            float fist = 0f;
            r.hand.localRotation = r.restLocal;                 // 팔만 따라가는 자세 (w = 0)
            Quaternion follow = r.hand.rotation;
            if (w <= 0f) has = false;
            if (!has) { }
            else
            {
                // 데이터 좌표(오른손) → Unity: z 부호를 뒤집는다 (관절과 같은 규칙)
                var f = new Vector3(handSmooth[o], handSmooth[o + 1], -handSmooth[o + 2]);
                var n = new Vector3(handSmooth[o + 3], handSmooth[o + 4], -handSmooth[o + 5]);
                if (mirror) { f.x = -f.x; n.x = -n.x; }
                fist = Mathf.Clamp01(handSmooth[o + 6]) * w;
                if (f.sqrMagnitude < 1e-6f || n.sqrMagnitude < 1e-6f || Vector3.Cross(f, n).sqrMagnitude < 1e-6f) { }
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
                            fore.bone.rotation = Quaternion.Slerp(Quaternion.identity, twist, forearmTwist * w) * foreDelta * fore.restRot;
                            r.hand.localRotation = r.restLocal;
                            follow = r.hand.rotation;   // 아래팔이 돌았으니 팔만 따라가는 자세도 다시
                        }
                    }
                    r.hand.rotation = Quaternion.Slerp(follow, handDelta * r.restRot, w);
                }
            }
            for (int i = 0; i < r.curls.Length; i++)
            {
                var c = r.curls[i];
                // 손가락별 값이 있으면 그 손가락 값, 없으면 주먹 값 하나로 (12/9)
                float bend = has && fingers && fingerShown[src] ? Mathf.Clamp01(fingerSmooth[src * PoseFrame.Fingers5 + c.finger]) * w : fist;
                c.bone.localRotation = bend > 0.001f ? c.restLocal * Quaternion.AngleAxis(bend * c.deg, c.axis) : c.restLocal;
            }
        }

        // 어깨 (12/8): 으쓱하면 머리는 그대로이고 어깨만 귀 쪽으로 올라온다 → 머리 가운데(두 귀)에서 이 어깨까지의
        // 거리를 왼쪽 · 오른쪽 따로 잰다. 평소 높이 = 최근에 가장 컸던 값(어깨를 내린 자세, 천천히 잊음).
        // 줄어든 만큼(= 올린 높이)을 어깨 반폭으로 나눈 각도로 쇄골을 가슴 앞쪽 축 둘레로 올린다. 위팔은 그 위에서 데이터 방향.
        // (예전 방법 = 골반 ↔ 어깨 몸통 길이는 으쓱해도 거의 안 변해서 반응이 없었다)
        // side: 왼쪽 -1, 오른쪽 +1
        Quaternion Clavicle(Seg c, Quaternion dChest, Vector3[] p, Vector3 sh, float side, Vector3 arm)
        {
            float ang = 0f;
            Vector3 up = dChest * Vector3.up;
            // 높이가 아니라 거리: 고개를 숙이면 머리는 목 아래(두 어깨 사이)를 축으로 돌아서 어깨까지 거리가 거의 그대로다.
            // 높이로 쟀더니 고개 숙이면 어깨가 솟았다 (12/9). 으쓱하면 어깨가 귀 쪽으로 와서 거리가 준다
            // 고개를 옆으로 꺾으면 머리가 한쪽 어깨로 다가가 그쪽이 으쓱한 것처럼 보였다 (12/9) → 머리의 옆쪽(가슴 좌우축) 위치를 빼고
            // 두 어깨 가운데 면에 있다고 보고 잰다. 한쪽 으쓱은 어깨가 위로 가는 것이라 그대로 잡힌다
            Vector3 right = dChest * Vector3.right;
            Vector3 head = p[CHEAD] - right * Vector3.Dot(p[CHEAD] - p[CSH], right);
            float h = Vector3.Distance(head, sh), half = Vector3.Distance(sh, p[CSH]);
            ref float h0 = ref (side < 0f ? ref lHead0 : ref rHead0);
            ref float shown = ref (side < 0f ? ref lShrug : ref rShrug);
            if (h > 0.12f && h < 0.45f && half > 0.05f)
            {
                // 팔을 들면 어깨도 저절로 올라가 거리가 준다 (12/10 · 12/14 녹화: 옆으로 90°에 약 2cm, 위로 140°에 3.5cm) → 으쓱이 아니니 되돌려 놓고 본다
                float raise = Vector3.Angle(arm, Vector3.down);
                float now = h + (raise < 90f ? 0.02f * Mathf.Clamp01((raise - 35f) / 55f) : 0.02f + 0.015f * Mathf.Clamp01((raise - 90f) / 50f));
                ref float age = ref (side < 0f ? ref lAge : ref rAge);
                ref float off = ref (side < 0f ? ref lOff : ref rOff);
                if (h0 <= 0f) { h0 = now; age = off = 0f; }
                if (Mathf.Abs(now - h0) > 0.09f)        // 사람 어깨가 이만큼 움직이지 않는다 = 머리나 어깨를 잘못 잡음. 1초 넘게 이러면 사람이 바뀐 것
                {
                    off += shrugDt;
                    if (off > 1f) h0 = -1f;
                }
                else
                {
                    // 평소 높이 = 요즘 값의 위쪽 (약 77%). 예전엔 "가장 컸던 값"이라 한 번만 튀어도 어깨가 1분씩 솟아 있었다 (12/17)
                    off = 0f; age += shrugDt;
                    float fast = age < 3f ? 12f : 1f;
                    h0 += Mathf.Clamp(now - h0, -shoulderForget * fast * shrugDt, 0.01f * fast * shrugDt);
                    float lift = h0 - now;
                    if (side < 0f) shrugLeftCm = lift * 100f; else shrugRightCm = lift * 100f;
                    float eff = Mathf.Sign(lift) * Mathf.Max(0f, Mathf.Abs(lift) - shoulderDead);   // 작은 변화는 떨림
                    ang = Mathf.Clamp(Mathf.Atan2(eff, half) * Mathf.Rad2Deg * shoulderGain, -shoulderDownMax, shoulderUpMax);
                    shown += (ang - shown) * (1f - Mathf.Exp(-shrugDt / 0.06f));
                }
            }
            ang = shown;
            if (c == null || c.bone == null) return dChest;
            if (shoulderDrop != 0f || shoulderRhythm != 0f)   // 팔을 옆으로 들면(90°) 쉬는 자세 그대로, 내릴수록 쇄골도 내려간다
                ang -= shoulderDrop + shoulderRhythm * (1f - Mathf.Clamp01(Vector3.Angle(arm, -up) / 90f));
            Vector3 axis = Vector3.Cross(dChest * c.restDir, up);
            Quaternion d = axis.sqrMagnitude > 1e-8f ? Quaternion.AngleAxis(ang, axis.normalized) * dChest : dChest;
            c.bone.rotation = d * c.restRot;
            return d;
        }

        // 다리 (12/8): 허벅지를 꺾은 뒤, 무릎이 굽는 축이 데이터의 (골반 · 무릎 · 발목) 면에 오도록 허벅지를 축 둘레로 비튼다.
        // 그래야 정강이가 무릎 경첩대로(앞으로) 굽는다. 다리가 거의 펴져 있으면 면이 정해지지 않으니 10~30°에서 서서히 켠다.
        // 데이터가 뒤로 굽은 것처럼 나오면(펴진 무릎의 떨림) 반대 면으로 보고 작은 쪽으로 돌린다
        void Leg(Seg ul, Seg ll, Quaternion parent, Vector3 thigh, Vector3 shin, Vector3 axisRest)
        {
            Quaternion d = Chain(ul, parent, thigh);
            if (kneePlane > 0f && ul != null && ul.bone != null && thigh.sqrMagnitude > 1e-8f && shin.sqrMagnitude > 1e-8f)
            {
                Vector3 t = thigh.normalized, sh = shin.normalized;
                float w = Mathf.InverseLerp(10f, 30f, Vector3.Angle(t, sh)) * kneePlane;
                if (w > 0f)
                {
                    Vector3 want = Vector3.Cross(t, sh), have = d * axisRest;
                    want -= t * Vector3.Dot(want, t);
                    have -= t * Vector3.Dot(have, t);
                    if (want.sqrMagnitude > 1e-8f && have.sqrMagnitude > 1e-8f)
                    {
                        float ang = Vector3.SignedAngle(have, want, t);
                        if (Mathf.Abs(ang) > 90f) ang -= 180f * Mathf.Sign(ang);
                        ang = Mathf.Clamp(ang, -kneeTwistLimit, kneeTwistLimit) * w;
                        d = Quaternion.AngleAxis(ang, t) * d;
                        ul.bone.rotation = d * ul.restRot;
                    }
                }
            }
            Chain(ll, d, shin);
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
