// 폰 3대의 2D → 실시간 3D → 17관절 → 캐릭터 (#39)
//
// 흐름: PhoneReceiver(폰 UDP 또는 녹화 다시 틀기) → FrameBundler(같은 순간으로 묶기) → Triangulator(133점 3D)
//       → SingleViewFill(한 카메라만 본 몸 관절을 뼈 길이로 채움) → MocapJoints(133 → 17관절, 빈 관절 유지·길이 검사) → 떨림 줄이기 → PoseFrame → RemoteAvatar
// RemoteAvatar는 상대에게 보낼 "내 캐릭터"와 같은 것이라, 여기에 넣으면 LiveKit 전송(App)까지 그대로 이어진다.
//
// 사용법
//   1) 빈 오브젝트에 이 컴포넌트 추가 (PhoneReceiverView가 같이 붙는다)
//   2) Cameras File에 보정 결과(.cameras.json)를 넣는다. 비우면 data/ 아래에서 가장 최근 것을 쓴다
//      만드는 법: 보정용 녹화 → .venv/bin/python tools/calibrate.py <녹화.tmr> --height <키>
//   3) Target에 움직일 RemoteAvatar를 넣는다. 비우면 장면에서 찾는다
// 폰 없이 시험: PhoneReceiverView의 Replay File에 녹화(.tmr)를 넣거나, python3 tools/fake_phone.py --cams 1,2,3 --scene
using System.IO;
using Touching.Core;
using Touching.Remote;
using Touching.Retarget;
using Touching.Sources;
using UnityEngine;

namespace Touching.Triangulate
{
    [RequireComponent(typeof(PhoneReceiverView))]
    public class PhoneMocap : MonoBehaviour
    {
        [Tooltip("보정 결과 파일(.cameras.json). 저장소 맨 위 기준 경로도 된다. 비우면 data/ 아래에서 가장 최근 것")]
        public string camerasFile = "";
        [Tooltip("움직일 캐릭터(RemoteAvatar). 비우면 장면에서 찾는다")]
        public RemoteAvatar target;

        [Header("삼각측량")]
        [Tooltip("이 신뢰도보다 낮은 2D 점은 쓰지 않는다 (패킷 값 0~1. 11/12 회의 시작값 0.4, 녹화를 보고 정한다)")]
        [Range(0f, 1f)] public float minScore = 0.3f;
        [Tooltip("구한 3D를 카메라에 다시 비췄을 때 이보다 어긋나면 그 카메라를 빼거나 점을 버린다 (px)")]
        public float maxErrorPx = 40f;
        [Tooltip("점을 푸는 카메라 조합이 바뀔 때(한 대가 잠깐 빠짐) 위치가 뚝 끊기지 않게 이 시간에 걸쳐 넘긴다 (초). 0이면 끔")]
        [Range(0f, 2f)] public float switchBlendSec = 0.5f;

        [Header("빈 관절 채우기")]
        [Tooltip("카메라 한 대만 본 몸 관절을 그 카메라 시선 + 뼈 길이로 채운다 (#141). 끄면 그 관절은 직전 값에 멈춘다")]
        public bool singleViewFill = true;
        [Tooltip("채운 점이 직전 자세에서 이보다 멀면 쓰지 않는다 (m). 녹화로 정한 값 0.12")]
        [Range(0.05f, 0.5f)] public float fillGuard = 0.12f;
        [Tooltip("3D 계산에서 뺄 카메라 (비트 = 카메라 번호, 예: 1<<2 = 폰 2). 수신 · 녹화는 그대로 — 대수 비교 · 데모용")]
        public int skipCams;

        [Header("다리 곧게 펴기 (12/8)")]
        [Tooltip("무릎 · 발목을 카메라 2대 이상이 못 보는 동안 그 다리를 곧게 선 자세로 천천히 돌려놓는다. 노트북 앞에 서서 책상이 다리를 가릴 때 무릎이 기괴하게 꺾이던 것 (12/8 스튜디오)")]
        public bool straightenLegs = true;
        [Tooltip("못 본 지 이만큼(초) 지나야 펴기 시작한다 (발차기 · 돌기처럼 잠깐 가려지는 건 그대로)")]
        [Range(0f, 2f)] public float straightenAfter = 0.3f;
        [Tooltip("펴는 데(또는 다시 보였을 때 돌아오는 데) 걸리는 시간 (초)")]
        [Range(0.05f, 3f)] public float straightenSec = 0.6f;

