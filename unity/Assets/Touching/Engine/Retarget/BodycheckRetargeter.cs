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
using System;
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
        [Tooltip("거울처럼 좌우를 뒤집는다 (내 오른손 = 화면 오른쪽)")]
        public bool mirror = false;
        [Tooltip("캐릭터를 옆으로 옮겨 놓는다 (월드 미터, x·z만 씀). Play 중에 바꿔도 된다 — 나란히 보기에서 두 캐릭터를 벌릴 때 (LessonStage)")]
        public Vector3 placeOffset = Vector3.zero;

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
        const float JumpSqr = 1f;   // 한 프레임에 1m 넘게 움직이면 사람이 아니라 입력이 바뀐 것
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

            rigLegLen = Vector3.Distance(lUL_.position, lLL.bone.position) + Vector3.Distance(lLL.bone.position, lFoot.position);
            ready = true;
        }

        Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);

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
            }
            else if ((target[ROOT] - lastRoot).sqrMagnitude > JumpSqr)
            {
                // 입력이 바뀌었다(가짜 동작 → 영상 춤 → 폰 3대, 상대가 입력을 바꿈 등): 좌표 원점이 달라 캐릭터가 멀리 튄다 → 지금 자리에서 이어 간다
                root0 += target[ROOT] - lastRoot;
            }
            lastRoot = target[ROOT];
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
            ApplyPose(smooth);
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

        void ApplyPose(Vector3[] p)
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
            Chain(lLA, d, p[LWR] - p[LEL]);
            d = Chain(rUA, dChest, p[REL] - p[RSH]);
            Chain(rLA, d, p[RWR] - p[REL]);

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
                hips.position = pos + Vector3.up * (restFootY - minY);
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
