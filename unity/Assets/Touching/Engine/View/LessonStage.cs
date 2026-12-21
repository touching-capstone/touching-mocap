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
//      돌려 보는 동안에도 상대에게는 내 실시간 자세가 그대로 간다 (내 화면만 멈춘다)
//   9) 가리키기 (#46):  3D 칸을 눌렀을 때 stage.PickJoint(화면 좌표, out 상대 것인가, out 관절) → stage.Point(상대 것인가, 관절) · stage.ClearPoint()
//  10) 상대 화면도 같이 멈추고 같은 관절을 보이게 (레슨 신호, 결정 0020 · #70) — 강사 쪽만 보낸다:
//        보내기:  if (stage.PollSignal(signal)) { LessonSignalCodec.Encode(signal, buf); room.LocalParticipant.PublishData(buf, reliable: true, topic: "lesson"); }   // 매 프레임 불러도 된다 (바뀔 때 + 0.5초마다만 true)
//        받기:    if (LessonSignalCodec.TryDecode(data, data.Length, signal)) stage.ApplySignal(signal);   // DataReceived는 다른 스레드일 수 있다 → 메인 스레드(Update)에서 부른다
// 프리팹은 손으로 고치지 않고 메뉴 Touching > 엔진 > 3D 무대 프리팹 다시 만들기 로 만든다.
using Touching.Core;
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
        public enum View { Overlay, SideBySide, MineOnly, PeerOnly }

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
        [Tooltip("나란히 보기: 칸을 왼쪽(나) · 오른쪽(상대)으로 나눠 따로 돌려 · 확대해 본다 (12/10). 끄면 예전처럼 한 화면에 둘")]
        public bool splitSideBySide = true;
        [Tooltip("겹쳐 · 나란히 보기에서 두 캐릭터를 제자리에 둔다 (걸어서 움직인 만큼은 반영하지 않음). 나와 상대의 좌표 원점이 달라도 자세를 겹쳐 비교할 수 있다. 내 동작만 보기는 실제 이동을 그대로 보여 준다")]
        public bool keepInPlace = false;   // 12/11 안무가: 앞뒤로 걸어도 제자리라 안 보인다 → 기본 끔 (카메라는 제자리를 본다, 아래 fixedCamera)
        [Tooltip("카메라가 캐릭터 골반이 아니라 제자리를 본다 → 앞뒤 · 좌우로 걷거나 굴신으로 낮아지는 게 화면에서 보인다 (12/11). 제자리에서 이만큼(m) 넘게 벗어나면 그만큼만 따라간다")]
        public bool fixedCamera = true;
        public float cameraFollowBeyond = 0.9f;
        [Tooltip("바닥 표시: 제자리 십자 + 발밑 그림자 (12/11 안무가: 공중에 떠 있는 느낌, 앞뒤 이동이 안 보임)")]
        public bool floorMarks = true;
        public Color shadowColor = new Color(0.10f, 0.12f, 0.18f, 0.35f);
        public Color crossColor = new Color(0.20f, 0.24f, 0.32f, 0.55f);
        public float shadowSize = 0.75f, crossSize = 0.5f;
        [Tooltip("바닥 표시 재질 (셰이더 Touching/FloorMark). 빌드에 셰이더가 들어가도록 프리팹이 이걸 가리킨다")]
        public Material floorMaterial;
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
        [Tooltip("상대 캐릭터를 회색 대신 상대 역할의 색(강사 핑크 · 수강생 라임)으로 칠한다")]
        public bool roleColors = true;
        [Range(0.2f, 1f)] public float peerAlpha = 0.8f;
        [Tooltip("상대 캐릭터에 씌우는 반투명 재질 (메뉴가 만들어 넣는다)")]
        public Material ghostMaterial;

        [Header("캐릭터 고르기 (12/9: 0 = 남자 · 1 = 여자)")]
        [Tooltip("고를 수 있는 Humanoid 모델(FBX). 0번 = 처음 프리팹에 들어 있는 것과 같은 캐릭터. 메뉴 '3D 무대 프리팹 다시 만들기'가 채운다")]
        public GameObject[] characters = new GameObject[0];

        /// <summary>지금 캐릭터 번호 (characters 안). 처음 프리팹 캐릭터면 0</summary>
        public int CharacterIndex { get; private set; }
        public string CharacterName => CharacterIndex < characters.Length && characters[CharacterIndex] != null ? characters[CharacterIndex].name : "";

        /// <summary>나와 상대 캐릭터를 characters[i]로 바꾼다. 색 · 겹쳐/나란히 · 가리키기 뼈를 다시 맞춘다</summary>
        public bool SetCharacter(int i)
        {
            if (i < 0 || i >= characters.Length || characters[i] == null || i == CharacterIndex) return false;
            if (myAvatar != null) myAvatar.SetCharacter(characters[i]);
            if (peerAvatar != null) peerAvatar.SetCharacter(characters[i]);
            CharacterIndex = i; PeerCharacterIndex = i;
            myHips = Hips(myAvatar); peerHips = Hips(peerAvatar);
            myBones = Bones(myAvatar); peerBones = Bones(peerAvatar);
            myRenderers = Renderers(myAvatar); peerRenderers = Renderers(peerAvatar); myShown = true; KeepPeerOriginal();   // 캐릭터가 바뀌면 원래 재질도 새로 (12/14: 예전 것을 쓰다 칸 수가 달라 멈춤)
            ApplyColors();
            bool show = peerShown; peerShown = !show; ShowPeer(show);
            SetView(view);
            return true;
        }

        /// <summary>상대 캐릭터 번호 (characters 안)</summary>
        public int PeerCharacterIndex { get; private set; }

        /// <summary>나와 상대 캐릭터를 따로 바꾼다 (성별에 따라 남 · 여 모델). 같으면 아무 일도 하지 않는다</summary>
        public bool SetCharacters(int mine, int peer)
        {
            bool okMine = mine >= 0 && mine < characters.Length && characters[mine] != null && mine != CharacterIndex;
            bool okPeer = peer >= 0 && peer < characters.Length && characters[peer] != null && peer != PeerCharacterIndex;
            if (!okMine && !okPeer) return false;
            if (okMine && myAvatar != null) { myAvatar.SetCharacter(characters[mine]); CharacterIndex = mine; }
            if (okPeer && peerAvatar != null) { peerAvatar.SetCharacter(characters[peer]); PeerCharacterIndex = peer; }
            myHips = Hips(myAvatar); peerHips = Hips(peerAvatar);
            myBones = Bones(myAvatar); peerBones = Bones(peerAvatar);
            myRenderers = Renderers(myAvatar); peerRenderers = Renderers(peerAvatar); myShown = true; if (okPeer) KeepPeerOriginal();   // 상대 캐릭터가 바뀌면 원래 재질도 새로 (12/14: 예전 것을 쓰다 칸 수가 달라 멈춤)
            ApplyColors();
            bool show = peerShown; peerShown = !show; ShowPeer(show);
            SetView(view);
            return true;
        }

        /// <summary>다음 캐릭터로 (마지막이면 처음으로)</summary>
        public void NextCharacter() { if (characters.Length > 1) SetCharacter((CharacterIndex + 1) % characters.Length); }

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
        [Tooltip("자세한 상태 (보정 파일 이름 · fps 등, 개발용). 화면에는 status를 쓴다")]
        public string statusDetail = "대기";

        /// <summary>3D 칸 그림</summary>
        public RenderTexture Texture => texture;
        /// <summary>체크포인트 재생 막대의 미리보기 그림 (12/14). 처음 부를 때 붙는다</summary>
        public CheckpointThumbs Thumbs { get { var t = GetComponent<CheckpointThumbs>(); return t != null ? t : gameObject.AddComponent<CheckpointThumbs>(); } }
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

        // ───────────────────────── 가리키기 (#46) ─────────────────────────

        [Header("가리키기")]
        [Tooltip("가리킨 관절에 띄우는 표시의 색")]
        public Color pointColor = new Color32(0x3A, 0x63, 0xFF, 0xFF);   // WEIV 파랑
        [Tooltip("표시 크기(m)")]
        public float pointSize = 0.13f;
        [Tooltip("누른 자리에서 이 거리(픽셀) 안에 있는 관절만 고른다")]
        public float pickRadiusPx = 45f;

        public bool IsPointing => pointing;
        /// <summary>가리키는 캐릭터가 상대 것인가 (false = 내 것)</summary>
        public bool PointOnPeer => pointOnPeer;
        /// <summary>가리키는 관절 (Joints17 번호)</summary>
        public int PointJoint => pointJoint;

        /// <summary>관절 하나를 가리킨다 (표시가 그 관절을 따라다닌다). onPeer = 상대 캐릭터의 관절인가</summary>
        public void Point(bool onPeer, int joint)
        {
            if (joint < 0 || joint >= Joints17.Count) return;
            pointing = true; pointOnPeer = onPeer; pointJoint = joint;
        }

        public void ClearPoint() => pointing = false;

        /// <summary>
        /// 3D 칸의 이 자리(화면 좌표: 픽셀, 왼쪽 아래 0,0)에서 가장 가까운 관절을 찾는다. pickRadiusPx 안에 없으면 false.
        /// 드래그(돌려 보기)와 구분은 부르는 쪽이 한다 — 누른 자리에서 거의 안 움직이고 뗐을 때만 부른다
        /// </summary>
        public bool PickJoint(Vector2 screenPos, out bool onPeer, out int joint) => PickJoint(screenPos, out onPeer, out joint, false, false);

        /// <summary>peerOnly / mineOnly = 그 캐릭터의 관절만 찾는다 (핀 잡기: 겹쳐 보기에서 다른 캐릭터 관절이 위에 겹쳐 있어도 수강생 것을 잡게)</summary>
        public bool PickJoint(Vector2 screenPos, out bool onPeer, out int joint, bool peerOnly, bool mineOnly)
        {
            onPeer = false; joint = -1;
            if (viewCamera == null) return false;
            Camera pickCam = CameraAt(screenPos, out Rect vp);
            if (split)   // 칸마다 한 명만 보인다
            {
                bool peerSide = pickCam == peerCamera;
                if ((peerSide && mineOnly) || (!peerSide && peerOnly)) return false;
                if (peerSide) peerOnly = true; else mineOnly = true;
            }
            float pw = vp.width * Screen.width, ph = vp.height * Screen.height;
            if (pw <= 0f || ph <= 0f) return false;
            Vector2 p = new Vector2(screenPos.x - vp.x * Screen.width, screenPos.y - vp.y * Screen.height);   // 칸 안의 픽셀
            float best = pickRadiusPx * pickRadiusPx;
            for (int who = 0; who < 2; who++)
            {
                if (who == 1 && !peerShown) continue;
                if (who == 0 && peerOnly) continue;
                if (who == 1 && mineOnly) continue;
                for (int j = 0; j < Joints17.Count; j++)
                {
                    if (!JointPosition(who == 1, j, out Vector3 w)) continue;
                    Vector3 v = pickCam.WorldToViewportPoint(w);
                    if (v.z <= 0f) continue;
                    float d = (new Vector2(v.x * pw, v.y * ph) - p).sqrMagnitude;
                    if (d < best) { best = d; onPeer = who == 1; joint = j; }
                }
            }
            return joint >= 0;
        }

        // ───── 핀: 관절을 잡아 끌어 자세 잡아 주기 (결정 0023, 12/4) ─────
        // 체크포인트를 멈춘 채로 수강생 캐릭터의 팔꿈치 · 손목 · 무릎 · 발목을 잡아 끈다 → Record.MovePinToward.
        // 강사 = 상대 캐릭터를, 수강생 = 내 캐릭터를 잡는다 (핀은 언제나 수강생 몸, 12/4 노트북 2대 시험 뒤 수강생도 끌 수 있게)
        // 리타게팅은 뼈 "방향"만 캐릭터에 옮기므로, 부모 관절 → 마우스 자리의 방향을 데이터 좌표로 바꿔 넘기면 뼈 길이는 그대로 팔이 따라 움직인다.
        // 마우스 자리 = 잡은 관절을 지나고 카메라를 마주 보는 평면 위의 점. 돌려 보기와 구분은 부르는 쪽이 (BeginPinDrag가 true면 그동안 돌려 보기를 끈다)
        int pinJoint = -1;
        float pinNextMove;
        [Tooltip("관절을 끄는 동안 핀을 고치는 간격 (초). 고칠 때마다 상대에게 보내고 파일에 남긴다")]
        public float pinDragInterval = 0.05f;

        /// <summary>지금 관절을 잡을 수 있나: 체크포인트 보는 중 · 멈춤 (강사는 수강생 캐릭터가 보일 때)</summary>
        public bool CanGrabPin => record != null && record.IsViewing && !record.Playing && (!record.teacher || peerShown);
        /// <summary>수강생 캐릭터가 상대 것인가 (강사 화면 = 상대, 수강생 화면 = 나)</summary>
        bool StudentIsPeer => record != null && record.teacher;
        RemoteAvatar StudentAvatar => StudentIsPeer ? peerAvatar : myAvatar;
        public bool PinDragging => pinJoint >= 0;
        public int PinJoint => pinJoint;

        /// <summary>이 자리(화면 픽셀, 왼쪽 아래 0,0)에 수강생 캐릭터의 옮길 수 있는 관절이 있으면 잡는다</summary>
        public bool BeginPinDrag(Vector2 screenPos)
        {
            pinJoint = -1;
            if (!CanGrabPin || !PickJoint(screenPos, out bool onPeer, out int joint, StudentIsPeer, !StudentIsPeer) || onPeer != StudentIsPeer || !Pin.Movable(joint)) return false;
            pinJoint = joint;
            pinNextMove = 0f;
            return true;
        }

        /// <summary>잡은 관절을 이 자리 쪽으로 (끄는 동안 매 프레임 불러도 된다)</summary>
        public void DragPin(Vector2 screenPos) => MovePinTo(screenPos, false);

        /// <summary>놓기: 마지막 자리로 고치고 놓는다</summary>
        public void EndPinDrag(Vector2 screenPos) { MovePinTo(screenPos, true); pinJoint = -1; }

        public void CancelPinDrag() => pinJoint = -1;

        void MovePinTo(Vector2 screenPos, bool final)
        {
            if (pinJoint < 0 || viewCamera == null || StudentAvatar == null) return;
            if (!CanGrabPin) { pinJoint = -1; return; }
            if (!final && Time.unscaledTime < pinNextMove) return;
            pinNextMove = Time.unscaledTime + pinDragInterval;
            int parent = Joints17.Parent[pinJoint];
            bool sp = StudentIsPeer;
            if (!JointPosition(sp, parent, out Vector3 p) || !JointPosition(sp, pinJoint, out Vector3 j)) return;
            Camera pinCam = CameraFor(sp, out Rect vp);
            float pw = vp.width * Screen.width, ph = vp.height * Screen.height;
            if (pw <= 0f || ph <= 0f) return;
            var ray = pinCam.ViewportPointToRay(new Vector3((screenPos.x - vp.x * Screen.width) / pw, (screenPos.y - vp.y * Screen.height) / ph, 0f));
            var plane = new Plane(-pinCam.transform.forward, j);
            if (!plane.Raycast(ray, out float t)) return;
            Vector3 target = ray.GetPoint(t);

            // 손목 · 발목을 잡으면 팔 · 다리 전체가 따라간다 (뼈 두 개 IK): 끝이 마우스 자리에 오도록 팔꿈치 · 무릎 자리를 푼다.
            // 12/4 노트북 2대 시험: 손목만 돌면 팔꿈치가 그대로라 "들어 올리기"가 안 됐다
            bool end = pinJoint == Joints17.LWrist || pinJoint == Joints17.RWrist || pinJoint == Joints17.LAnkle || pinJoint == Joints17.RAnkle;
            int root = Joints17.Parent[parent];
            if (end && JointPosition(sp, root, out Vector3 s) && SolveTwoBone(s, p, j, target, out Vector3 mid, out Vector3 tip))
            {
                record.MovePinToward(parent, ToData(mid - s));
                record.MovePinToward(pinJoint, ToData(tip - mid));
                return;
            }
            Vector3 dir = target - p;
            if (dir.sqrMagnitude < 1e-6f) return;
            record.MovePinToward(pinJoint, ToData(dir));
        }

        // 화면(월드) 방향 → 데이터 방향: 데이터는 오른손 좌표계 (Unity z 반대), 거울 모드면 캐릭터가 좌우를 뒤집어 보인다
        Vector3 ToData(Vector3 dir)
        {
            var data = new Vector3(dir.x, dir.y, -dir.z);
            var who = StudentAvatar;
            if (who != null && who.mirror) data.x = -data.x;
            return data;
        }

        /// <summary>
        /// 뼈 두 개(뿌리 s → 가운데 m → 끝 e)의 끝을 target에 놓는 가운데 자리. 뼈 길이는 그대로, 굽는 쪽은 지금 굽은 쪽.
        /// 닿지 않으면 그 방향으로 쭉 편다. 쭉 펴져 있어 굽는 쪽을 모르면 카메라 쪽으로 굽힌다
        /// </summary>
        bool SolveTwoBone(Vector3 s, Vector3 m, Vector3 e, Vector3 target, out Vector3 mid, out Vector3 tip)
        {
            mid = m; tip = e;
            float a = (m - s).magnitude, b = (e - m).magnitude;
            Vector3 st = target - s;
            float d = st.magnitude;
            if (a < 1e-4f || b < 1e-4f || d < 1e-4f) return false;
            Vector3 dirT = st / d;
            d = Mathf.Clamp(d, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-4f);
            Vector3 bend = Vector3.ProjectOnPlane(m - s, dirT);
            if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(viewCamera != null ? -viewCamera.transform.forward : Vector3.forward, dirT);
            if (bend.sqrMagnitude < 1e-6f) return false;
            bend.Normalize();
            float along = (a * a - b * b + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            mid = s + dirT * along + bend * h;
            tip = s + dirT * d;
            return true;
        }

        /// <summary>캐릭터의 그 관절이 지금 있는 자리 (월드). 캐릭터가 Humanoid가 아니면 false</summary>
        public bool JointPosition(bool onPeer, int joint, out Vector3 world)
        {
            world = default;
            var bones = onPeer ? peerBones : myBones;
            var avatar = onPeer ? peerAvatar : myAvatar;
            if (bones == null || avatar == null || joint < 0 || joint >= Joints17.Count) return false;
            var t = bones[avatar.mirror ? Joints17.MirrorOf[joint] : joint];   // 거울 모드면 자료의 왼쪽이 캐릭터의 오른쪽 뼈로 들어간다
            if (t == null) return false;
            world = t.position;
            if (joint == Joints17.TopHead) world += t.up * 0.12f;             // 머리 꼭대기 뼈는 없다 → 머리 뼈에서 조금 위
            return true;
        }

        static readonly HumanBodyBones[] BoneOf =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Neck, HumanBodyBones.Head, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        static Transform[] Bones(RemoteAvatar avatar)
        {
            if (avatar == null || avatar.character == null) return null;
            var anim = avatar.character.GetComponent<Animator>();
            if (anim == null || !anim.isHuman) return null;
            var b = new Transform[Joints17.Count];
            for (int j = 0; j < b.Length; j++) b[j] = anim.GetBoneTransform(BoneOf[j]);
            if (b[Joints17.CenterShoulder] == null) b[Joints17.CenterShoulder] = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
            return b;
        }

        void UpdateMarker()
        {
            bool show = pointing && (!pointOnPeer || peerShown) && JointPosition(pointOnPeer, pointJoint, out Vector3 w);
            if (!show) { if (marker != null) marker.gameObject.SetActive(false); return; }
            if (marker == null)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                g.name = "가리키는 표시";
                Destroy(g.GetComponent<Collider>());
                g.transform.SetParent(transform, false);
                marker = g.transform;
                markerRenderer = g.GetComponent<Renderer>();
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader != null) markerRenderer.material = new Material(shader) { name = "가리키는 표시" };
            }
            JointPosition(pointOnPeer, pointJoint, out w);
            marker.gameObject.SetActive(true);
            marker.position = w;
            marker.localScale = Vector3.one * pointSize * (1f + 0.18f * Mathf.Sin(Time.unscaledTime * 6f));   // 눈에 띄게 살짝 커졌다 작아진다
            block.Clear();
            block.SetColor("_BaseColor", pointColor);
            markerRenderer.SetPropertyBlock(block);
        }

        // ───────────────────────── 수업 기록 · 체크포인트 (결정 0023) ─────────────────────────

        /// <summary>
        /// 수업 기록 · 체크포인트 · 다른 곳 · 핀. 처음 부를 때 붙는다. 쓰는 법은 LessonRecord.cs 머리말.
        /// 수업 시작 = Record.Begin(), 끝 = Record.End(). 체크포인트 시작 · 정지 · 보기는 아래 함수로 (상대 화면은 레슨 신호가 맞춘다)
        /// </summary>
        public LessonRecord Record
        {
            get
            {
                if (record == null)
                {
                    record = GetComponent<LessonRecord>();
                    if (record == null) record = gameObject.AddComponent<LessonRecord>();
                    record.myAvatar = myAvatar; record.peerAvatar = peerAvatar; record.teacher = teacher;
                    if (GetComponent<LessonMusic>() == null) gameObject.AddComponent<LessonMusic>();
                }
                return record;
            }
        }
        LessonRecord record;

        /// <summary>체크포인트와 같이 트는 음악 (수정안 5). 처음 부를 때 붙는다. 곡은 data/music (빌드 앱 = 앱 데이터 폴더의 music)</summary>
        public LessonMusic Music { get { var _ = Record; return GetComponent<LessonMusic>(); } }

        /// <summary>
        /// 3D 칸 위에 보여 줄 수업 한 줄 (수정안 5): 3·2·1 · 녹화 중 · 체크포인트 · 시도 번호 · 준비 · 끝나면 자주 틀린 곳.
        /// 수업 기록이 없으면 빈 글
        /// </summary>
        public string LessonLine
        {
            get
            {
                if (record == null) return "";
                var r = record;
                if (r.IsCountingDown) return $"{Mathf.CeilToInt(r.CountdownLeft)} · 체크포인트 {r.MarkingNumber} 녹화 준비";
                if (r.IsMarking) return $"● 체크포인트 {r.MarkingNumber} 녹화 중 {r.MarkingSeconds:0.0}초";
                if (!r.IsViewing) return r.Solo ? "혼자 연습 · 체크포인트를 골라 주세요" : "";
                string head = (r.Review ? "복습 · " : r.Solo ? "혼자 연습 · " : "") + $"체크포인트 {r.Viewing.Number} · 시도 {r.Attempt}";
                if (r.AttemptDone) return head + " 끝 · " + r.FrequentLine(r.Viewing.Number) + " · 다시 하려면 재생(Space)";
                if (r.InPreRoll && r.Playing) return head + " · 준비…";
                return head + (r.Playing ? (r.DiffCount > 0 ? $" · 다른 곳 {r.DiffCount}곳" : " · 잘 맞아요") : " · 멈춤");
            }
        }

        /// <summary>혼자 모드 (전시 체험): 강사가 남긴 가장 최근 체크포인트를 혼자 따라 춘다. 첫 체크포인트를 열고 멈춰서 기다린다</summary>
        public bool StartSolo(string folder = null)
        {
            var r = Record;
            if (!r.BeginSolo(folder)) { status = r.status; return false; }
            if (!IsLive) GoLive();
            if (r.Checkpoints.Count == 0 || !r.View(r.Checkpoints[0].Number)) return false;
            r.Pause();
            return true;
        }

        public void StopSolo()
        {
            if (record != null) record.EndSolo();
            if (InPractice) { InPractice = false; peerOnLeft = false; SetView(view); }
        }

        /// <summary>나만의 연습실에 있는가</summary>
        public bool InPractice { get; private set; }

        /// <summary>
        /// 나만의 연습실 (12/11, 전시 체험): 왼쪽 = 강사 녹화, 오른쪽 = 지금 추는 나(실시간). 나란히 보기로 첫 체크포인트를 열고 멈춰서 기다린다.
        /// 혼자 모드(StartSolo)라 방 · 서버가 필요 없고, 녹화 폴더에는 아무것도 쓰지 않는다. 끝내기 = StopSolo()
        /// </summary>
        public bool StartPractice(string folder)
        {
            StopSolo();
            SetRole(false);   // 연습하는 사람 = 수강생 (내 캐릭터가 나, 상대 캐릭터가 강사)
            if (!StartSolo(folder)) { StopSolo(); return false; }
            InPractice = true;
            peerOnLeft = true;
            if (myAvatar != null && myAvatar.character != null) myAvatar.character.Recenter();
            if (peerAvatar != null && peerAvatar.character != null) peerAvatar.character.Recenter();
            SetView(View.SideBySide);
            return true;
        }

        /// <summary>사람이 바뀌었다 (전시: 다음 체험자). 앞사람의 몸 크기 기억을 지운다. 카메라 위치는 그대로</summary>
        public void NewPerson()
        {
            if (Mocap != null) Mocap.ForgetPerson();
            if (myAvatar != null && myAvatar.character != null) myAvatar.character.Recenter();
        }

        /// <summary>복습: 예전 수업의 구간 목록을 읽는다 (강사 시범 + 그때의 내 동작, 둘 다 녹화). 보기는 ViewCheckpoint(번호), 끝내기는 StopSolo()</summary>
        public bool StartReview(string folder = null)
        {
            var r = Record;
            if (!r.BeginReview(folder)) { status = r.status; return false; }
            if (!IsLive) GoLive();
            return r.Checkpoints.Count > 0;
        }

        /// <summary>체크포인트를 보는 중인가 (그 구간을 되풀이)</summary>
        public bool InCheckpoint => record != null && record.IsViewing;

        /// <summary>체크포인트 보기: 최근 30초 돌려 보기는 끝내고 그 구간을 되풀이한다</summary>
        public bool ViewCheckpoint(int number)
        {
            if (!IsLive) GoLive();
            return Record.View(number);
        }

        /// <summary>체크포인트 보기를 끝내고 실시간으로</summary>
        public void CloseCheckpoint() { if (record != null) record.Close(); }

        // ───────────────────────── 레슨 신호 (결정 0020, #70): 상대 화면도 같이 멈추고 같은 관절을 보이게 ─────────────────────────

        [Header("레슨 신호")]
        [Tooltip("상태가 안 바뀌어도 이 시간(초)마다 다시 보낸다 (잃어버린 신호 · 늦게 들어온 상대 맞추기)")]
        public float signalRepeatSec = 0.5f;
        [Tooltip("강사: 내가 돌리고 확대한 시점을 신호에 싣는다 (12/14 안무가 피드백, 레슨 신호 Version 4)")]
        public bool syncView = true;
        [Tooltip("수강생: 강사가 시점을 바꾸면 내 화면도 따라간다 (그 사이에 내가 돌린 것은 강사가 다시 바꿀 때까지 그대로)")]
        public bool followView = true;
        [Tooltip("시점만 바뀔 때 보내는 가장 짧은 간격 (초). 끄는 동안 매 프레임 보내지 않게")]
        public float viewSendSec = 0.05f;

        /// <summary>
        /// 보낼 신호가 있으면 채우고 true. 매 프레임 불러도 된다: 상태가 바뀌었을 때 바로, 그 밖에는 signalRepeatSec마다 true.
        /// 보내는 쪽은 강사만 (받은 쪽이 다시 보내면 서로 되돌린다) — 누가 보낼지는 부르는 쪽(App)이 정한다
        /// </summary>
        public bool PollSignal(LessonSignal into)
        {
            if (into == null) return false;
            scratch.Review = !IsLive; scratch.Playing = !IsLive && !IsPaused; scratch.Speed = PlaySpeed; scratch.Behind = Behind;
            scratch.Pointing = pointing; scratch.PointAtReceiver = pointing && pointOnPeer; scratch.PointJoint = pointJoint;
            // 체크포인트 (결정 0023): 남기는 중 · 보는 중이면 그 번호와 자리도 같이
            bool view = record != null && record.IsViewing, mark = record != null && record.IsMarking;
            scratch.Marking = mark; scratch.InCheckpoint = view;
            scratch.CheckpointNo = view ? record.Viewing.Number : mark ? record.MarkingNumber : 0;
            scratch.CheckpointPos = view ? record.Position : 0f;
            scratch.Attempt = view ? record.Attempt : 0;
            scratch.MusicStart = mark ? record.Marking.MusicStart : 0f;
            scratch.LoopFrom = view ? record.LoopFrom : 0f;
            scratch.LoopTo = view && record.LoopTo < record.Viewing.Length - 0.001f ? record.LoopTo : 0f;
            if (view) { scratch.Review = false; scratch.Playing = record.Playing; scratch.Speed = record.Speed; scratch.Behind = 0f; }
            // 시점 (Version 4): 강사가 돌리고 확대한 3D 보기
            scratch.HasView = syncView && orbit != null;
            if (scratch.HasView)
            {
                scratch.ViewMirror = myAvatar != null && myAvatar.mirror;
                scratch.ViewYaw = orbit.YawFromStart; scratch.ViewPitch = orbit.Pitch; scratch.ViewDist = orbit.DistanceRatio;
                Vector3 pan = orbit.Pan; scratch.PanX = pan.x; scratch.PanY = pan.y; scratch.PanZ = pan.z;
            }
            float since = Time.unscaledTime - lastSentAt;
            bool changed = !sentOnce || !scratch.SameLesson(lastSent);
            bool viewMoved = sentOnce && !scratch.SameView(lastSent) && since >= viewSendSec;
            if (!changed && !viewMoved && since < signalRepeatSec) return false;
            scratch.Seq = ++signalSeq;
            lastSent.CopyFrom(scratch);
            lastSentAt = Time.unscaledTime; sentOnce = true;
            into.CopyFrom(scratch);
            return true;
        }

        /// <summary>상대(강사)가 보낸 신호대로 내 화면을 맞춘다. 순서가 뒤집힌 신호는 버린다. 메인 스레드에서 부른다</summary>
        public void ApplySignal(LessonSignal s)
        {
            if (s == null) return;
            if (gotSignal && Time.unscaledTime - lastGotAt < 5f && !PoseCodec.IsNewer(s.Seq, lastGotSeq)) return;   // 5초 넘게 끊겼으면 상대가 다시 시작한 것으로 보고 받는다
            gotSignal = true; lastGotSeq = s.Seq; lastGotAt = Time.unscaledTime;

            ApplyCheckpointSignal(s);
            if (s.InCheckpoint) { }                                    // 체크포인트를 보는 중에는 최근 30초 돌려 보기를 쓰지 않는다
            else if (!s.Review) { if (!IsLive) GoLive(); }
            else if (!s.Playing)
            {
                if (!IsPaused) Pause();
                if (Mathf.Abs(Behind - s.Behind) > 0.02f) SeekBehind(s.Behind);
            }
            else
            {
                if (IsLive || IsPaused || Mathf.Abs(PlaySpeed - s.Speed) > 0.001f) Play(s.Speed);
                if (Mathf.Abs(Behind - s.Behind) > 0.3f) SeekBehind(s.Behind);          // 재생 중에는 조금 어긋나도 그대로 두고, 많이 벌어지면 맞춘다
            }

            if (s.Pointing) Point(!s.PointAtReceiver, s.PointJoint);   // 보낸 사람의 "받는 사람 캐릭터" = 내 캐릭터
            else ClearPoint();
            if (s.HasView && followView) ApplyView(s);
        }

        // 강사가 시점을 바꿨을 때만 따라간다 → 그 사이 수강생이 스스로 돌려 보는 것은 막지 않는다
        void ApplyView(LessonSignal s)
        {
            if (gotView && s.SameView(lastView)) return;
            gotView = true; lastView.CopyFrom(s);
            bool flip = s.ViewMirror != (myAvatar != null && myAvatar.mirror);   // 거울 모드가 서로 다르면 좌우가 반대
            float yaw = flip ? -s.ViewYaw : s.ViewYaw;
            var pan = new Vector3(flip ? -s.PanX : s.PanX, s.PanY, s.PanZ);
            if (orbit != null) orbit.SetView(yaw, s.ViewPitch, s.ViewDist, pan);
            if (split && peerOrbit != null) peerOrbit.SetView(yaw, s.ViewPitch, s.ViewDist, pan);
        }

        bool gotView;
        readonly LessonSignal lastView = new LessonSignal();

        // 강사가 체크포인트를 시작 · 정지하면 나도 같은 번호로 남기고, 강사가 보는 체크포인트와 자리를 따라간다
        void ApplyCheckpointSignal(LessonSignal s)
        {
            if (record == null && !s.Marking && !s.InCheckpoint) return;
            if (record != null && record.Solo) return;                 // 혼자 연습 중에는 상대 신호를 따르지 않는다
            var r = Record;
            if (s.Marking && !r.IsMarking) { if (r.IsViewing) r.Close(); r.StartCheckpoint(s.CheckpointNo, false, s.MusicStart); }
            else if (!s.Marking && r.IsMarking) r.StopCheckpoint();

            if (!s.InCheckpoint) { if (r.IsViewing) r.Close(); return; }
            if (!r.IsViewing || r.Viewing.Number != s.CheckpointNo)
            {
                if (!IsLive) GoLive();
                if (!r.View(s.CheckpointNo)) return;                   // 나에게 없는 체크포인트 (늦게 들어온 경우)
            }
            r.SetLoop(s.LoopFrom, s.LoopTo);
            if (s.Attempt > 0 && s.Attempt != r.Attempt) r.FollowAttempt(s.Attempt, s.CheckpointPos);
            if (s.Playing && r.AttemptDone) { }                        // 강사보다 먼저 끝까지 왔다 → 강사가 끝낼 때까지 기다린다 (내가 다음 시도로 넘어가지 않게)
            else if (s.Playing) { if (!r.Playing || Mathf.Abs(r.Speed - s.Speed) > 0.001f) r.Play(s.Speed); if (Mathf.Abs(r.Position - s.CheckpointPos) > 0.3f) r.Seek(s.CheckpointPos); }
            else if (s.CheckpointPos >= r.LoopTo - 0.05f) r.EndAttempt();   // 강사가 끝까지 왔다 → 나도 이 시도를 끝낸다 (전송 지연만큼 늦게 오는 쪽)
            else { if (r.Playing) r.Pause(); if (Mathf.Abs(r.Position - s.CheckpointPos) > 0.02f) r.Seek(s.CheckpointPos); }
        }

        readonly LessonSignal scratch = new LessonSignal(), lastSent = new LessonSignal();
        ushort signalSeq, lastGotSeq;
        float lastSentAt = -999f, lastGotAt = -999f;
        bool sentOnce, gotSignal;

        bool pointing, pointOnPeer;
        int pointJoint;
        Transform[] myBones, peerBones;
        Transform marker;
        Renderer markerRenderer;

        RenderTexture texture;
        OrbitView orbit;
        PhoneMocap mocap;
        DanceClipPlayer dance;
        Source current = Source.None;
        /// <summary>지금 내 캐릭터를 움직이는 것</summary>
        public Source CurrentSource => current;
        /// <summary>비어 있지 않으면 3D 칸 상태 문구를 이것으로 (촬영용 가짜 강사 FilmTeacher가 쓴다). 3·2·1 · 녹화 중 문구는 그대로</summary>
        [System.NonSerialized] public string statusOverride;
        Transform myHips, peerHips;
        Renderer[] myRenderers, peerRenderers;
        MaterialPropertyBlock block;
        bool peerShown = true;
        bool started, zoomedForSide;
        // 나란히 보기의 오른쪽 칸 (상대 캐릭터만 보는 두 번째 카메라)
        Camera peerCamera;
        OrbitView peerOrbit;
        Transform peerFocus;
        bool split;
        /// <summary>나란히 보기에서 상대(강사)가 왼쪽인가. 나만의 연습실에서 켜진다 (12/11). 보통 = 왼쪽 나 · 오른쪽 상대</summary>
        public bool PeerOnLeft => peerOnLeft;
        bool peerOnLeft;
        Rect stageViewport = new Rect(0f, 0f, 1f, 1f);
        public bool IsSplit => split;
        public OrbitView PeerOrbit => peerOrbit;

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
            myBones = Bones(myAvatar);
            peerBones = Bones(peerAvatar);
            myRenderers = Renderers(myAvatar);
            peerRenderers = Renderers(peerAvatar);
            peerOriginal = new Material[peerRenderers.Length][];
            for (int i = 0; i < peerRenderers.Length; i++) peerOriginal[i] = peerRenderers[i].sharedMaterials;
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
            ApplySplit();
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
            if (peerCamera != null) peerCamera.targetTexture = null;
            Release();
            texture = new RenderTexture(textureWidth, textureHeight, 24, RenderTextureFormat.ARGB32) { name = "LessonStage 3D 칸", antiAliasing = 4 };
            if (viewCamera == null) return;
            viewCamera.targetTexture = texture;
            viewCamera.clearFlags = CameraClearFlags.SolidColor;
            viewCamera.backgroundColor = background;
            if (peerCamera != null) { peerCamera.targetTexture = texture; peerCamera.backgroundColor = background; }
        }

        void Release()
        {
            if (texture == null) return;
            if (RenderTexture.active == texture) RenderTexture.active = null;
            texture.Release();
            Destroy(texture);
            texture = null;
        }

        /// <summary>3D 칸의 화면 위치 (화면 비율 0~1, 왼쪽 아래가 (0,0)). 그 칸 안에서 시작한 드래그·휠만 받는다</summary>
        public void SetViewport(Rect rect)
        {
            stageViewport = rect;
            ApplySplit();
        }

        // 나란히 보기 = 칸을 반으로: 왼쪽 카메라는 나만, 오른쪽 카메라는 상대만 그린다 (캐릭터는 지금처럼 좌우로 벌려 둔다).
        // 칸마다 OrbitView가 따로 있어 따로 돌리고 확대한다
        void ApplySplit()
        {
            split = splitSideBySide && started && view == View.SideBySide && viewCamera != null && texture != null;
            if (split && peerCamera == null) MakePeerCamera();
            Rect vp = stageViewport;
            if (viewCamera != null) viewCamera.rect = split ? new Rect(peerOnLeft ? 0.5f : 0f, 0f, 0.5f, 1f) : new Rect(0f, 0f, 1f, 1f);
            var left = new Rect(vp.x, vp.y, vp.width * 0.5f, vp.height);
            var right = new Rect(vp.x + vp.width * 0.5f, vp.y, vp.width * 0.5f, vp.height);
            if (orbit != null) orbit.viewport = split ? (peerOnLeft ? right : left) : vp;
            if (peerCamera != null)
            {
                peerCamera.enabled = split;
                peerCamera.rect = new Rect(peerOnLeft ? 0f : 0.5f, 0f, 0.5f, 1f);
                peerOrbit.viewport = peerOnLeft ? left : right;
                peerOrbit.enabled = split;
            }
        }

        void MakePeerCamera()
        {
            peerFocus = new GameObject("보는 점 (상대)").transform;
            peerFocus.SetParent(transform, false);
            peerFocus.position = peerHips != null ? peerHips.position : transform.position + Vector3.up;
            var go = new GameObject("오른쪽 칸 카메라 (상대)");
            go.transform.SetParent(viewCamera.transform.parent, false);
            peerCamera = go.AddComponent<Camera>();
            peerCamera.CopyFrom(viewCamera);
            peerCamera.targetTexture = texture;
            peerCamera.depth = viewCamera.depth + 1f;
            Vector3 f = peerFocus.position;
            go.transform.SetPositionAndRotation(new Vector3(f.x, 1.2f, f.z - startDistance), Quaternion.Euler(5f, 0f, 0f));
            peerOrbit = go.AddComponent<OrbitView>();
            peerOrbit.target = peerFocus;
            if (orbit != null)
            {
                peerOrbit.heightOffset = orbit.heightOffset; peerOrbit.rotateSpeed = orbit.rotateSpeed; peerOrbit.zoomStep = orbit.zoomStep;
                peerOrbit.minDistance = orbit.minDistance; peerOrbit.maxDistance = orbit.maxDistance; peerOrbit.maxPan = orbit.maxPan;
                peerOrbit.minPitch = orbit.minPitch; peerOrbit.maxPitch = orbit.maxPitch;
                peerOrbit.followSpeed = orbit.followSpeed; peerOrbit.smoothSpeed = orbit.smoothSpeed;
            }
            peerOrbit.Recenter();
        }

        void OnEnable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += BeforeCamera;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += AfterCamera;
        }

        void OnDisable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= AfterCamera;
        }

        readonly System.Collections.Generic.List<Renderer> hiddenForCamera = new System.Collections.Generic.List<Renderer>();

        // 왼쪽 칸을 그릴 때는 상대 것을, 오른쪽 칸을 그릴 때는 내 것을 잠깐 끈다 (돌려 보다가 뒤에 선 다른 캐릭터가 비치지 않게)
        void BeforeCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera cam)
        {
            if (!split || (cam != viewCamera && cam != peerCamera)) return;
            bool hidePeer = cam == viewCamera;
            foreach (var r in hidePeer ? peerRenderers : myRenderers) HideForCamera(r);
            bool studentIsPeer = record != null && record.teacher;
            if (studentIsPeer == hidePeer)
            {
                foreach (var r in bars) HideForCamera(r);
                foreach (var r in dots) HideForCamera(r);
            }
            if (markerRenderer != null && pointOnPeer == hidePeer) HideForCamera(markerRenderer);
            foreach (var r in hidePeer ? peerFloor : myFloor) HideForCamera(r);
        }

        void HideForCamera(Renderer r)
        {
            if (r == null || !r.enabled) return;
            r.enabled = false;
            hiddenForCamera.Add(r);
        }

        void AfterCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera cam)
        {
            if (hiddenForCamera.Count == 0) return;
            foreach (var r in hiddenForCamera) if (r != null) r.enabled = true;
            hiddenForCamera.Clear();
        }

        // 이 화면 자리(픽셀)를 그리는 카메라와 그 칸. 나란히 보기에서는 왼쪽 · 오른쪽이 다르다
        Camera CameraAt(Vector2 screenPos, out Rect vp)
        {
            vp = orbit != null ? orbit.viewport : stageViewport;
            bool rightHalf = screenPos.x / Mathf.Max(Screen.width, 1) >= stageViewport.x + stageViewport.width * 0.5f;
            if (split && peerCamera != null && rightHalf != peerOnLeft)
            {
                vp = peerOrbit.viewport;
                return peerCamera;
            }
            return viewCamera;
        }

        // 이 캐릭터를 그리는 카메라와 그 칸
        Camera CameraFor(bool onPeer, out Rect vp)
        {
            vp = orbit != null ? orbit.viewport : stageViewport;
            if (split && onPeer && peerCamera != null) { vp = peerOrbit.viewport; return peerCamera; }
            return viewCamera;
        }

        // ───────────────────────── 보기 · 색 ─────────────────────────

        /// <summary>겹쳐 · 나란히 · 내 동작만</summary>
        public void SetView(View v)
        {
            view = v;
            float half = v == View.SideBySide ? (peerOnLeft ? -sideGap : sideGap) * 0.5f : 0f;
            bool move = !(keepInPlace && v != View.MineOnly);
            Place(myAvatar, -half, move);
            Place(peerAvatar, half, move);
            if (started) ApplyColors();
            ApplySplit();
            SyncZoom();
        }

        // 나란히 보기에 들어갈 때 한 번 물러나고, 나올 때 한 번 다가간다 (SetView를 여러 번 불러도 한 번만)
        void SyncZoom()
        {
            if (!started || orbit == null) return;
            bool side = view == View.SideBySide && !splitSideBySide;   // 칸을 나누면 칸마다 한 명이라 물러날 필요가 없다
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

        // 폰 3대 3D만 원점이 "위치 맞추기의 가운데"다 → 그때만 원점을 제자리로 (12/16)
        void HomeAtOrigin(bool on)
        {
            if (myAvatar != null && myAvatar.character != null) myAvatar.character.homeAtOrigin = on;
        }

        void RecenterMine()
        {
            if (myAvatar != null && myAvatar.character != null) myAvatar.character.Recenter();
        }

        /// <summary>내 역할: 강사면 핑크, 수강생이면 라임 (디자인의 역할 색)</summary>
        public void SetRole(bool isTeacher)
        {
            teacher = isTeacher;
            if (record != null) record.teacher = isTeacher;
            ApplyColors();
        }

        Material[][] peerOriginal;
        void KeepPeerOriginal()
        {
            if (peerOriginal == null || peerRenderers == null) return;   // 아직 한 번도 안 바꿨으면 그대로
            peerOriginal = new Material[peerRenderers.Length][];
            for (int i = 0; i < peerRenderers.Length; i++) peerOriginal[i] = peerRenderers[i] != null ? peerRenderers[i].sharedMaterials : null;
        }
        [Tooltip("상대 캐릭터를 겹쳐 보기에서만 반투명으로 (나란히 · 상대만 보기는 불투명). 12/11 안무가: 투명하면 앞인지 뒤인지 안 보인다")]
        public bool ghostOnlyInOverlay = true;

        void ApplyColors()
        {
            if (!tint) return;
            Paint(myRenderers, teacher ? teacherColor : studentColor, null);
            // 상대 = 상대 역할의 색 (강사 핑크 · 수강생 라임). 겹쳐 볼 때만 비치게 조금 투명하다
            var other = teacher ? studentColor : teacherColor;
            bool ghost = !ghostOnlyInOverlay || view == View.Overlay;
            if (peerOriginal != null)
                for (int i = 0; i < peerRenderers.Length && i < peerOriginal.Length; i++) if (peerRenderers[i] != null && peerOriginal[i] != null) peerRenderers[i].sharedMaterials = peerOriginal[i];
            Paint(peerRenderers, roleColors ? new Color(other.r, other.g, other.b, ghost ? peerAlpha : 1f) : peerColor, ghost ? ghostMaterial : null);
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

        bool myShown = true;
        // 상대만 보기(PeerOnly)일 때 내 캐릭터를 숨긴다
        void ShowMine(bool show)
        {
            if (myShown == show) return;
            myShown = show;
            foreach (var r in myRenderers) r.enabled = show;
        }

        void ShowPeer(bool show)
        {
            if (peerShown == show) return;
            peerShown = show;
            foreach (var r in peerRenderers) r.enabled = show;
        }

        // 카메라가 볼 점: fixedCamera면 캐릭터의 제자리 (높이도 서 있을 때 골반 높이 고정 → 굴신으로 낮아지는 게 보인다).
        // 제자리에서 cameraFollowBeyond 넘게 벗어나면 넘은 만큼만 따라가서 화면 밖으로 나가지 않게
        Vector3 Anchor(RemoteAvatar a, Transform hips)
        {
            Vector3 h = hips != null ? hips.position : transform.position + Vector3.up;
            if (!fixedCamera || a == null || a.character == null || !a.character.HasHome) return h;
            Vector3 home = a.character.Home;
            Vector3 d = new Vector3(h.x - home.x, 0f, h.z - home.z);
            float m = d.magnitude;
            if (m > cameraFollowBeyond) home += d * ((m - cameraFollowBeyond) / m);
            return home;
        }

        Vector3 FocusPoint()
        {
            Vector3 mine = Anchor(myAvatar, myHips);
            if (view == View.SideBySide && !split && peerShown && peerHips != null) return (mine + Anchor(peerAvatar, peerHips)) * 0.5f;
            if (view == View.PeerOnly && peerShown && peerHips != null) return Anchor(peerAvatar, peerHips);
            return mine;
        }

        // ───────────────────────── 내 캐릭터를 움직이는 것 ─────────────────────────

        /// <summary>내 캐릭터를 폰 3대의 실시간 3D로 움직인다. 장면에 켜져 있는 폰 수신기(PhoneReceiverView)를 그대로 쓴다. 녹화 재생 중이었으면 끝내고 폰을 다시 받는다</summary>
        public void UseMocap()
        {
            var rx = Receiver();
            bool wasReplay = rx != null && rx.StopReplay();
            StartMocap();
            if (wasReplay || replayCameras) mocap.LoadCameras();   // 녹화의 보정으로 바꿔 두었으면 지금 폰 배치의 보정으로 되돌린다
            replayCameras = false; replayNote = "";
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
            // 녹화를 찍을 때의 보정으로 바꾼다 (지금 폰 배치의 보정으로 틀면 3D가 엉망이 된다)
            string cal = PhoneMocap.CamerasFor(rx.Receiver.ReplayPath);
            if (cal.Length > 0 && mocap.LoadCamerasFrom(cal)) { replayCameras = true; replayNote = ""; }
            else
            {
                replayNote = " · 이 녹화의 보정 파일을 못 찾음 (지금 보정 그대로 → 자세가 틀릴 수 있음)";
                Debug.LogWarning("[3D 무대] 녹화 재생: " + rx.Receiver.ReplayPath + " 의 보정 파일을 못 찾았습니다. 녹화 옆에 같은 이름의 .cameras.json을 두세요 (tools/replay_pack.py).");
            }
            RecenterMine();
            return true;
        }

        bool replayCameras;
        string replayNote = "";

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
            HomeAtOrigin(true);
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
            HomeAtOrigin(false);
            RecenterMine();
            current = Source.Dance;
        }

        /// <summary>내 캐릭터를 움직이던 것을 끈다 (캐릭터는 마지막 자세로 멈춘다)</summary>
        public void UseNothing()
        {
            if (mocap != null) mocap.enabled = false;
            StopDance();
            HomeAtOrigin(false);
            current = Source.None;
        }

        void StopDance()
        {
            if (dance != null) Destroy(dance.gameObject);
            dance = null;
        }

        void Update()
        {
            if (record != null && record.IsViewing && GetComponent<CheckpointThumbs>() == null) gameObject.AddComponent<CheckpointThumbs>();   // 처음 보는 바퀴부터 미리보기 그림을 남긴다
            // 돌려 보는 중에는 상대가 끊겨도 기록에 있는 자세를 계속 보여 준다
            ShowPeer(view != View.MineOnly && peerAvatar != null && (peerAvatar.IsConnected || peerAvatar.IsRecorded || (!peerAvatar.IsLive && peerAvatar.HistorySeconds > 0f)));
            ShowMine(view != View.PeerOnly || !peerShown);   // 상대가 없으면 나라도 보인다
            if (devKeys)
            {
                var kb = Keyboard.current;
                if (kb != null && (kb.f8Key.wasPressedThisFrame || (kb.altKey.isPressed && kb.pKey.wasPressedThisFrame)))
                {
                    if (Replaying) UseMocap();
                    else if (!UseReplay()) Debug.LogWarning("[3D 무대] 녹화를 틀지 못했습니다. data/recordings/ 에 .tmr이 있는지 확인하세요.");
                }
                if (kb != null && (kb.f9Key.wasPressedThisFrame || (kb.altKey.isPressed && kb.cKey.wasPressedThisFrame)))
                    NextCharacter();   // 캐릭터 고르기 시험 (12/8): F9 또는 Option/Alt + C
                // 수정안 5 (12/9): F10 = 혼자 모드 켜기/끄기 · F11 = 다음 곡 · Option/Alt + B = 뒤에서 보기
                if (kb != null && (kb.f10Key.wasPressedThisFrame || (kb.altKey.isPressed && kb.sKey.wasPressedThisFrame)))
                {
                    if (record != null && record.Solo) StopSolo();
                    else if (!StartSolo()) Debug.LogWarning("[3D 무대] 혼자 모드: " + Record.status);
                }
                if (kb != null && (kb.f11Key.wasPressedThisFrame || (kb.altKey.isPressed && kb.nKey.wasPressedThisFrame))) Music?.Next();
                if (kb != null && kb.altKey.isPressed && kb.bKey.wasPressedThisFrame) ViewFrom(180f);
            }
            if (current == Source.Mocap && mocap != null)
            {
                var rx = Receiver();
                bool replay = rx != null && rx.Receiver != null && rx.Receiver.Replaying;
                statusDetail = replay
                    ? string.Format("녹화 재생 (폰이 아니라 녹화 파일) · {0} · 카메라 {1}대 · {2:0}fps{3}", System.IO.Path.GetFileName(rx.Receiver.ReplayPath), mocap.cameras, mocap.fps, replayNote)
                    : string.Format("진짜 3D (폰 3대) · {0} · 카메라 {1}대 · {2:0}fps", mocap.status, mocap.cameras, mocap.fps);
                status = replay ? "녹화 재생 (폰 대신 녹화 파일)" + replayNote : ShortMocapStatus();
            }
            else if (current == Source.Dance && dance != null)
                statusDetail = status = dance.IsLoaded ? "영상에서 뽑은 춤 (카메라 1대 추정)" : dance.status;
            else statusDetail = status = "대기";
            if (!string.IsNullOrEmpty(statusOverride)) statusDetail = status = statusOverride;
            // 수업 중 3·2·1 · 녹화 중은 상태 칸에도 보인다 (화면이 status를 보여 주는 곳)
            if (record != null && (record.IsCountingDown || record.IsMarking)) status = LessonLine;
        }

        /// <summary>캐릭터를 이 방향에서 본다: 0 = 정면, 90 = 옆(캐릭터 왼쪽), 180 = 뒤. 몸이 향한 쪽 기준이 아니라 무대 기준</summary>
        public void ViewFrom(float yawDeg)
        {
            if (orbit == null) return;
            orbit.ResetView();
            if (Mathf.Abs(yawDeg) > 0.01f) orbit.Rotate(yawDeg / Mathf.Max(0.0001f, orbit.rotateSpeed), 0f);
            if (peerOrbit == null) return;
            peerOrbit.ResetView();
            if (Mathf.Abs(yawDeg) > 0.01f) peerOrbit.Rotate(yawDeg / Mathf.Max(0.0001f, peerOrbit.rotateSpeed), 0f);
        }

        // 화면에 보여 줄 짧은 상태 (12/4): 보정 파일 이름 · fps 같은 개발용 값은 statusDetail에만
        string ShortMocapStatus()
        {
            string s = mocap.status ?? "";
            if (s.StartsWith("보정 파일 없음") || s.StartsWith("보정 파일을 못 읽음")) return "카메라 위치를 먼저 맞춰 주세요";
            if (s.StartsWith("카메라가 1대뿐")) return "폰이 1대뿐이에요 (2대 이상 필요)";
            if (mocap.cameras <= 0 || mocap.fps <= 0.5f) return "폰을 기다리는 중";
            return "폰 " + mocap.cameras + "대 · 실시간";
        }

        void LateUpdate()
        {
            if (focus != null) focus.position = FocusPoint();
            if (peerFocus != null && peerHips != null) peerFocus.position = Anchor(peerAvatar, peerHips);
            UpdateFloorMarks();
            if (peerOrbit != null && orbit != null) peerOrbit.inputEnabled = orbit.inputEnabled;
            UpdateMarker();
            UpdateBodyMarks();
        }

        // ───── 수강생 몸에 그리는 표시 (12/4 노트북 2대 시험 뒤) ─────
        // 1) 다른 곳: 강사와 뼈 방향이 다른 뼈를 빨간 막대로 덮는다 (예전엔 막대 인형만 칠해서 사람 모양 캐릭터에는 안 보였다)
        // 2) 핀 "옮기기 전": 멈춰서 핀을 보는 동안, 옮긴 팔 · 다리의 원래 자리를 흰 막대 + 점으로 (지금 캐릭터는 잡아 준 자세)
        //    원래 자리 = 옮기지 않은 조상 관절(어깨 · 골반)에서 녹화의 뼈 방향 × 캐릭터 뼈 길이로 이어 간다 (리타게팅과 같은 방향 변환)
        [Header("수강생 몸 표시")]
        public Color diffColor = new Color32(0xFF, 0x3B, 0x3B, 0xFF);
        public float diffRadius = 0.04f;
        /// <summary>다른 곳(빨강) · 자주 틀린 곳(분홍) 막대를 그릴까. 꺼도 계산 · 교정 횟수는 그대로 센다 (전시 모드 Option/Alt+5, 12/17)</summary>
        [System.NonSerialized] public bool showDiffMarks = true;
        [Tooltip("빨간 막대를 카메라 쪽으로 당기는 거리(m): 팔 · 다리 / 몸통. 불투명한 내 캐릭터 안에 묻히지 않고 겉에 보이게 (12/4 수강생 화면에서 막대가 몸 속에 숨어 끝만 보였다)")]
        public float diffLiftLimb = 0.07f, diffLiftTorso = 0.17f;
        public Color beforeColor = new Color(1f, 1f, 1f, 1f);
        public float beforeRadius = 0.025f;
        [Tooltip("자주 틀린 곳(시도가 끝난 뒤) 중 가장 옅은 색. 많이 틀릴수록 diffColor 쪽으로 진해진다")]
        public Color heatLight = new Color32(0xFF, 0xC4, 0xC4, 0xFF);
        readonly System.Collections.Generic.List<Renderer> bars = new System.Collections.Generic.List<Renderer>(), dots = new System.Collections.Generic.List<Renderer>();
        readonly PoseFrame beforePose = new PoseFrame();
        readonly Vector3[] beforeWorld = new Vector3[Joints17.Count];
        readonly bool[] beforeDone = new bool[Joints17.Count];
        Material markMaterial;
        int barsUsed, dotsUsed;
        /// <summary>지금 그린 다른 곳 막대 수 · 핀 "옮기기 전" 관절 점 수 (확인용)</summary>
        public int DiffBarsShown { get; private set; }
        public int BeforeDotsShown { get; private set; }
        /// <summary>핀 "옮기기 전" 그 관절의 자리 (월드). 지금 안 그리면 false</summary>
        public bool BeforePosition(int joint, out Vector3 world) { world = beforeWorld[joint]; return BeforeDotsShown > 0 && beforeDone[joint]; }

        void UpdateBodyMarks()
        {
            barsUsed = 0; dotsUsed = 0;
            if (record != null)
            {
                bool sp = record.teacher;                                    // 수강생 캐릭터가 상대 것인가
                bool visible = !sp || peerShown, marks = visible && showDiffMarks;
                ushort diff = record.ShowHeat ? (ushort)0 : record.DiffMask;
                if (marks && record.ShowHeat)
                    for (int k = 0; k < PoseCompare.Bones; k++)
                    {
                        float h = record.Heat(k);
                        if (h <= record.missRateMin) continue;
                        if (!JointPosition(sp, PoseCompare.BoneA[k], out Vector3 a) || !JointPosition(sp, PoseCompare.BoneB[k], out Vector3 b)) continue;
                        float lift = IsTorsoBone(k) ? diffLiftTorso : diffLiftLimb;
                        Bar(TowardCamera(a, lift), TowardCamera(b, lift), diffRadius, Color.Lerp(heatLight, diffColor, Mathf.InverseLerp(record.missRateMin, 0.6f, h)));
                    }
                if (marks && diff != 0)
                    for (int k = 0; k < PoseCompare.Bones; k++)
                        if ((diff & (1 << k)) != 0 && JointPosition(sp, PoseCompare.BoneA[k], out Vector3 a) && JointPosition(sp, PoseCompare.BoneB[k], out Vector3 b))
                        {
                            float lift = IsTorsoBone(k) ? diffLiftTorso : diffLiftLimb;
                            Bar(TowardCamera(a, lift), TowardCamera(b, lift), diffRadius, diffColor);
                        }
                var pin = record.ActivePin;
                DiffBarsShown = barsUsed;
                if (visible && pin != null && !record.Playing && record.SampleStudent(beforePose)) DrawBefore(pin, sp);
                else for (int j = 0; j < Joints17.Count; j++) beforeDone[j] = false;
            }
            else DiffBarsShown = 0;
            BeforeDotsShown = dotsUsed;
            for (int i = barsUsed; i < bars.Count; i++) if (bars[i].gameObject.activeSelf) bars[i].gameObject.SetActive(false);
            for (int i = dotsUsed; i < dots.Count; i++) if (dots[i].gameObject.activeSelf) dots[i].gameObject.SetActive(false);
        }

        // 몸통 안쪽 뼈 (골반 → 척추 → 어깨 가운데 → 머리, 어깨 가운데 → 어깨, 골반 → 엉덩이)
        static bool IsTorsoBone(int k) => k == 0 || k == 1 || k == 2 || k == 3 || k == 6 || k == 9 || k == 12;

        Vector3 TowardCamera(Vector3 p, float dist)
        {
            if (viewCamera == null || dist <= 0f) return p;
            Camera c = CameraFor(record != null && record.teacher, out _);
            Vector3 d = c.transform.position - p;
            float m = d.magnitude;
            return m > dist * 2f ? p + d / m * dist : p;
        }

        void DrawBefore(Pin pin, bool sp)
        {
            var avatar = sp ? peerAvatar : myAvatar;
            bool mirror = avatar != null && avatar.mirror;
            for (int j = 0; j < Joints17.Count; j++) beforeDone[j] = false;
            float[] x = beforePose.Xyz;
            for (int j = 1; j < Joints17.Count; j++)                        // 부모가 앞 번호 → 차례로 이어 간다
            {
                if (!pin.Has(j)) continue;
                int parent = Joints17.Parent[j];
                Vector3 from;
                if (beforeDone[parent]) from = beforeWorld[parent];
                else if (!JointPosition(sp, parent, out from)) continue;     // 옮기지 않은 조상 = 지금 캐릭터 자리 그대로
                if (!JointPosition(sp, parent, out Vector3 pNow) || !JointPosition(sp, j, out Vector3 cNow)) continue;
                float len = (cNow - pNow).magnitude;                         // 캐릭터 뼈 길이 (핀은 길이를 안 바꾼다)
                var d = new Vector3(x[j * 3] - x[parent * 3], x[j * 3 + 1] - x[parent * 3 + 1], -(x[j * 3 + 2] - x[parent * 3 + 2]));
                if (mirror) d.x = -d.x;
                if (d.sqrMagnitude < 1e-8f || len < 1e-4f) continue;
                Vector3 to = from + d.normalized * len;
                beforeWorld[j] = to; beforeDone[j] = true;
                Bar(from, to, beforeRadius, beforeColor);
                Dot(to, beforeRadius * 3f, beforeColor);
            }
        }

        Renderer NextMark(PrimitiveType type)
        {
            var list = type == PrimitiveType.Sphere ? dots : bars;
            int used = type == PrimitiveType.Sphere ? dotsUsed++ : barsUsed++;
            if (used >= list.Count)
            {
                var g = GameObject.CreatePrimitive(type);
                g.name = type.ToString();
                Destroy(g.GetComponent<Collider>());
                g.transform.SetParent(transform, false);
                var r = g.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (markMaterial == null)
                {
                    var shader = Shader.Find("Universal Render Pipeline/Unlit");
                    if (shader != null) markMaterial = new Material(shader) { name = "수강생 몸 표시" };
                }
                if (markMaterial != null) r.sharedMaterial = markMaterial;
                list.Add(r);
            }
            var m = list[used];
            if (!m.gameObject.activeSelf) m.gameObject.SetActive(true);
            return m;
        }

        void Bar(Vector3 a, Vector3 b, float radius, Color color)
        {
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-8f) return;
            var r = NextMark(PrimitiveType.Cylinder);
            var t = r.transform;
            t.position = (a + b) * 0.5f;
            t.rotation = Quaternion.FromToRotation(Vector3.up, d);
            t.localScale = new Vector3(radius * 2f, d.magnitude * 0.5f, radius * 2f);   // 원기둥은 높이 2
            Tint(r, color);
        }

        void Dot(Vector3 p, float size, Color color)
        {
            var r = NextMark(PrimitiveType.Sphere);
            r.transform.position = p;
            r.transform.rotation = Quaternion.identity;
            r.transform.localScale = Vector3.one * size;
            Tint(r, color);
        }

        void Tint(Renderer r, Color color)
        {
            block.Clear();
            block.SetColor("_BaseColor", color);
            r.SetPropertyBlock(block);
        }

        // ───── 바닥 표시 (12/11): 제자리 십자 + 발밑 그림자. 앞뒤로 걸으면 그림자가 십자에서 멀어진다 ─────
        Renderer[] myFloor = new Renderer[0], peerFloor = new Renderer[0];
        Material shadowMat, crossMat;
        float floorY = float.NaN;

        void UpdateFloorMarks()
        {
            if (!floorMarks || !started) return;
            if (shadowMat == null)
            {
                var sh = floorMaterial != null ? floorMaterial.shader : Shader.Find("Touching/FloorMark");
                if (sh == null) { floorMarks = false; return; }
                shadowMat = new Material(sh) { name = "바닥 그림자" };
                shadowMat.SetColor("_BaseColor", shadowColor); shadowMat.SetFloat("_Mode", 0f);
                crossMat = new Material(sh) { name = "제자리 십자" };
                crossMat.SetColor("_BaseColor", crossColor); crossMat.SetFloat("_Mode", 1f);
                myFloor = new[] { FloorQuad("내 그림자", shadowMat), FloorQuad("내 제자리", crossMat) };
                peerFloor = new[] { FloorQuad("상대 그림자", shadowMat), FloorQuad("상대 제자리", crossMat) };
            }
            if (float.IsNaN(floorY)) floorY = FloorHeight();
            PlaceFloor(myFloor, myAvatar, myHips, myShown);
            PlaceFloor(peerFloor, peerAvatar, peerHips, peerShown && peerAvatar != null && (peerAvatar.IsConnected || peerAvatar.IsRecorded));
        }

        Renderer FloorQuad(string name, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Quad);
            g.name = name;
            Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(transform, false);
            g.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 위를 본다
            var r = g.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        // 바닥 높이 = 서 있는 내 캐릭터 몸의 가장 낮은 곳 (처음 한 번)
        float FloorHeight()
        {
            float y = float.PositiveInfinity;
            foreach (var r in myRenderers) if (r != null && !(r is ParticleSystemRenderer)) y = Mathf.Min(y, r.bounds.min.y);
            return float.IsInfinity(y) ? 0f : y;
        }

        void PlaceFloor(Renderer[] marks, RemoteAvatar a, Transform hips, bool show)
        {
            if (marks.Length < 2) return;
            bool ok = show && a != null && a.character != null && a.character.HasHome && hips != null;
            for (int i = 0; i < marks.Length; i++) if (marks[i].enabled != ok) marks[i].enabled = ok;
            if (!ok) return;
            Vector3 h = hips.position, home = a.character.Home;
            marks[0].transform.position = new Vector3(h.x, floorY + 0.004f, h.z);
            marks[0].transform.localScale = Vector3.one * shadowSize;
            marks[1].transform.position = new Vector3(home.x, floorY + 0.002f, home.z);
            marks[1].transform.localScale = Vector3.one * crossSize;
        }

        void OnDestroy()
        {
            if (viewCamera != null) viewCamera.targetTexture = null;
            if (peerCamera != null) peerCamera.targetTexture = null;
            Release();
        }
    }
}