        [Header("떨림 줄이기 (One Euro)")]
        public bool smooth = true;
        [Tooltip("낮을수록 가만히 있을 때 덜 떨리지만 느리게 따라온다 (Hz)")]
        public float minCutoff = 2.0f;
        [Tooltip("높을수록 빠른 동작을 덜 늦게 따라온다")]
        public float beta = 1.5f;

        [Header("손 (결정 0021: 손바닥 뒤집힘 + 주먹)")]
        [Tooltip("손 값을 계산해 자세에 넣는다")]
        public bool hands = true;
        [Tooltip("손바닥 방향을 카메라마다 따로 견줘 정한다 (12/17, PalmRoll). 끄면 예전처럼 3D 손 점 세 개로 바로 구한다")]
        public bool palmVote = true;
        [Tooltip("손 방향 떨림 줄이기 (낮을수록 부드럽지만 늦게 따라온다). 손 점은 몸보다 많이 튄다")]
        public float handCutoff = 1.5f;
        public float handBeta = 0.3f;
        [Tooltip("손을 못 잡았을 때 직전 값을 유지하는 시간(초). 넘으면 손은 팔만 따라간다")]
        public float handHoldSec = 1f;   // 12/9: 0.5초는 손이 자꾸 끊겼다
        [Tooltip("손가락별 굽힘 (12/9, Version 3). 끄면 받는 쪽은 주먹 값 하나로 다섯 손가락을 같이 굽힌다")]
        public bool fingers = false;   // 12/9 시험: 손가락 하나하나는 못 따라가서 끔 (주먹 값만)

        [Header("발 방향 (12/9)")]
        [Tooltip("발뒤꿈치 → 발가락 방향을 계산해 자세에 넣는다. 끄면 받는 쪽 발은 골반 방향만 따라간다")]
        public bool feet = true;
        public float footCutoff = 1.5f, footBeta = 0.3f;
        [Tooltip("발을 못 잡았을 때 직전 값을 유지하는 시간(초)")]
        public float footHoldSec = 0.5f;

        [Header("상태 (보기용)")]
        public string status = "대기";
        [Tooltip("이번에 쓴 카메라 수")]
        public int cameras;
        [Tooltip("3D로 만든 몸 관절 수 (COCO 17점 중)")]
        public int bodyPoints;
        [Tooltip("다시 비춘 오차 평균 (px)")]
        public float errorPx;
        // 위치 맞추기가 지금도 맞는지 보는 숫자 (12/10): 최근 약 1초의 다시 비춘 오차 · 3대가 다 쓰인 점의 비율.
        // 카메라가 밀리거나 측정이 나빴으면 오차가 커지고, 맞지 않는 카메라가 빠져 3대 비율이 떨어진다
        public float LiveErrorPx { get; private set; } = -1f;
        public float LiveAllCams { get; private set; } = -1f;
        /// <summary>0 = 아직 모름, 1 = 좋음, 2 = 보통, 3 = 다시 맞추기 권장. 기준은 시작값 (파일 오차 6px = 정상, 20px = 허리가 꺾여 보임)</summary>
        public int LiveGrade => LiveErrorPx < 0f ? 0 : LiveErrorPx < 12f && LiveAllCams > 0.6f ? 1 : LiveErrorPx < 20f && LiveAllCams > 0.3f ? 2 : 3;
        public string LiveQualityText
        {
            get
            {
                int g = LiveGrade;
                if (g == 0) return "";
                return string.Format("위치 정확도 {0} · 오차 {1:0}px · 3대로 본 점 {2:0}%", g == 1 ? "좋음" : g == 2 ? "보통" : "나쁨 — 다시 맞춰 주세요", LiveErrorPx, LiveAllCams * 100f);
            }
        }
        [Tooltip("한 카메라 + 뼈 길이로 채운 몸 관절 수 (17개 중)")]
        public int filledJoints;
        [Tooltip("못 잡아 이전 값을 유지 중인 관절 수 (17개 중)")]
        public int heldJoints;
        [Tooltip("곧게 펴는 중인 다리 수 (0~2)")]
        public int straightLegs;
        [Tooltip("1초에 만든 3D 자세 수")]
        public float fps;

        /// <summary>새 자세가 나올 때마다 (같은 객체를 다시 쓴다 → 들고 있지 말고 바로 쓰거나 복사)</summary>
        public event System.Action<PoseFrame> OnPose;
        public PoseFrame Latest => frame;
        public CameraRig Rig => rig;

        static readonly string[] CocoBody =
        {
            "nose", "left_eye", "right_eye", "left_ear", "right_ear", "left_shoulder", "right_shoulder", "left_elbow", "right_elbow",
            "left_wrist", "right_wrist", "left_hip", "right_hip", "left_knee", "right_knee", "left_ankle", "right_ankle",
        };

