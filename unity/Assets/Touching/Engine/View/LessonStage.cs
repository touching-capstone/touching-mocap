// 레슨 화면의 3D 무대 (B → C, #41 · #166): 3D 칸 하나에 나와 상대를 같이 보여 주고, 잡고 돌려 본다
//
// 디자인(WEIV 클릭 프로토타입 · Figma weiv app)에 맞춘 것
//   - 3D 칸은 하나. 그 안에 상대 = 회색 반투명, 나 = 역할 색(수강생 라임 · 강사 핑크)
//   - 보기 3가지: 겹쳐(Overlay) · 나란히(SideBySide) · 내 동작만(MineOnly)
//   - 입장 준비 화면의 "내 3D · 실시간" 칸도 같은 프리팹을 MineOnly로 쓰면 된다
//
// 사용법 (C)
//   1) LessonStage.prefab을 씬에 놓는다 (화면에 안 보이는 먼 곳에 놓아도 된다)
//   2) 3D 칸에 그림을 넣는다:  panel.style.backgroundImage = Background.FromRenderTexture(stage.Texture);
//      칸 크기가 정해지면 stage.Resize(가로, 세로) (픽셀) — Texture가 새로 만들어지므로 다시 넣는다
//   3) 칸의 화면 위치를 알려 준다 (그 칸 안에서 시작한 드래그·휠만 받는다):  stage.SetViewport(rect);   // 화면 비율 0~1, 왼쪽 아래가 (0,0)
//   4) LiveKit: 보낼 자세 = stage.myAvatar (LiveKitConnectionTest의 myAvatar 자리), 받은 자세 = stage.peerAvatar.TryPush(bytes, length)
//      상대 캐릭터는 자세가 오는 동안에만 보인다 (끊기면 숨는다)
//   5) 내 캐릭터를 움직이는 것:  stage.UseMocap() = 폰 3대 실시간 3D · stage.UseDance() = 영상에서 뽑은 춤 · stage.UseNothing()
//      폰이 없을 때:  stage.UseReplay() = 폰 3대 녹화(.tmr)를 다시 틀어 같은 3D 계산을 돌린다 (status에 "녹화 재생"이라고 나온다). 끝내기 = UseMocap()
//      화면에 단추가 생기기 전까지는 F8(또는 Option/Alt + P)로 켜고 끈다 (devKeys)
//   6) 보기·색:  stage.SetView(LessonStage.View.Overlay) · stage.SetRole(강사인가)
//   7) 돌려 보기 단추를 따로 둘 때:  stage.Orbit.Rotate(dx, dy) · Zoom(steps) · ResetView()
//   8) 멈춤 · 되감기 · 느리게 (#166, 나와 상대를 같이 움직인다. 최근 30초):
//        stage.Pause() · stage.Play(속도 = 1, 느리게 = 0.5) · stage.Rewind(초) · stage.Forward(초) · stage.SeekBehind(초) · stage.GoLive()
//        조작 막대에 보여 줄 값: stage.IsLive · IsPaused · PlaySpeed · Behind(지금 몇 초 전을 보는가) · HistorySeconds(되감을 수 있는 길이)
//      돌려 보는 동안에도 상대에게는 내 실시간 자세가 그대로 간다 (내 화면만 멈춘다). 상대 화면까지 멈추려면 신호를 따로 보내야 한다 (#70)
// 프리팹은 손으로 고치지 않고 메뉴 Touching > 엔진 > 3D 무대 프리팹 다시 만들기 로 만든다.
using Touching.Remote;
using Touching.Sources;
using Touching.Triangulate;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Touching.View
{
    public class LessonStage : MonoBehaviour
    {
        public enum Source { None, Mocap, Dance }
        public enum View { Overlay, SideBySide, MineOnly }

        [Header("캐릭터")]
        [Tooltip("내 캐릭터. 이 캐릭터의 자세를 상대에게 보낸다")]
        public RemoteAvatar myAvatar;
        [Tooltip("상대 캐릭터. 받은 자세를 여기에 넣는다 (TryPush)")]
        public RemoteAvatar peerAvatar;

        [Header("보기")]
        public View view = View.Overlay;
        [Tooltip("나란히 보기에서 두 캐릭터 사이 거리(m)")]
        public float sideGap = 1.8f;
        [Tooltip("나란히 보기로 바꿀 때 카메라가 물러나는 비율 (두 캐릭터가 팔을 벌려도 칸에 들어오게)")]
        public float sideZoomOut = 1.35f;
        [Tooltip("겹쳐 · 나란히 보기에서 두 캐릭터를 제자리에 둔다 (걸어서 움직인 만큼은 반영하지 않음). 나와 상대의 좌표 원점이 달라도 자세를 겹쳐 비교할 수 있다. 내 동작만 보기는 실제 이동을 그대로 보여 준다")]
        public bool keepInPlace = true;
        public Camera viewCamera;
        [Tooltip("카메라가 따라가는 점 (자동으로 움직인다)")]
        public Transform focus;
        [Tooltip("칸의 그림 크기(픽셀). 화면 칸 크기가 정해지면 Resize로 맞춘다")]
        public int textureWidth = 1100;
        public int textureHeight = 1000;
        [Tooltip("칸 배경색. 알파 0이면 투명이지만 반투명 상대가 조금 어둡게 나온다")]
        public Color background = new Color32(0x10, 0x15, 0x23, 0xFF);   // WeivTheme의 3D 칸 색
        [Tooltip("처음 카메라 거리(m)")]
        public float startDistance = 3.8f;

        [Header("색 (디자인: 나 = 역할 색, 상대 = 회색 반투명)")]
        [Tooltip("캐릭터에 색을 입힌다. 최종 캐릭터가 자기 색을 쓰면 끈다")]
        public bool tint = true;
        public bool teacher = false;
        public Color studentColor = new Color32(0xC9, 0xE3, 0x8A, 0xFF);   // 라임
        public Color teacherColor = new Color32(0xF2, 0x6C, 0xB4, 0xFF);   // 핑크
        public Color peerColor = new Color(0.62f, 0.62f, 0.62f, 0.5f);     // 회색 반투명
        [Tooltip("상대 캐릭터에 씌우는 반투명 재질 (메뉴가 만들어 넣는다)")]
        public Material ghostMaterial;

        [Header("내 캐릭터를 움직이는 것")]
        [Tooltip("시작할 때 켤 것. None이면 밖에서 UseMocap · UseDance를 부를 때까지 가만히 있는다")]
        public Source startWith = Source.None;
        [Tooltip("영상 춤 파일(CSV). 비우면 data/video3d/ 에서 가장 최근 것")]
        public string danceFile = "";
        [Tooltip("녹화 재생에 쓸 파일(.tmr). 비우면 녹화 폴더에서 고른다 (이름에 dance가 있고 fast가 없는 것 먼저)")]
        public string replayFile = "";
        [Tooltip("개발 키: F8 또는 Option/Alt + P = 녹화 재생 켜기·끄기 (화면에 단추가 생기기 전까지)")]
        public bool devKeys = true;

        [Header("상태 (읽기 전용)")]
        public string status = "대기";

        /// <summary>3D 칸 그림</summary>
        public RenderTexture Texture => texture;
        public OrbitView Orbit => orbit;
        public Source Current => current;
        /// <summary>상대 캐릭터가 지금 보이는가 (자세가 오고 있고, 내 동작만 보기가 아님)</summary>
        public bool PeerVisible => peerShown;
        /// <summary>지금 폰이 아니라 녹화 파일을 틀고 있는가</summary>
        public bool Replaying
        {
            get { var rx = Receiver(); return rx != null && rx.Receiver != null && rx.Receiver.Replaying; }
        }
        /// <summary>폰 3대 계산 (UseMocap 뒤에만 있다). 카메라 수·fps·상태 문구를 화면에 보여 줄 때</summary>
        public PhoneMocap Mocap => mocap;
        /// <summary>영상 춤 재생기 (UseDance 뒤에만 있다). 멈춤·이동(Seek)을 화면에서 부를 때</summary>
        public DanceClipPlayer Dance => dance;

        // ───────────────────────── 멈춤 · 되감기 · 느리게 (#166) ─────────────────────────

        /// <summary>실시간을 보는 중인가 (false = 기록을 돌려 보는 중)</summary>
        public bool IsLive => myAvatar == null || myAvatar.IsLive;
        public bool IsPaused => myAvatar != null && myAvatar.IsPaused;
        /// <summary>돌려 보는 속도 (1 = 그대로, 0.5 = 느리게)</summary>
        public float PlaySpeed => myAvatar != null ? myAvatar.Speed : 1f;
        /// <summary>지금 몇 초 전을 보고 있는가 (실시간이면 0)</summary>
        public float Behind => myAvatar != null ? myAvatar.Behind : 0f;
        /// <summary>되감을 수 있는 길이 (초)</summary>
        public float HistorySeconds => myAvatar != null ? myAvatar.HistorySeconds : 0f;

        /// <summary>나와 상대를 지금 자세로 멈춘다. 내 자세 기록이 없으면 false</summary>
        public bool Pause()
        {
            if (myAvatar == null || !myAvatar.Pause()) return false;
            if (peerAvatar != null) { peerAvatar.Pause(); peerAvatar.SeekBehind(myAvatar.Behind); }
            return true;
        }

        /// <summary>돌려 보는 자리에서 재생한다 (1 = 그대로, 0.5 = 느리게). 실시간에서 부르면 지금부터 그 속도로 본다. 가장 새 기록을 따라잡으면 실시간으로 돌아간다</summary>
        public bool Play(float speed = 1f)
        {
            if (myAvatar == null || !myAvatar.Play(speed)) return false;
            if (peerAvatar != null) peerAvatar.Play(speed);
            return true;
        }

        /// <summary>seconds초 앞으로 되감는다 (멈춤 · 재생 상태는 그대로)</summary>
        public bool Rewind(float seconds) => SeekBehind(Behind + seconds);

        /// <summary>seconds초 뒤로 간다. 가장 새 기록을 넘으면 실시간으로 돌아간다</summary>
        public bool Forward(float seconds)
        {
            if (IsLive) return true;
            if (Behind - seconds <= 0.01f) { GoLive(); return true; }
            return SeekBehind(Behind - seconds);
        }

        /// <summary>가장 새 기록에서 seconds초 앞을 본다 (조작 막대를 끌 때)</summary>
        public bool SeekBehind(float seconds)
        {
            if (myAvatar == null || !myAvatar.SeekBehind(seconds)) return false;
            if (peerAvatar != null) peerAvatar.SeekBehind(myAvatar.Behind);
            return true;
        }

        /// <summary>실시간으로 돌아간다</summary>
        public void GoLive()
        {
            if (myAvatar != null) myAvatar.GoLive();
            if (peerAvatar != null) peerAvatar.GoLive();
        }

        RenderTexture texture;
        OrbitView orbit;
        PhoneMocap mocap;
        DanceClipPlayer dance;
        Source current = Source.None;
        Transform myHips, peerHips;
        Renderer[] myRenderers, peerRenderers;
        MaterialPropertyBlock block;
        bool peerShown = true;
        bool started, zoomedForSide;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            if (viewCamera != null)
            {
                orbit = viewCamera.GetComponent<OrbitView>();
                if (orbit == null) orbit = viewCamera.gameObject.AddComponent<OrbitView>();
            }
            if (focus == null)
            {
                focus = new GameObject("보는 점").transform;
                focus.SetParent(transform, false);
            }
            myHips = Hips(myAvatar);
            peerHips = Hips(peerAvatar);
            myRenderers = Renderers(myAvatar);
            peerRenderers = Renderers(peerAvatar);
            Resize(textureWidth, textureHeight);
        }

        void Start()
        {
            ApplyColors();
            SetView(view);
            ShowPeer(false);
            // 캐릭터가 자리를 잡은 뒤에 카메라를 캐릭터 앞에 놓는다 (캐릭터는 -Z를 바라본다 → 카메라는 -Z 쪽에서 +Z를 본다)
            focus.position = FocusPoint();
            if (orbit != null)
            {
                orbit.target = focus;
                Vector3 f = focus.position;
                viewCamera.transform.SetPositionAndRotation(new Vector3(f.x, 1.2f, f.z - startDistance), Quaternion.Euler(5f, 0f, 0f));
                orbit.Recenter();
            }
            started = true;
            SyncZoom();
            if (startWith == Source.Mocap) UseMocap();
            else if (startWith == Source.Dance) UseDance();
        }

        static Transform Hips(RemoteAvatar avatar)
        {
            if (avatar == null) return null;
            if (avatar.character != null)
            {
                var anim = avatar.character.GetComponent<Animator>();
                var hips = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
                if (hips != null) return hips;
            }
            return avatar.transform;
        }

        static Renderer[] Renderers(RemoteAvatar avatar)
        {
            if (avatar == null || avatar.character == null) return new Renderer[0];
            return avatar.character.GetComponentsInChildren<Renderer>(true);
        }

        // ───────────────────────── 그림 ─────────────────────────

        /// <summary>칸의 그림 크기(픽셀)를 바꾼다. Texture가 새로 만들어지므로 화면에 다시 넣어야 한다</summary>
        public void Resize(int width, int height)
        {
            textureWidth = Mathf.Clamp(width, 16, 4096);
            textureHeight = Mathf.Clamp(height, 16, 4096);
            if (texture != null && texture.width == textureWidth && texture.height == textureHeight) return;
            if (viewCamera != null) viewCamera.targetTexture = null;
            Release();
            texture = new RenderTexture(textureWidth, textureHeight, 24, RenderTextureFormat.ARGB32) { name = "LessonStage 3D 칸", antiAliasing = 4 };
            if (viewCamera == null) return;
            viewCamera.targetTexture = texture;
            viewCamera.clearFlags = CameraClearFlags.SolidColor;
            viewCamera.backgroundColor = background;
        }

        void Release()
        {
            if (texture == null) return;
            texture.Release();
            Destroy(texture);
            texture = null;
        }

        /// <summary>3D 칸의 화면 위치 (화면 비율 0~1, 왼쪽 아래가 (0,0)). 그 칸 안에서 시작한 드래그·휠만 받는다</summary>
        public void SetViewport(Rect rect)
        {
            if (orbit != null) orbit.viewport = rect;
        }

        // ───────────────────────── 보기 · 색 ─────────────────────────

        /// <summary>겹쳐 · 나란히 · 내 동작만</summary>
        public void SetView(View v)
        {
            view = v;
            float half = v == View.SideBySide ? sideGap * 0.5f : 0f;
            bool move = !(keepInPlace && v != View.MineOnly);
            Place(myAvatar, -half, move);
            Place(peerAvatar, half, move);
            SyncZoom();
        }

        // 나란히 보기에 들어갈 때 한 번 물러나고, 나올 때 한 번 다가간다 (SetView를 여러 번 불러도 한 번만)
        void SyncZoom()
        {
            if (!started || orbit == null) return;
            bool side = view == View.SideBySide;
            if (side == zoomedForSide) return;
            zoomedForSide = side;
            orbit.ScaleDistance(side ? sideZoomOut : 1f / Mathf.Max(sideZoomOut, 0.01f));
        }

        static void Place(RemoteAvatar avatar, float x, bool rootMotion)
        {
            if (avatar == null || avatar.character == null) return;
            avatar.character.placeOffset = new Vector3(x, 0f, 0f);
            if (avatar.character.rootMotion != rootMotion)
            {
                avatar.character.rootMotion = rootMotion;
                avatar.character.Recenter();   // 이동을 다시 켤 때는 지금 자리에서 시작
            }
        }

        void RecenterMine()
        {
            if (myAvatar != null && myAvatar.character != null) myAvatar.character.Recenter();
        }

        /// <summary>내 역할: 강사면 핑크, 수강생이면 라임 (디자인의 역할 색)</summary>
        public void SetRole(bool isTeacher)
        {
            teacher = isTeacher;
            ApplyColors();
        }

        void ApplyColors()
        {
            if (!tint) return;
            Paint(myRenderers, teacher ? teacherColor : studentColor, null);
            Paint(peerRenderers, peerColor, ghostMaterial);
        }

        // 재질마다 원래 밝기 차이(몸 · 관절)는 남기고 색만 바꾼다. swap이 있으면 재질 자체를 그걸로 바꾼다(반투명)
        void Paint(Renderer[] renderers, Color color, Material swap)
        {
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                float max = 0.01f;
                var gray = new float[mats.Length];
                for (int i = 0; i < mats.Length; i++)
                {
                    gray[i] = mats[i] != null && mats[i].HasProperty("_BaseColor") ? mats[i].GetColor("_BaseColor").grayscale : 1f;
                    if (gray[i] > max) max = gray[i];
                }
                if (swap != null)
                {
                    var ghost = new Material[mats.Length];
                    for (int i = 0; i < ghost.Length; i++) ghost[i] = swap;
                    r.sharedMaterials = ghost;
                }
                for (int i = 0; i < mats.Length; i++)
                {
                    float k = Mathf.Lerp(0.45f, 1f, gray[i] / max);
                    r.GetPropertyBlock(block, i);
                    block.SetColor("_BaseColor", new Color(color.r * k, color.g * k, color.b * k, color.a));
                    r.SetPropertyBlock(block, i);
                }
            }
        }

        void ShowPeer(bool show)
        {
            if (peerShown == show) return;
            peerShown = show;
            foreach (var r in peerRenderers) r.enabled = show;
        }

        Vector3 FocusPoint()
        {
            Vector3 mine = myHips != null ? myHips.position : transform.position + Vector3.up;
            if (view == View.SideBySide && peerShown && peerHips != null) return (mine + peerHips.position) * 0.5f;
            return mine;
        }

        // ───────────────────────── 내 캐릭터를 움직이는 것 ─────────────────────────

        /// <summary>내 캐릭터를 폰 3대의 실시간 3D로 움직인다. 장면에 켜져 있는 폰 수신기(PhoneReceiverView)를 그대로 쓴다. 녹화 재생 중이었으면 끝내고 폰을 다시 받는다</summary>
        public void UseMocap()
        {
            var rx = Receiver();
            if (rx != null) rx.StopReplay();
            StartMocap();
        }

        /// <summary>
        /// 폰 없이: 폰 3대 녹화(.tmr)를 수신기에 다시 틀고 그 데이터로 내 캐릭터를 움직인다 (3D 계산은 실시간과 같은 코드).
        /// file이 비면 replayFile, 그것도 비면 녹화 폴더에서 고른다. 못 틀면 false. status에 "녹화 재생"이라고 나온다
        /// </summary>
        public bool UseReplay(string file = null)
        {
            StartMocap();                       // 수신기가 없으면 여기서 생긴다
            var rx = Receiver();
            if (rx == null || !rx.StartReplay(string.IsNullOrEmpty(file) ? replayFile : file)) return false;
            RecenterMine();
            return true;
        }

        PhoneReceiverView Receiver()
        {
            if (mocap != null) return mocap.GetComponent<PhoneReceiverView>();
            return FindFirstObjectByType<PhoneReceiverView>();
        }

        void StartMocap()
        {
            StopDance();
            if (mocap == null)
            {
                // 이미 켜진 수신기가 있으면 거기에 붙인다 (새로 만들면 포트 9870이 겹친다). 수신기는 껐다 켜지 않는다 — 폰 시계 맞춤이 날아간다
                var receiver = FindFirstObjectByType<PhoneReceiverView>();
                var go = receiver != null ? receiver.gameObject : new GameObject("폰 3D (PhoneMocap)");
                mocap = go.GetComponent<PhoneMocap>();
                if (mocap == null) mocap = PhoneMocap.AddTo(go, myAvatar);
            }
            mocap.target = myAvatar;
            mocap.enabled = true;
            RecenterMine();
            current = Source.Mocap;
        }

        /// <summary>내 캐릭터를 영상에서 뽑은 춤으로 움직인다. file이 비면 danceFile, 그것도 비면 data/video3d/ 의 가장 최근 것</summary>
        public void UseDance(string file = null)
        {
            if (mocap != null) mocap.enabled = false;
            StopDance();
            var go = new GameObject("영상 춤 (DanceClipPlayer)");
            go.transform.SetParent(transform, false);
            go.SetActive(false);                 // 켜지는 순간 target을 읽으므로 먼저 넣고 켠다
            dance = go.AddComponent<DanceClipPlayer>();
            dance.target = myAvatar;
            dance.clipFile = string.IsNullOrEmpty(file) ? danceFile : file;
            dance.showOnScreen = false;          // 표시는 화면(C)이 status로 한다
            go.SetActive(true);
            RecenterMine();
            current = Source.Dance;
        }

        /// <summary>내 캐릭터를 움직이던 것을 끈다 (캐릭터는 마지막 자세로 멈춘다)</summary>
        public void UseNothing()
        {
            if (mocap != null) mocap.enabled = false;
            StopDance();
            current = Source.None;
        }

        void StopDance()
        {
            if (dance != null) Destroy(dance.gameObject);
            dance = null;
        }

        void Update()
        {
            // 돌려 보는 중에는 상대가 끊겨도 기록에 있는 자세를 계속 보여 준다
            ShowPeer(view != View.MineOnly && peerAvatar != null && (peerAvatar.IsConnected || (!peerAvatar.IsLive && peerAvatar.HistorySeconds > 0f)));
            if (devKeys)
            {
                var kb = Keyboard.current;
                if (kb != null && (kb.f8Key.wasPressedThisFrame || (kb.altKey.isPressed && kb.pKey.wasPressedThisFrame)))
                {
                    if (Replaying) UseMocap();
                    else if (!UseReplay()) Debug.LogWarning("[3D 무대] 녹화를 틀지 못했습니다. data/recordings/ 에 .tmr이 있는지 확인하세요.");
                }
            }
            if (current == Source.Mocap && mocap != null)
            {
                var rx = Receiver();
                bool replay = rx != null && rx.Receiver != null && rx.Receiver.Replaying;
                status = replay
                    ? string.Format("녹화 재생 (폰이 아니라 녹화 파일) · {0} · 카메라 {1}대 · {2:0}fps", System.IO.Path.GetFileName(rx.Receiver.ReplayPath), mocap.cameras, mocap.fps)
                    : string.Format("진짜 3D (폰 3대) · {0} · 카메라 {1}대 · {2:0}fps", mocap.status, mocap.cameras, mocap.fps);
            }
            else if (current == Source.Dance && dance != null)
                status = dance.IsLoaded ? "영상에서 뽑은 춤 (카메라 1대 추정)" : dance.status;
            else status = "대기";
        }

        void LateUpdate()
        {
            if (focus != null) focus.position = FocusPoint();
        }

        void OnDestroy()
        {
            if (viewCamera != null) viewCamera.targetTexture = null;
            Release();
        }
    }
}