        [System.Serializable] class CameraEntry { public int cam; public double[] R; public double[] t; }
        [System.Serializable] class CameraFile { public string format; public CameraEntry[] cameras; }

        const int K = Frame2D.Keypoints, N = MocapJoints.Out;
        readonly CameraRig rig = new CameraRig();
        readonly FrameBundler bundler = new FrameBundler();
        readonly Triangulator tri = new Triangulator();
        readonly SingleViewFill fill = new SingleViewFill();
        readonly ViewSwitchBlend blend = new ViewSwitchBlend(Frame2D.Keypoints);
        readonly Frame2D take = new Frame2D();
        readonly float[] xyz = new float[K * 3];
        readonly bool[] held = new bool[N];
        readonly bool[] seen2 = new bool[SingleViewFill.Body];      // 이번 프레임에 카메라 2대 이상으로 푼 몸 점 (채움 아님)
        readonly LegStraight[] legs = { new LegStraight(11, 12, 13, 13, 15), new LegStraight(14, 15, 16, 14, 16) };
        readonly PoseFrame frame = new PoseFrame();
        readonly OneEuro[] filters = new OneEuro[N * 3];
        readonly OneEuro[] handFilters = new OneEuro[PoseFrame.HandFloats * 2];
        readonly float[] handRaw = new float[PoseFrame.HandFloats * 2];
        readonly bool[] handHas = new bool[2];
        readonly PalmRoll[] palms = { new PalmRoll(false), new PalmRoll(true) };
        readonly OneEuro[] fingerFilters = new OneEuro[PoseFrame.Fingers5 * 2], footFilters = new OneEuro[PoseFrame.FootFloats * 2];
        readonly float[] fingerRaw = new float[PoseFrame.Fingers5 * 2];
        readonly bool[] fingerHas = new bool[2], footHas = new bool[2];
        readonly double[] footSeen = new double[2];
        readonly double[] handSeen = new double[2];
        float[] cur = new float[N * 3], prev = new float[N * 3];
        bool hasPrev;
        MocapJoints.Layout layout;
        PhoneReceiverView view;
        ushort seq;
        double lastTime;
        int made;
        float fpsWindow;
        string loadedFile = "", loadedPath = "";

        static RemoteAvatar nextTarget;

        /// <summary>
        /// 코드로 붙일 때 쓴다: 움직일 캐릭터를 정한 채로 켠다. 그냥 AddComponent 하면 켜지는 순간 캐릭터를 스스로 골라서
        /// (다른 캐릭터의 가짜 동작을 끄는 등) 엉뚱한 캐릭터를 잡을 수 있다. go에 PhoneReceiverView가 있으면 그 수신기를 쓴다.
        /// </summary>
        public static PhoneMocap AddTo(GameObject go, RemoteAvatar target)
        {
            nextTarget = target;
            try { return go.AddComponent<PhoneMocap>(); }
            finally { nextTarget = null; }
        }

        void OnEnable()
        {
            view = GetComponent<PhoneReceiverView>();
            if (GetComponent<CameraCalibrator>() == null) gameObject.AddComponent<CameraCalibrator>();   // 위치 맞추기 단추 (앱 안에서 보정)
            var names = new string[K];
            for (int i = 0; i < K; i++) names[i] = i < CocoBody.Length ? CocoBody[i] : "kp" + i;
            layout = MocapJoints.Layout.FromNames(names);
            for (int i = 0; i < filters.Length; i++) filters[i] = new OneEuro();
            for (int i = 0; i < handFilters.Length; i++) handFilters[i] = new OneEuro();
            handHas[0] = handHas[1] = false;
            palms[0].Reset(); palms[1].Reset();
            for (int i = 0; i < fingerFilters.Length; i++) fingerFilters[i] = new OneEuro();
            for (int i = 0; i < footFilters.Length; i++) footFilters[i] = new OneEuro();
            fingerHas[0] = fingerHas[1] = footHas[0] = footHas[1] = false;
            bundler.Reset();
            blend.Reset();
            fill.Reset();
            hasPrev = false;
            foreach (var l in legs) l.Reset();
            LoadCameras();
            if (target == null && nextTarget != null) target = nextTarget;   // AddTo로 붙인 경우
            // 캐릭터를 안 정했으면: 가짜 동작(FakePoseSource)이 움직이던 캐릭터 = "내 캐릭터"를 물려받는다. 없으면 장면에서 찾는다
            if (target == null)
                foreach (var fake in FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None))
                    if (fake.target != null) { target = fake.target; break; }
            if (target == null) target = FindFirstObjectByType<RemoteAvatar>();
            // 같은 캐릭터에 가짜 동작이 같이 들어가면 서로 싸운다 → 가짜 쪽을 끈다
            foreach (var fake in FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None))
                if (fake.enabled && fake.target == target && target != null)
                {
                    fake.enabled = false;
                    Debug.Log("[폰 3D] 같은 캐릭터를 움직이던 FakePoseSource를 껐습니다: " + fake.name);
                }
        }

        /// <summary>보정 파일을 (다시) 읽는다</summary>
        [ContextMenu("보정 파일 다시 읽기")]
        public bool LoadCameras()
        {
            return LoadCamerasFrom(string.IsNullOrWhiteSpace(camerasFile) ? NewestCamerasFile() : Resolve(camerasFile.Trim()));
        }

        /// <summary>지금 읽어 둔 보정 파일 이름 (없으면 빈 문자열)</summary>
        public string LoadedCameras => loadedFile;
        /// <summary>지금 읽어 둔 보정 파일의 전체 경로 (없으면 빈 문자열)</summary>
        public string LoadedCamerasPath => loadedPath;

        /// <summary>
        /// 이 녹화(.tmr)를 찍을 때의 보정 파일을 찾는다 (#54 녹화 재생). 못 찾으면 빈 문자열.
        ///   1) 녹화 옆의 같은 이름: rec_….tmr → rec_….cameras.json (비상용으로 짝지어 둔 것, tools/replay_pack.py)
        ///   2) 같은 폴더에서 이름의 시각(rec_날짜_시각)이 녹화보다 앞선 보정 중 가장 늦은 것 (촬영 순서: 보정 → 동작)
        /// 녹화와 다른 날 · 다른 배치의 보정으로 틀면 3D가 엉망이 된다 → 재생할 때는 가장 최근 보정이 아니라 이것을 쓴다
        /// </summary>
        public static string CamerasFor(string recording)
        {
            if (string.IsNullOrEmpty(recording) || !File.Exists(recording)) return "";
            string side = Path.ChangeExtension(recording, null) + ".cameras.json";
            if (File.Exists(side)) return side;
            string name = Path.GetFileName(recording);
            if (name.Length < 19 || !name.StartsWith("rec_")) return "";
            string stamp = name.Substring(0, 19);                              // rec_20261127_013128
            string best = "", bestStamp = "";
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(recording), "rec_*.cameras.json"))
            {
                string n = Path.GetFileName(f);
                if (n.Length < 19) continue;
                string s = n.Substring(0, 19);
                if (string.CompareOrdinal(s, stamp) <= 0 && string.CompareOrdinal(s, bestStamp) > 0) { bestStamp = s; best = f; }
            }
            return best;
        }

        /// <summary>사람이 바뀌었다: 앞사람에게서 배운 뼈 길이 · 직전 자세를 잊는다. 카메라 위치는 그대로 (12/11 전시)</summary>
        public void ForgetPerson()
        {
            fill.Reset();
            hasPrev = false;
            foreach (var l in legs) l.Forget();
            foreach (var f in filters) f?.Reset();
        }

        /// <summary>이 보정 파일을 읽는다 (camerasFile 설정은 그대로 둔다 → LoadCameras()를 부르면 원래 것으로 돌아간다). 묶기 · 떨림 거르기도 처음부터</summary>
        public bool LoadCamerasFrom(string path)
        {
            rig.Clear();
            bundler.Reset();
            blend.Reset();
            fill.Reset();
            hasPrev = false;
            loadedFile = ""; loadedPath = "";
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                status = "보정 파일 없음 → tools/calibrate.py로 만들기 (" + (string.IsNullOrEmpty(path) ? "data/ 아래에 .cameras.json이 없음" : path) + ")";
                return false;
            }
            try
            {
                var file = JsonUtility.FromJson<CameraFile>(File.ReadAllText(path));
                if (file == null || file.cameras == null) throw new System.FormatException("cameras 목록이 없음");
                foreach (var c in file.cameras)
                    if (!rig.Set(c.cam, c.R, c.t)) throw new System.FormatException("카메라 " + c.cam + "의 값이 이상함");
            }
            catch (System.Exception e) when (e is IOException || e is System.FormatException || e is System.ArgumentException)
            {
                rig.Clear();
                status = "보정 파일을 못 읽음: " + e.Message;
                return false;
            }
            loadedFile = Path.GetFileName(path); loadedPath = Path.GetFullPath(path);
            status = "보정 파일 " + loadedFile + " (카메라 " + rig.Count + "대)";
            Debug.Log("[폰 3D] " + status + "\n" + path);
            return rig.Count >= 2;
        }

        static string Root()
        {
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));   // 저장소 맨 위
#else
            return Application.persistentDataPath;
#endif
        }

        static string Resolve(string p) => Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(Root(), p));

        internal static string NewestCamerasFile()
        {
            string dir = Path.Combine(Root(), Application.isEditor ? "data" : "recordings");   // 빌드한 앱은 녹화 · 보정이 앱 데이터 폴더의 recordings/에 남는다
            if (!Directory.Exists(dir)) return "";
            string best = "";
            System.DateTime bestTime = System.DateTime.MinValue;
            foreach (var f in Directory.GetFiles(dir, "*.cameras.json", SearchOption.AllDirectories))
            {
                var t = File.GetLastWriteTimeUtc(f);
                if (t > bestTime) { bestTime = t; best = f; }
            }
            return best;
        }

        void Update()
        {
            var rx = view != null ? view.Receiver : null;
            if (rx == null || rig.Count < 2) return;

            for (int cam = 0; cam < PhoneReceiver.MaxCams; cam++)
                if (rx.TryTake(cam, take)) bundler.Push(take);

            int guard = 0;
            while (guard++ < 4 && bundler.Next(rx.Now, out double time, out int cams))
            {
                cameras = cams;
                if (cams < 2) { status = "카메라가 1대뿐이라 3D를 못 만듦 (2대 이상 필요)"; continue; }
                Solve(time);
            }

            fpsWindow += Time.unscaledDeltaTime;
            if (fpsWindow >= 1f)
            {
                fps = made / fpsWindow;
                made = 0; fpsWindow = 0f;
                if (fps > 0f) status = "3D 만드는 중 · " + loadedFile;
            }
        }

        void Solve(double time)
        {
            int body = 0, solved = 0, solved3 = 0;
            double errSum = 0;
            blend.Tau = switchBlendSec;
            if (lastTime > 0 && time - lastTime > 0.5) fill.ForgetPose();   // 오래 끊겼으면 직전 자세로 고르지 않는다
            fill.Guard = fillGuard;
            fill.Begin();
            for (int k = 0; k < K; k++)
            {
                tri.Begin();
                for (int cam = 0; cam < FrameBundler.MaxCams; cam++)
                {
                    var v = bundler.Views[cam];
                    var pose = rig.Get(cam);
                    if (!v.Valid || pose == null || (skipCams >> cam & 1) != 0) continue;
                    float s = v.Kp[k * 3 + 2];
                    if (s < minScore) continue;
                    tri.Add(pose, v.Kp[k * 3], v.Kp[k * 3 + 1], v.Fx, v.Fy, v.Cx, v.Cy, s, cam);
                    if (k < SingleViewFill.Body) fill.Offer(k, pose, v.Kp[k * 3], v.Kp[k * 3 + 1], v.Fx, v.Fy, v.Cx, v.Cy, s);
                }
                bool ok = tri.Solve(maxErrorPx, out double x, out double y, out double z, out double e, out int used);
                if (k < SingleViewFill.Body) seen2[k] = ok && used >= 2;
                blend.Apply(k, tri, ok, time, ref x, ref y, ref z);
                if (ok)
                {
                    xyz[k * 3] = (float)x; xyz[k * 3 + 1] = (float)y; xyz[k * 3 + 2] = (float)z;
                    solved++; errSum += e;
                    if (used >= 3) solved3++;
                    if (k < CocoBody.Length) body++;
                }
                else xyz[k * 3] = xyz[k * 3 + 1] = xyz[k * 3 + 2] = float.NaN;
            }
            bodyPoints = body;
            filledJoints = singleViewFill ? fill.Fill(xyz) : 0;
            errorPx = solved > 0 ? (float)(errSum / solved) : 0f;
            if (solved >= 20 && rig.Count >= 3)
            {
                float all = (float)solved3 / solved;
                if (LiveErrorPx < 0f) { LiveErrorPx = errorPx; LiveAllCams = all; }
                else { LiveErrorPx += (errorPx - LiveErrorPx) * 0.03f; LiveAllCams += (all - LiveAllCams) * 0.03f; }
            }

            if (!MocapJoints.To17(layout, xyz, hasPrev ? prev : null, cur, held)) return;   // 아직 어깨·골반이 안 잡힘
            straightLegs = 0;
            foreach (var l in legs)
                if (l.Apply(cur, seen2, time, straightenLegs, straightenAfter, straightenSec)) straightLegs++;
            // 다음 프레임의 "직전 값"은 떨림을 줄이기 전 값으로 둔다 (빈 관절 유지 계산이 흔들리지 않게)
            var t = prev; prev = cur; cur = t;
            hasPrev = true;

            float dt = lastTime > 0 ? (float)(time - lastTime) : 1f / 30f;
            if (dt <= 0f || dt > 0.5f)
            {
                dt = 1f / 30f;
                for (int i = 0; i < filters.Length; i++) filters[i].Reset();
                for (int i = 0; i < handFilters.Length; i++) handFilters[i].Reset();
                palms[0].Reset(); palms[1].Reset();
                handHas[0] = handHas[1] = false;
                for (int i = 0; i < fingerFilters.Length; i++) fingerFilters[i].Reset();
                for (int i = 0; i < footFilters.Length; i++) footFilters[i].Reset();
                fingerHas[0] = fingerHas[1] = footHas[0] = footHas[1] = false;
            }
            lastTime = time;

            heldJoints = 0;
            frame.HeldMask = 0;
            for (int j = 0; j < N; j++)
            {
                if (held[j]) { heldJoints++; frame.SetHeld(j, true); }
                for (int ax = 0; ax < 3; ax++)
                {
                    int i = j * 3 + ax;
                    frame.Xyz[i] = smooth ? filters[i].Filter(prev[i], dt, minCutoff, beta) : prev[i];
                }
            }
            SolveHands(time, dt);
            SolveFeet(time, dt);
            frame.Seq = seq++;
            frame.Time = time;
            made++;
            if (target != null) target.Push(frame);
            var handler = OnPose;
            if (handler != null) handler(frame);
        }

        Vector3 P17(int j) => new Vector3(frame.Xyz[j * 3], frame.Xyz[j * 3 + 1], frame.Xyz[j * 3 + 2]);

        // 손바닥 방향 (12/17): 카메라마다 본 2D 손을 따로 견준다
        bool Palm(int side, Vector3 hand, float dt, out Vector3 n)
        {
            n = default;
            if (!hands || !palmVote) return false;
            int sh = side == PoseFrame.RightHand ? 8 : 5;
            var p = palms[side];
            if (!p.Begin(P17(sh), P17(sh + 1), P17(sh + 2), hand, dt)) return false;
            for (int cam = 0; cam < FrameBundler.MaxCams; cam++)
            {
                var v = bundler.Views[cam];
                var pose = rig.Get(cam);
                if (!v.Valid || pose == null || (skipCams >> cam & 1) != 0) continue;
                p.Offer(pose, v.Kp, v.Fx, v.Fy);
            }
            return p.Finish(dt, out n);
        }

        // 손 값: 잡히면 떨림을 줄여 넣고, 잠깐 못 잡으면 직전 값을 유지하고, 오래 못 잡으면 뺀다 (받는 쪽 손은 팔만 따라간다)
        void SolveHands(double time, float dt)
        {
            const int H = PoseFrame.HandFloats;
            for (int side = 0; side < 2; side++)
            {
                int o = side * H;
                bool ok = hands && MocapJoints.Hand(layout, xyz, side == PoseFrame.RightHand, handRaw, o);
                if (!ok)
                {
                    if (handHas[side] && (!hands || time - handSeen[side] > handHoldSec))
                    {
                        handHas[side] = false;
                        for (int i = o; i < o + H; i++) handFilters[i].Reset();
                    }
                    frame.SetHand(side, handHas[side], true);
                    if (!handHas[side]) { fingerHas[side] = false; for (int i = 0; i < PoseFrame.Fingers5; i++) fingerFilters[side * PoseFrame.Fingers5 + i].Reset(); }
                    frame.SetFingers(side, handHas[side] && fingerHas[side]);   // 손을 직전 값으로 유지하는 동안은 손가락도 직전 값
                    continue;
                }
                var h = frame.Hands;
                for (int i = o; i < o + 6; i++) h[i] = smooth ? handFilters[i].Filter(handRaw[i], dt, handCutoff, handBeta) : handRaw[i];
                // 섞으면 길이가 1에서 벗어난다 → 다시 맞추고, 손바닥 방향은 손가락 방향과 직각으로
                var d = new Vector3(h[o], h[o + 1], h[o + 2]);
                var n = new Vector3(h[o + 3], h[o + 4], h[o + 5]);
                if (d.sqrMagnitude > 1e-8f) d.Normalize();
                if (palmVote)
                {
                    // 손목은 50도 넘게 꺾인 값이 드물다 (녹화의 95%가 47도 안) → 넘으면 잘못 잡은 것으로 보고 거기서 멈춘다
                    int wr = side == PoseFrame.RightHand ? 10 : 7;
                    Vector3 arm = P17(wr) - P17(wr - 1);
                    if (arm.sqrMagnitude > 1e-6f) d = Vector3.RotateTowards(arm.normalized, d, 50f * Mathf.Deg2Rad, 0f);
                    if (Palm(side, d, dt, out Vector3 voted)) n = voted;
                }
                n -= d * Vector3.Dot(n, d);
                if (n.sqrMagnitude > 1e-8f) n.Normalize();
                h[o] = d.x; h[o + 1] = d.y; h[o + 2] = d.z;
                h[o + 3] = n.x; h[o + 4] = n.y; h[o + 5] = n.z;
                // 주먹: 이번에 못 구했으면(NaN) 필터가 직전 값을 준다. 처음부터 없으면 편 손
                float fist = smooth ? handFilters[o + 6].Filter(handRaw[o + 6], dt, handCutoff, handBeta) : handRaw[o + 6];
                if (!float.IsNaN(fist)) h[o + 6] = Mathf.Clamp01(fist);
                else if (!handHas[side]) h[o + 6] = 0f;
                handHas[side] = true;
                handSeen[side] = time;
                frame.SetHand(side, true, false);

                // 손가락별 굽힘 (12/9): 못 구한 손가락(NaN)은 필터가 직전 값을 준다. 처음부터 없으면 주먹 값
                int fo = side * PoseFrame.Fingers5;
                bool fok = fingers && MocapJoints.Fingers(layout, xyz, side == PoseFrame.RightHand, fingerRaw, fo);
                if (fok || fingerHas[side])
                {
                    for (int i = fo; i < fo + PoseFrame.Fingers5; i++)
                    {
                        float v = smooth ? fingerFilters[i].Filter(fok ? fingerRaw[i] : float.NaN, dt, handCutoff, handBeta) : (fok ? fingerRaw[i] : float.NaN);
                        if (!float.IsNaN(v)) frame.Fingers[i] = Mathf.Clamp01(v);
                        else if (!fingerHas[side]) frame.Fingers[i] = h[o + 6];
                    }
                    fingerHas[side] = true;
                }
                frame.SetFingers(side, fingers && fingerHas[side]);
            }
        }

        // 발 방향 (12/9): 잡히면 떨림을 줄여 넣고, 잠깐 못 잡으면 직전 값, 오래 못 잡으면 뺀다 (받는 쪽 발은 골반 방향만 따라간다)
        void SolveFeet(double time, float dt)
        {
            const int F = PoseFrame.FootFloats;
            for (int side = 0; side < 2; side++)
            {
                int o = side * F;
                if (feet && MocapJoints.Foot(layout, xyz, side == 1, out Vector3 d))
                {
                    var v = new Vector3(
                        smooth ? footFilters[o].Filter(d.x, dt, footCutoff, footBeta) : d.x,
                        smooth ? footFilters[o + 1].Filter(d.y, dt, footCutoff, footBeta) : d.y,
                        smooth ? footFilters[o + 2].Filter(d.z, dt, footCutoff, footBeta) : d.z);
                    if (v.sqrMagnitude > 1e-8f) v.Normalize();
                    frame.Feet[o] = v.x; frame.Feet[o + 1] = v.y; frame.Feet[o + 2] = v.z;
                    footHas[side] = true;
                    footSeen[side] = time;
                }
                else if (footHas[side] && (!feet || time - footSeen[side] > footHoldSec))
                {
                    footHas[side] = false;
                    for (int i = o; i < o + F; i++) footFilters[i].Reset();
                }
                frame.SetFoot(side, footHas[side]);
            }
        }

        /// <summary>
        /// 다리 곧게 펴기 (12/8): 무릎 · 발목을 2대 이상이 못 본 지 after초가 지나면, 그 다리를 골반에서 바로 아래로 편 자세 쪽으로
        /// sec초에 걸쳐 섞는다. 다시 보이면 같은 속도로 실제 값으로 돌아온다. 뼈 길이는 잘 보일 때 잰 값(없으면 지금 값).
        /// 17관절 좌표(미터, +Y 위)를 그 자리에서 고친다 → 상대에게 가는 자세에도 들어간다.
        /// </summary>
        sealed class LegStraight
        {
            readonly int hip, knee, ankle, cKnee, cAnkle;   // 17관절 번호 · COCO 번호
            float w, thigh, shin;
            double lastSeen = -1, lastTime = -1;

            public LegStraight(int hip, int knee, int ankle, int cocoKnee, int cocoAnkle)
            { this.hip = hip; this.knee = knee; this.ankle = ankle; cKnee = cocoKnee; cAnkle = cocoAnkle; }

            public void Reset() { w = 0f; lastSeen = lastTime = -1; }
            public void Forget() { Reset(); thigh = shin = 0f; }

            public bool Apply(float[] j, bool[] seen2, double time, bool on, float after, float sec)
            {
                float dt = lastTime > 0 ? Mathf.Clamp((float)(time - lastTime), 0f, 0.2f) : 0f;
                lastTime = time;
                bool seen = seen2[cKnee] && seen2[cAnkle];
                float t = Len(j, hip, knee), s = Len(j, knee, ankle);
                if (seen)
                {
                    lastSeen = time;
                    if (t > 0.2f && t < 0.7f) thigh = thigh > 0 ? thigh + (t - thigh) * 0.05f : t;   // 잘 보일 때 뼈 길이를 천천히 배운다
                    if (s > 0.2f && s < 0.7f) shin = shin > 0 ? shin + (s - shin) * 0.05f : s;
                }
                else if (lastSeen < 0) lastSeen = time;
                bool want = on && !seen && time - lastSeen >= after;
                w = Mathf.MoveTowards(w, want ? 1f : 0f, dt / Mathf.Max(sec, 0.01f));
                if (w <= 0f) return false;

                float lt = thigh > 0 ? thigh : t, ls = shin > 0 ? shin : s;
                if (!(lt > 0f) || !(ls > 0f)) return false;
                float k = w * w * (3f - 2f * w);   // 부드럽게 시작 · 끝
                float hx = j[hip * 3], hy = j[hip * 3 + 1], hz = j[hip * 3 + 2];
                Mix(j, knee, hx, hy - lt, hz, k);
                Mix(j, ankle, hx, hy - lt - ls, hz, k);
                return true;
            }

            static float Len(float[] j, int a, int b)
            {
                float dx = j[a * 3] - j[b * 3], dy = j[a * 3 + 1] - j[b * 3 + 1], dz = j[a * 3 + 2] - j[b * 3 + 2];
                return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
            }

            static void Mix(float[] j, int i, float x, float y, float z, float k)
            {
                for (int a = 0; a < 3; a++)
                {
                    float target = a == 0 ? x : a == 1 ? y : z;
                    float v = j[i * 3 + a];
                    j[i * 3 + a] = float.IsNaN(v) ? target : v + (target - v) * k;
                }
            }
        }

        /// <summary>One Euro 필터: 느리게 움직일 때는 많이, 빠르게 움직일 때는 조금만 부드럽게 한다 (Casiez 2012)</summary>
        sealed class OneEuro
        {
            bool has;
            float x, dx;

            public void Reset() { has = false; }

            public float Filter(float value, float dt, float minCutoff, float beta)
            {
                if (float.IsNaN(value)) return has ? x : value;
                if (!has) { has = true; x = value; dx = 0f; return value; }
                float rawDx = (value - x) / dt;
                dx += Alpha(1f, dt) * (rawDx - dx);                       // 속도는 1Hz로 부드럽게
                float cutoff = minCutoff + beta * Mathf.Abs(dx);
                x += Alpha(cutoff, dt) * (value - x);
                return x;
            }

            static float Alpha(float cutoff, float dt)
            {
                float tau = 1f / (2f * Mathf.PI * cutoff);
                return 1f / (1f + tau / dt);
            }
        }

        void OnGUI()
        {
            if (view == null || !view.showOnScreen) return;
            string text = "폰 3D · " + status + "\n카메라 " + cameras + "대 · 몸 " + bodyPoints + "/17점 · 오차 " + errorPx.ToString("F1")
                          + "px · 채움 " + filledJoints + " · 유지 " + heldJoints + (straightLegs > 0 ? " · 다리 펴기 " + straightLegs : "") + " · " + fps.ToString("F0") + "fps";
            var style = GUI.skin.label;
            int old = style.fontSize; var oldAlign = style.alignment;
            style.fontSize = 15; style.alignment = TextAnchor.UpperRight;
            var size = style.CalcSize(new GUIContent(text));
            var box = new Rect(Screen.width - size.x - 30, 10, size.x + 20, size.y + 12);
            GUI.color = new Color(0, 0, 0, 0.6f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 10, box.y + 6, size.x, size.y), text, style);
            style.fontSize = old; style.alignment = oldAlign;
        }
    }
}
