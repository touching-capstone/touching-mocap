// ③ 레슨 룸 화면 (#41, 11/23 촬영용 1차). 모양은 Entry/EntryScreens.uxml 의 "screen-lesson" + Theme/WeivTheme.uss
//
// 하는 일
//   - B의 3D 무대(LessonStage, 칸 하나에 나 + 상대)를 화면 칸에 넣는다
//       입장 전 미리보기의 "내 3D 캐릭터" 칸 = 내 동작만(MineOnly) · 레슨 룸의 3D 칸 = 겹쳐 / 나란히 / 내 동작만
//       무대는 하나만 쓴다 → 화면이 바뀌어도 3D 계산이 끊기지 않는다
//   - 내 동작: 폰 3대(UseMocap) 또는 영상 춤(UseDance). 무대의 status 문구("영상에서 뽑은 춤 …")를 꼭 보여 준다
//   - 방 연결 (로그인했을 때, #48): 강사 = "방 만들기" → 6자리 코드 / 수강생 = 코드 입력 + 화면에 보일 이름
//       → 앱 서버 /api/rooms/{code}/join → LiveKit 주소 + 입장권 + 역할(방을 만든 계정 = 강사) → LessonLiveKit.Join
//   - 거울 모드 (#46): 연습실 거울처럼 나 · 상대 캐릭터를 좌우로 뒤집어 본다 (RemoteAvatar.mirror). 내 화면에만, 보내는 자세는 그대로
//   - 멈춤 · 되감기 · 느리게 · 가리키기 (#46): 조작 막대 + 3D 칸 클릭(드래그가 아닐 때) → B의 LessonStage
//       강사 쪽만 레슨 신호(결정 0020)를 보내고, 수강생 화면은 받은 신호대로 따라간다 (방 안에서는 수강생 조작 막대를 잠근다)
//   - 세션 채팅 (#46): 방에 들어가면 채팅 카드가 보이고, 누르면 세션 채팅 화면(④ screen-chat, Figma "10 Session chat")으로 간다.
//       LessonLiveKit의 토픽 "chat"으로 방 안의 상대와 주고받는다. 레슨 룸에 있을 때 온 글은 카드에 "새 글 N".
//       화면에만 두고 저장하지 않는다 (방에 새로 들어가면 지운다)
//   - 방 연결 (로그인 없이, 개발용): 앱 서버 /api/livekit/token(#34) + 역할 · 영문 이름을 직접 고른다
// 설정(앱 서버 주소 · 이름 · 역할 · 내 동작)은 PlayerPrefs에 남겨 다음에 그대로 쓴다.

using System;
using System.Collections;
using System.Net.Http;
using System.Text;
using Touching.App.Lesson;
using Touching.App.Server;
using Touching.Core;
using Touching.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    [RequireComponent(typeof(UIDocument))]
    public class LessonRoomScreen : MonoBehaviour
    {
        [SerializeField] EntryScreens entry;
        [Tooltip("B의 3D 무대 (Engine/View/LessonStage.prefab)")]
        [SerializeField] LessonStage stage;
        [SerializeField] LessonLiveKit link;

        [Header("방 연결 (처음 값, 바꾸면 PlayerPrefs에 남는다)")]
        [SerializeField] string appServerUrl = "http://127.0.0.1:8080";
        [SerializeField] string room = "touching-dev";

        const string KeyServer = "Touching.App.Lesson.Server";
        const string KeyName = "Touching.App.Lesson.Name";
        const string KeyTeacher = "Touching.App.Lesson.Teacher";
        const string KeyDance = "Touching.App.Lesson.Dance";
        const string KeyCamera = "Touching.App.Lesson.Camera";
        const string KeyMic = "Touching.App.Lesson.Mic";
        const string KeyCode6 = "Touching.App.Lesson.RoomCode";
        const string KeyDisplay = "Touching.App.Lesson.DisplayName";
        const string KeyMirror = "Touching.App.Lesson.Mirror";
        bool _mirror;
        Button _mirrorBtn;

        // 세션 채팅
        const int ChatLinesMax = 100;
        VisualElement _chatCard;
        ScrollView _chatList;
        TextField _chatText;
        Label _chatLast, _chatPill, _chatState, _chatHint;
        Button _chatSend;
        bool _onChat, _wasInRoom, _typing, _sendPending;   // _onChat = 세션 채팅 화면이 보이는 중
        Label _roomState;      // 제목 줄: 지금 연결 상태 (글자만)
        Button _roomToggle;    // 제목 줄: 방 연결 칸 열고 닫기
        int _chatUnread;

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        [Serializable] class TokenRequest { public string room; public string identity; }
        [Serializable] class TokenResponse { public string serverUrl; public string token; }

        VisualElement _root, _stageRender, _charRender, _active, _peerVideo, _myVideo, _legendMe, _lesson, _body, _joinCard, _videoCard, _micDots, _silhouette, _branch;
        Label _stageStatus, _message, _peerName, _peerHint, _legendMeText, _legendPeerText, _rolePill, _sizeHint, _branchEyebrow, _branchTitle, _branchDesc, _myLabel;
        Button _viewOverlay, _viewSide, _viewMine, _roleTeacher, _roleStudent, _srcMocap, _srcDance, _join;
        Button _preMic, _preCam, _preRec, _btnMic, _btnCam, _angleFront, _angleSide, _angleTop, _leave;
        bool _videoBig;            // 상대 영상을 크게 (3D와 자리 바꿈, Figma "08 · 영상 확대")
        bool _joinOpen = true;     // 방 연결 칸이 열려 있나 (개발용 칸. 방에 들어가면 스스로 닫는다)
        bool _wasConnected, _recConsent;
        int _angle;                // 0 정면 · 1 옆 · 2 위 (단추 표시용. 드래그로 돌리면 실제 각도와 달라질 수 있다)
        Texture2D _branchStudent, _branchTeacher;
        TextField _server, _name, _roomCode, _displayName;
        VisualElement _joinLogin, _joinDev, _joinDev2;
        Label _joinUser;
        Button _roomCreate;
        string _joinedCode = "";

        // 조작 막대 (#46)
        Button _pbRewind, _pbPause, _pbForward, _pbSlow, _pbLive, _pbClear;
        VisualElement _pbTrack, _pbFill;
        Label _pbTime, _stageFoot;
        Vector2 _downPos;
        bool _downOnStage;
        readonly LessonSignal _signal = new LessonSignal();
        readonly byte[] _signalBuf = new byte[LessonSignalCodec.Size];
        const float StepSec = 5f;
        float _nextBar;
        Button[] _pbAll;
        Toggle _camera, _mic;
        Image _peerImage, _myImage;

        bool _teacher, _dance, _busy;
        LessonStage.View _lessonView = LessonStage.View.Overlay;
        RenderTexture _boundTexture;
        Rect _boundRect;
        float _nextRefresh;

        void OnEnable()
        {
            if (entry == null) entry = GetComponent<EntryScreens>();
            if (stage == null) stage = FindFirstObjectByType<LessonStage>();
            if (link == null) link = GetComponent<LessonLiveKit>();

            _root = GetComponent<UIDocument>().rootVisualElement;
            var lesson = _root.Q("screen-lesson");
            if (lesson == null) { Debug.LogWarning("[레슨 룸] 화면 파일에 screen-lesson 이 없습니다"); enabled = false; return; }

            _stageRender = _root.Q("stage-render");
            _charRender = _root.Q("char-render");
            _lesson = lesson;
            _body = _root.Q("lesson-body");
            _joinCard = _root.Q("join-card");
            _videoCard = _root.Q("video-card");
            _micDots = _root.Q("mic-dots");
            _silhouette = _root.Q("peer-silhouette");
            _branch = _root.Q("branch-card");
            _myLabel = _root.Q<Label>("my-video-label");
            _roomState = _root.Q<Label>("room-state");
            _roomToggle = _root.Q<Button>("room-toggle");
            _rolePill = _root.Q<Label>("role-pill");
            _sizeHint = _root.Q<Label>("video-size-hint");
            _branchEyebrow = _root.Q<Label>("branch-eyebrow");
            _branchTitle = _root.Q<Label>("branch-title");
            _branchDesc = _root.Q<Label>("branch-desc");
            _preMic = _root.Q<Button>("pre-mic");
            _preCam = _root.Q<Button>("pre-cam");
            _preRec = _root.Q<Button>("pre-rec");
            _btnMic = _root.Q<Button>("btn-mic");
            _btnCam = _root.Q<Button>("btn-cam");
            _angleFront = _root.Q<Button>("angle-front");
            _angleSide = _root.Q<Button>("angle-side");
            _angleTop = _root.Q<Button>("angle-top");
            if (_micDots != null && _micDots.childCount == 0)
                for (int i = 0; i < 12; i++) { var d = new VisualElement(); d.AddToClassList("mic-dots__dot"); _micDots.Add(d); }
            // 다음 단계 카드 바탕: 가로로 번지는 색 (USS는 그라데이션을 못 그려서 작은 그림으로)
            _branchStudent = Gradient(new Color32(0xA9, 0xC4, 0x5A, 255), new Color32(0xDD, 0xEB, 0xA5, 255));
            _branchTeacher = Gradient(new Color32(0xF0, 0x6F, 0xB4, 255), new Color32(0xC8, 0x1F, 0x7C, 255));
            _stageStatus = _root.Q<Label>("stage-status");
            _message = _root.Q<Label>("join-message");
            _peerName = _root.Q<Label>("peer-video-name");
            _peerHint = _root.Q<Label>("peer-video-hint");
            _legendMe = _root.Q("legend-me");
            _legendMeText = _root.Q<Label>("legend-me-text");
            _legendPeerText = _root.Q<Label>("legend-peer-text");
            _peerVideo = _root.Q("peer-video");
            _myVideo = _root.Q("my-video");
            _viewOverlay = _root.Q<Button>("view-overlay");
            _viewSide = _root.Q<Button>("view-side");
            _viewMine = _root.Q<Button>("view-mine");
            _roleTeacher = _root.Q<Button>("role-teacher");
            _roleStudent = _root.Q<Button>("role-student");
            _srcMocap = _root.Q<Button>("src-mocap");
            _srcDance = _root.Q<Button>("src-dance");
            _join = _root.Q<Button>("join");
            _server = _root.Q<TextField>("server-url");
            _name = _root.Q<TextField>("my-name");
            _camera = _root.Q<Toggle>("use-camera");
            _mic = _root.Q<Toggle>("use-mic");
            _joinLogin = _root.Q("join-login");
            _joinDev = _root.Q("join-dev");
            _joinDev2 = _root.Q("join-dev-2");
            _joinUser = _root.Q<Label>("join-user");
            _roomCode = _root.Q<TextField>("room-code");
            _displayName = _root.Q<TextField>("display-name");
            _roomCreate = _root.Q<Button>("room-create");
            if (_roomCreate != null) _roomCreate.clicked += OnCreateRoom;
            Hook("join-logout", OnLogout);
            _chatCard = _root.Q("chat-card");
            _chatList = _root.Q<ScrollView>("chat-list");
            _chatText = _root.Q<TextField>("chat-text");
            _chatLast = _root.Q<Label>("chat-last");
            _chatPill = _root.Q<Label>("chat-pill");
            _chatState = _root.Q<Label>("chat-state");
            _chatHint = _root.Q<Label>("chat-hint");
            _chatSend = _root.Q<Button>("chat-send");
            // 레슨 룸의 채팅 카드 → 세션 채팅 화면, 뒤로 · 위 탭 "레슨 룸" → 레슨 룸
            _chatCard?.RegisterCallback<ClickEvent>(_ => entry?.ShowScreen("chat"));
            Hook("chat-back", () => entry?.ShowScreen("lesson"));
            Hook("nav-lesson-from-chat", () => entry?.ShowScreen("lesson"));
            Hook("chat-send", SendChatSoon);
            if (_chatText != null)
            {
                // 안내 글자("#레슨실에 메시지 보내기")는 Unity 글 칸의 placeholder를 쓰지 않고 칸 위에 얹은 회색 글(chat-hint)로 한다.
                // Unity placeholder가 켜진 빈 칸에서 한글 조합을 시작하면 첫 글자(ㅇ)만 들어가고
                // ArgumentOutOfRangeException(startIndex)이 난다 (12/4 확인: "안녕" → "ㅇ" + 빨간 오류)
                _chatText.RegisterValueChangedCallback(_ => RefreshChatHint());
                // 키를 누르는 순간 숨긴다: 한글은 조합 중에는 값이 아직 비어 있어서, 값만 보면 안내 글과 조합 글자가 겹친다
                _chatText.RegisterCallback<KeyDownEvent>(e => { if (e.character != '\0' || e.keyCode == KeyCode.None) SetChatHint(false); }, TrickleDown.TrickleDown);
                // Enter = 보내기, Shift + Enter = 줄 바꿈
                _chatText.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.shiftKey) return;
                    bool enterKey = e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter;
                    bool enterChar = e.character == '\n' || e.character == '\r';
                    if (!enterKey && !enterChar) return;
                    if (enterKey) SendChatSoon();
                    e.StopPropagation();   // 줄 바꿈 글자가 칸에 들어가지 않게
                }, TrickleDown.TrickleDown);
            }
            _mirrorBtn = _root.Q<Button>("mirror");
            if (_mirrorBtn != null) _mirrorBtn.clicked += () => SetMirror(!_mirror);

            // 조작 막대 (#46)
            _pbRewind = _root.Q<Button>("pb-rewind");
            _pbPause = _root.Q<Button>("pb-pause");
            _pbForward = _root.Q<Button>("pb-forward");
            _pbSlow = _root.Q<Button>("pb-slow");
            _pbLive = _root.Q<Button>("pb-live");
            _pbClear = _root.Q<Button>("pb-clear");
            _pbTrack = _root.Q("pb-track");
            _pbFill = _root.Q("pb-fill");
            _pbTime = _root.Q<Label>("pb-time");
            _stageFoot = _root.Q<Label>("stage-foot");
            Hook("pb-rewind", () => { if (CanControl) stage.Rewind(StepSec); });
            Hook("pb-forward", () => { if (CanControl) stage.Forward(StepSec); });
            Hook("pb-pause", () => { if (!CanControl) return; if (!stage.IsLive && stage.IsPaused) stage.Play(1f); else stage.Pause(); });
            Hook("pb-slow", () => { if (!CanControl) return; stage.Play(stage.PlaySpeed < 0.99f ? 1f : 0.5f); });
            Hook("pb-live", () => { if (CanControl) stage.GoLive(); });
            Hook("pb-clear", () => { if (CanControl) stage.ClearPoint(); });
            // 막대를 누른 자리로 이동 (왼쪽 끝 = 가장 오래된 기록, 오른쪽 끝 = 실시간)
            _pbTrack?.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!CanControl || _pbTrack.layout.width <= 0f) return;
                float f = Mathf.Clamp01(e.localPosition.x / _pbTrack.layout.width);
                if (f > 0.98f) stage.GoLive();
                else stage.SeekBehind((1f - f) * stage.HistorySeconds);
            });
            // 3D 칸 클릭 = 관절 가리키기. 드래그(돌려 보기)와 구분: 누른 자리에서 거의 안 움직이고 뗐을 때만
            _stageRender.RegisterCallback<PointerDownEvent>(e => { _downPos = e.position; _downOnStage = true; _chatText?.Blur(); });   // 3D를 누르면 채팅 칸에서 나온다
            _stageRender.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!_downOnStage) return;
                _downOnStage = false;
                if ((((Vector2)e.position) - _downPos).sqrMagnitude > 36f) return;   // 6픽셀 넘게 움직였으면 돌려 보기
                PickAt(e.position);
            });
            AppServerClient.Changed += RefreshMode;

            // 영상은 Image 칸에 그린다 (웹캠 · LiveKit 영상은 RenderTexture가 아니라서 배경 그림으로 못 넣는다)
            _peerImage = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _peerImage.style.position = Position.Absolute;
            _peerImage.style.left = 0; _peerImage.style.top = 0; _peerImage.style.right = 0; _peerImage.style.bottom = 0;
            // 맨 아래에 깐다. 맨 위에 얹으면(Add) 같은 칸 안의 내 영상(작은 창)과 마이크 · 녹화 · 영상 단추를 덮어 버린다
            // (11/23 Windows 빌드 시험: 상대 영상만 보이고 내 영상과 단추가 안 보이던 원인)
            _peerVideo.Insert(0, _peerImage);
            _myImage = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _myImage.style.position = Position.Absolute;
            _myImage.style.left = 0; _myImage.style.top = 0; _myImage.style.right = 0; _myImage.style.bottom = 0;
            _myVideo.Add(_myImage);

            _viewOverlay.clicked += () => SetLessonView(LessonStage.View.Overlay);
            _viewSide.clicked += () => SetLessonView(LessonStage.View.SideBySide);
            _viewMine.clicked += () => SetLessonView(LessonStage.View.MineOnly);
            // 정면 · 옆 · 위 (Figma 08): B의 OrbitView를 처음 각도로 돌린 뒤 그만큼 더 돌린다
            Hook("angle-front", () => SetAngle(0));
            Hook("angle-side", () => SetAngle(1));
            Hook("angle-top", () => SetAngle(2));
            // 상대 영상을 누르면 크게 / 다시 누르면 작게. 단추(마이크 등)를 누른 것은 빼고
            _videoCard?.RegisterCallback<ClickEvent>(e => { if (!(e.target is Button)) SetVideoBig(!_videoBig); });
            // 제목 줄 끝의 상태 칩 = 방 연결 칸 열고 닫기
            if (_roomToggle != null) _roomToggle.clicked += () => SetJoinOpen(!_joinOpen);
            // 방에 들어가면 방 연결 칸이 닫혀 "나가기"가 안 보인다 → 제목 줄에 나가기 단추를 따로 둔다 (방 안에서만 보임)
            _leave = _root.Q<Button>("leave");
            if (_leave != null) _leave.clicked += () => { if (link != null && link.IsInRoom) { link.Leave(); _message.text = "방에서 나왔어요"; } };
            // 마이크 · 영상 스위치(미리보기 화면)와 둥근 단추(레슨 룸)는 방 연결 칸의 체크와 같은 값이다
            Hook("pre-mic", () => _mic.value = !_mic.value);
            Hook("btn-mic", () => _mic.value = !_mic.value);
            Hook("pre-cam", () => _camera.value = !_camera.value);
            Hook("btn-cam", () => _camera.value = !_camera.value);
            Hook("pre-rec", () => { _recConsent = !_recConsent; RefreshButtons(); });   // 녹화 기능이 아직 없어 화면에만 남는다
            _mic.RegisterValueChangedCallback(_ => RefreshButtons());
            _camera.RegisterValueChangedCallback(_ => RefreshButtons());
            _roleTeacher.clicked += () => SetRole(true);
            _roleStudent.clicked += () => SetRole(false);
            _srcMocap.clicked += () => SetSource(false);
            _srcDance.clicked += () => SetSource(true);
            _join.clicked += OnJoinClicked;

            // 칸 크기가 정해지거나 바뀌면 무대 그림 크기 · 조작 영역을 다시 맞춘다
            _stageRender.RegisterCallback<GeometryChangedEvent>(_ => Bind());
            _charRender?.RegisterCallback<GeometryChangedEvent>(_ => Bind());
            if (entry != null) entry.ScreenShown += OnScreenShown;

            LoadPrefs();
        }

        void OnDisable()
        {
            if (_branchStudent != null) { Destroy(_branchStudent); _branchStudent = null; }
            if (_branchTeacher != null) { Destroy(_branchTeacher); _branchTeacher = null; }
            if (entry != null) entry.ScreenShown -= OnScreenShown;
            AppServerClient.Changed -= RefreshMode;
            SavePrefs();
        }

        void Start()
        {
            if (stage == null) { Debug.LogWarning("[레슨 룸] 3D 무대(LessonStage)가 장면에 없습니다 — 메뉴 Touching > 개발 (C) > Desktop 씬에 로그인 · 입장 준비 · 레슨 룸 만들기"); return; }
            if (link != null)
            {
                if (link.myAvatar == null) link.myAvatar = stage.myAvatar;
                if (link.peerAvatar == null) link.peerAvatar = stage.peerAvatar;
            }
            stage.SetRole(_teacher);
            SetSource(_dance);
            OnScreenShown(entry != null ? entry.Current : "lesson");
            RefreshMode();
            RefreshButtons();
            SetMirror(PlayerPrefs.GetInt(KeyMirror, 0) == 1);
        }

        // 거울 모드: 나와 상대 캐릭터를 같이 뒤집는다 (겹쳐 볼 때 둘이 같은 쪽을 쓰게). 가리킨 관절 번호는 자료 기준이라 그대로 맞는다
        void SetMirror(bool on)
        {
            _mirror = on;
            if (stage != null)
            {
                if (stage.myAvatar != null) stage.myAvatar.mirror = on;
                if (stage.peerAvatar != null) stage.peerAvatar.mirror = on;
            }
            _mirrorBtn?.EnableInClassList("seg__item--on", on);
            PlayerPrefs.SetInt(KeyMirror, on ? 1 : 0);
        }

        // ───────── 세션 채팅 (화면 ④, Figma "10 Session chat") ─────────
        // 한글 입력(IME) 때문에 바로 보내지 않는다 (12/3 Console 빨간 오류 ArgumentOutOfRangeException · 같은 글이 두 번 가던 것).
        // Enter를 누를 때 마지막 글자가 아직 "조합 중"이면, 그 상태에서 칸을 비우면 Unity 글 칸이 없는 자리에 글자를 넣으려다 오류를 내고,
        // 조합 중이던 글자가 뒤늦게 다시 들어가 한 번 더 보내진다.
        // → 먼저 칸에서 커서를 빼서(Blur) 조합을 끝내고, 잠깐 뒤에 보내고 비운 다음 커서를 다시 넣는다.
        void SendChatSoon()
        {
            if (_chatText == null || _sendPending) return;
            _sendPending = true;
            _chatText.Blur();
            _chatText.schedule.Execute(() => { _sendPending = false; SendChat(); }).ExecuteLater(60);
        }

        void SendChat()
        {
            if (_chatText == null || link == null) return;
            string text = _chatText.value.Trim();
            if (text.Length == 0 || !link.IsConnected) { RefocusChat(); return; }   // 방 밖에서는 채팅 화면에 올 수 없다 (카드가 숨겨짐)
            if (!link.SendChat(text)) { AddChatInfo("보내지 못했어요. 다시 해 주세요"); RefocusChat(); return; }
            AddChatMessage(link.MyName + " (나)", text, true, _teacher);
            _chatText.SetValueWithoutNotify("");
            RefreshChatHint();   // 값 바뀜 알림 없이 비웠으니 직접
            RefocusChat();
        }

        void RefreshChatHint() => SetChatHint(_chatText != null && string.IsNullOrEmpty(_chatText.value));

        void SetChatHint(bool show)
        {
            if (_chatHint != null) _chatHint.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // 빈 칸에 커서를 다시 넣는다 (커서는 맨 앞). 보내기에 실패해도 커서는 돌려놓는다
        void RefocusChat()
        {
            _chatText.Focus();
            _chatText.schedule.Execute(() => _chatText.SelectRange(_chatText.value.Length, _chatText.value.Length));
        }

        // 채팅 칸에 글을 쓰는 동안은 3D 무대의 키보드 단축키(R = 처음 각도, ↑↓ = 확대, Space · ← → = 영상 춤, F8 = 녹화)를 끈다
        void GuardKeys()
        {
            if (stage == null) return;
            var focused = _chatText?.panel?.focusController?.focusedElement as VisualElement;
            bool typing = focused != null && (focused == _chatText || _chatText.Contains(focused));
            if (typing == _typing) return;
            _typing = typing;
            if (stage.Orbit != null) stage.Orbit.inputEnabled = !typing && _active != null;
            if (stage.Dance != null) stage.Dance.keys = !typing;
            stage.devKeys = !typing;
        }

        // 받은 채팅을 가져와 말풍선으로 붙인다 (매 프레임). 채팅 화면이 아닐 때 온 글은 레슨 룸 카드에 "새 글 N"
        void PollChat()
        {
            if (link == null) return;
            bool inRoom = link.IsInRoom;
            if (inRoom && !_wasInRoom) { _chatList?.Clear(); _chatUnread = 0; if (_chatLast != null) _chatLast.text = ""; RefreshChatCard(); }   // 새 방 = 새 대화
            _wasInRoom = inRoom;
            while (link.TryTakeChat(out var name, out var text))
            {
                AddChatMessage(name, text, false, !_teacher);   // 상대 역할 = 내 반대
                if (!_onChat) _chatUnread++;
            }
        }

        // 말풍선 카드 하나: 이름(강사 핑크 · 수강생 라임) · 글 · 시각
        void AddChatMessage(string name, string text, bool me, bool teacher)
        {
            if (_chatList == null) return;
            var card = new VisualElement();
            card.AddToClassList("schat-msg");
            if (me) card.AddToClassList("schat-msg--me");
            var who = new Label(name);
            who.AddToClassList("schat-msg__name");
            if (teacher) who.AddToClassList("schat-msg__name--teacher");
            var body = new Label(text);
            body.AddToClassList("schat-msg__text");
            body.selection.isSelectable = true;
            var time = new Label(DateTime.Now.ToString("HH:mm"));
            time.AddToClassList("schat-msg__time");
            card.Add(who); card.Add(body); card.Add(time);
            AppendChat(card);
            if (_chatLast != null) _chatLast.text = $"{name}: {text}";
        }

        void AddChatInfo(string text)
        {
            var line = new Label(text);
            line.AddToClassList("schat-info");
            AppendChat(line);
        }

        void AppendChat(VisualElement item)
        {
            if (_chatList == null) return;
            _chatList.Add(item);
            while (_chatList.contentContainer.childCount > ChatLinesMax) _chatList.contentContainer.RemoveAt(0);
            ScrollChatToEnd();
            RefreshChatCard();
        }

        // 줄을 붙인 직후에는 높이가 아직 안 정해져서, 다음 그리기 때 맨 아래로 내린다
        void ScrollChatToEnd()
        {
            if (_chatList == null) return;
            _chatList.schedule.Execute(() =>
            {
                var c = _chatList.contentContainer;
                if (c.childCount > 0) _chatList.ScrollTo(c[c.childCount - 1]);
            });
        }

        void RefreshChatCard()
        {
            bool connected = link != null && link.IsConnected;
            // 채팅은 방에 들어갔을 때만. 채팅 화면에 있다가 방에서 나오거나 끊기면 레슨 룸으로 돌아간다
            _chatCard?.EnableInClassList("chat-card--hidden", !connected);
            if (!connected && _onChat) { entry?.ShowScreen("lesson"); return; }
            if (_chatPill != null) _chatPill.text = _chatUnread > 0 ? $"새 글 {_chatUnread}" : "연결됨";
            if (_chatLast != null && _chatLast.text.Length == 0) _chatLast.text = "아직 대화가 없어요 · 눌러서 열기";
            if (_chatState != null && link != null)
                _chatState.text = !connected ? "" : link.PeerCount == 0 ? "상대가 아직 방에 없어요. 들어오면 글이 전해져요" : $"{link.PeerName}님과 대화 중";
        }

        /// <summary>내가 멈춤 · 가리키기를 할 수 있나: 방 밖이면 누구나, 방 안이면 강사만 (수강생은 강사 신호를 따라간다)</summary>
        bool CanControl => stage != null && (_teacher || link == null || !link.IsConnected);

        // 패널 좌표(왼쪽 위 0,0) → 화면 픽셀(왼쪽 아래 0,0) → 가장 가까운 관절
        void PickAt(Vector2 panelPos)
        {
            if (!CanControl || _stageRender.panel == null) return;
            var screen = _stageRender.panel.visualTree.layout;
            if (screen.width <= 0f || screen.height <= 0f) return;
            var px = new Vector2(panelPos.x / screen.width * Screen.width, (1f - panelPos.y / screen.height) * Screen.height);
            if (stage.PickJoint(px, out bool onPeer, out int joint)) stage.Point(onPeer, joint);
            else stage.ClearPoint();
        }

        // 레슨 신호 (결정 0020): 강사는 바뀔 때 + 0.5초마다 보내고, 수강생은 받은 것으로 화면을 맞춘다
        void SyncSignal()
        {
            if (stage == null || link == null || !link.IsConnected) return;
            if (_teacher)
            {
                if (stage.PollSignal(_signal)) { LessonSignalCodec.Encode(_signal, _signalBuf); link.SendLesson(_signalBuf); }
            }
            else if (link.TryTakeLesson(_signalBuf) && LessonSignalCodec.TryDecode(_signalBuf, _signalBuf.Length, _signal))
                stage.ApplySignal(_signal);
        }

        void RefreshPlayBar()
        {
            if (stage == null || _pbPause == null) return;
            bool live = stage.IsLive, paused = !live && stage.IsPaused, slow = stage.PlaySpeed < 0.99f;
            bool can = CanControl;
            _pbPause.text = paused ? "재생" : "멈춤";
            _pbSlow.EnableInClassList("pb-btn--on", slow);
            _pbLive.EnableInClassList("pb-live--on", live);
            _pbAll ??= new[] { _pbRewind, _pbPause, _pbForward, _pbSlow, _pbLive, _pbClear };
            foreach (var b in _pbAll) b?.SetEnabled(can);
            _pbForward?.SetEnabled(can && !live);
            _pbClear?.SetEnabled(can && stage.IsPointing);
            float hist = stage.HistorySeconds;
            if (_pbFill != null) _pbFill.style.width = Length.Percent(live || hist <= 0f ? 100f : Mathf.Clamp01(1f - stage.Behind / hist) * 100f);
            if (_pbTime != null)
                _pbTime.text = live ? (slow ? "실시간 · 느리게" : "실시간")
                    : $"{stage.Behind:0.0}초 전 · {(paused ? "멈춤" : slow ? "느리게" : "재생")}";
            if (_stageFoot != null)
                _stageFoot.text = can ? "드래그 = 돌리기 · 클릭 = 관절 가리키기 · 휠 = 확대 · 더블 클릭 = 처음 각도"
                    : "강사가 멈춤 · 되감기 · 가리키기를 하면 내 화면도 같이 움직여요 · 드래그 = 돌리기";
        }

        // 로그인했으면 방 코드 · 이름 칸, 아니면 개발용 칸 (역할 · 영문 이름 · 서버 주소)
        void RefreshMode()
        {
            bool login = AppServerClient.LoggedIn;
            _joinLogin?.EnableInClassList("join-section--hidden", !login);
            _joinDev?.EnableInClassList("join-section--hidden", login);
            _joinDev2?.EnableInClassList("join-section--hidden", login);
            if (_joinUser != null) _joinUser.text = login ? $"로그인: {AppServerClient.Username}" : "";
            // 서버 주소는 로그인 화면과 같은 값 (로그인 화면에서 바꿨을 수 있다)
            if (_server != null && !(link != null && link.IsInRoom)) _server.SetValueWithoutNotify(AppServerClient.ServerUrl);
        }

        void OnLogout()
        {
            if (link != null && link.IsInRoom) link.Leave();
            StartCoroutine(AppServerClient.Logout(_ => entry?.ShowScreen("login")));
        }

        // 강사: 방 만들기 → 서버가 6자리 코드를 정해 준다 → 수강생에게 알려 준다
        void OnCreateRoom()
        {
            if (_busy) return;
            _busy = true;
            _message.text = "방 만드는 중…";
            StartCoroutine(AppServerClient.CreateRoom(r =>
            {
                _busy = false;
                if (!r.Ok) { _message.text = r.Error; if (!AppServerClient.LoggedIn) entry?.ShowScreen("login"); return; }
                _roomCode.value = r.Data.code;
                _message.text = $"방 코드 {r.Data.code} — 수강생에게 알려 주고 '방에 들어가기'를 누르세요";
                SavePrefs();
            }));
        }

        /// <summary>내가 멈춤 · 가리키기를 할 수 있나: 방 밖이면 누구나, 방 안이면 강사만 (수강생은 강사 신호를 따라간다)</summary>
        bool CanControl => stage != null && (_teacher || link == null || !link.IsConnected);

        // 패널 좌표(왼쪽 위 0,0) → 화면 픽셀(왼쪽 아래 0,0) → 가장 가까운 관절
        void PickAt(Vector2 panelPos)
        {
            if (!CanControl || _stageRender.panel == null) return;
            var screen = _stageRender.panel.visualTree.layout;
            if (screen.width <= 0f || screen.height <= 0f) return;
            var px = new Vector2(panelPos.x / screen.width * Screen.width, (1f - panelPos.y / screen.height) * Screen.height);
            if (stage.PickJoint(px, out bool onPeer, out int joint)) stage.Point(onPeer, joint);
            else stage.ClearPoint();
        }

        // 레슨 신호 (결정 0020): 강사는 바뀔 때 + 0.5초마다 보내고, 수강생은 받은 것으로 화면을 맞춘다
        void SyncSignal()
        {
            if (stage == null || link == null || !link.IsConnected) return;
            if (_teacher)
            {
                if (stage.PollSignal(_signal)) { LessonSignalCodec.Encode(_signal, _signalBuf); link.SendLesson(_signalBuf); }
            }
            else if (link.TryTakeLesson(_signalBuf) && LessonSignalCodec.TryDecode(_signalBuf, _signalBuf.Length, _signal))
                stage.ApplySignal(_signal);
        }

        void RefreshPlayBar()
        {
            if (stage == null || _pbPause == null) return;
            bool live = stage.IsLive, paused = !live && stage.IsPaused, slow = stage.PlaySpeed < 0.99f;
            bool can = CanControl;
            _pbPause.text = paused ? "재생" : "멈춤";
            _pbSlow.EnableInClassList("pb-btn--on", slow);
            _pbLive.EnableInClassList("pb-live--on", live);
            _pbAll ??= new[] { _pbRewind, _pbPause, _pbForward, _pbSlow, _pbLive, _pbClear };
            foreach (var b in _pbAll) b?.SetEnabled(can);
            _pbForward?.SetEnabled(can && !live);
            _pbClear?.SetEnabled(can && stage.IsPointing);
            float hist = stage.HistorySeconds;
            if (_pbFill != null) _pbFill.style.width = Length.Percent(live || hist <= 0f ? 100f : Mathf.Clamp01(1f - stage.Behind / hist) * 100f);
            if (_pbTime != null)
                _pbTime.text = live ? (slow ? "실시간 · 느리게" : "실시간")
                    : $"{stage.Behind:0.0}초 전 · {(paused ? "멈춤" : slow ? "느리게" : "재생")}";
            if (_stageFoot != null)
                _stageFoot.text = can ? "드래그 = 돌리기 · 클릭 = 관절 가리키기 · 휠 = 확대 · 더블 클릭 = 처음 각도"
                    : "강사가 멈춤 · 되감기 · 가리키기를 하면 내 화면도 같이 움직여요 · 드래그 = 돌리기";
        }

        // 로그인했으면 방 코드 · 이름 칸, 아니면 개발용 칸 (역할 · 영문 이름 · 서버 주소)
        void RefreshMode()
        {
            bool login = AppServerClient.LoggedIn;
            _joinLogin?.EnableInClassList("join-section--hidden", !login);
            _joinDev?.EnableInClassList("join-section--hidden", login);
            _joinDev2?.EnableInClassList("join-section--hidden", login);
            if (_joinUser != null) _joinUser.text = login ? $"로그인: {AppServerClient.Username}" : "";
            // 서버 주소는 로그인 화면과 같은 값 (로그인 화면에서 바꿨을 수 있다)
            if (_server != null && !(link != null && link.IsInRoom)) _server.SetValueWithoutNotify(AppServerClient.ServerUrl);
        }

        void OnLogout()
        {
            if (link != null && link.IsInRoom) link.Leave();
            StartCoroutine(AppServerClient.Logout(_ => entry?.ShowScreen("login")));
        }

        // 강사: 방 만들기 → 서버가 6자리 코드를 정해 준다 → 수강생에게 알려 준다
        void OnCreateRoom()
        {
            if (_busy) return;
            _busy = true;
            _message.text = "방 만드는 중…";
            StartCoroutine(AppServerClient.CreateRoom(r =>
            {
                _busy = false;
                if (!r.Ok) { _message.text = r.Error; if (!AppServerClient.LoggedIn) entry?.ShowScreen("login"); return; }
                _roomCode.value = r.Data.code;
                _message.text = $"방 코드 {r.Data.code} — 수강생에게 알려 주고 '방에 들어가기'를 누르세요";
                SavePrefs();
            }));
        }

        // ───────────────────────── 화면 · 무대 그림 ─────────────────────────

        void OnScreenShown(string screen)
        {
            _onChat = screen == "chat";
            if (_onChat)
            {
                _chatUnread = 0;
                RefreshChatCard();
                ScrollChatToEnd();
                _chatText?.schedule.Execute(() => _chatText.Focus());   // 화면이 보인 다음 틀에 글 쓰는 칸으로
            }
            if (stage == null) return;
            _active = screen == "lesson" ? _stageRender : screen == "preview" ? _charRender : null;
            stage.SetView(screen == "lesson" ? _lessonView : LessonStage.View.MineOnly);
            Bind();
        }

        /// <summary>지금 보이는 칸에 무대 그림을 넣고, 그 칸 안의 드래그 · 휠만 받게 한다</summary>
        void Bind()
        {
            if (stage == null) return;
            if (stage.Orbit != null) stage.Orbit.inputEnabled = _active != null && !_typing;
            if (_active == null || _active.panel == null) return;

            var wb = _active.worldBound;
            var screen = _active.panel.visualTree.layout;   // 화면 전체 (패널 좌표)
            if (!(wb.width >= 2f) || !(wb.height >= 2f) || !(screen.width >= 1f) || !(screen.height >= 1f)) return;   // 아직 배치 전(0 · NaN)

            // 패널 좌표 → 화면 비율 0~1 (왼쪽 아래가 0,0) · 실제 픽셀
            var rect = new Rect(wb.x / screen.width, 1f - wb.yMax / screen.height, wb.width / screen.width, wb.height / screen.height);
            stage.Resize(Mathf.RoundToInt(rect.width * Screen.width), Mathf.RoundToInt(rect.height * Screen.height));
            stage.SetViewport(rect);
            _boundRect = rect;

            if (_boundTexture != stage.Texture || _active.style.backgroundImage.value.renderTexture != stage.Texture)
            {
                _boundTexture = stage.Texture;
                var bg = new StyleBackground(Background.FromRenderTexture(_boundTexture));
                _active.style.backgroundImage = bg;
            }
            // 안 보이는 칸은 그림을 비운다 (같은 그림을 두 칸에 넣지 않는다)
            var other = _active == _stageRender ? _charRender : _stageRender;
            if (other != null) other.style.backgroundImage = StyleKeyword.None;
        }

        void Hook(string name, Action onClick)
        {
            var b = _root.Q<Button>(name);
            if (b != null) b.clicked += onClick;
        }

        static Texture2D Gradient(Color32 left, Color32 right)
        {
            const int n = 64;
            var tex = new Texture2D(n, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[n];
            for (int i = 0; i < n; i++) px[i] = Color32.Lerp(left, right, i / (float)(n - 1));
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        void SetAngle(int which)
        {
            _angle = which;
            var orbit = stage != null ? stage.Orbit : null;
            if (orbit != null)
            {
                orbit.ResetView();
                if (which == 1 && orbit.rotateSpeed > 0f) orbit.Rotate(90f / orbit.rotateSpeed, 0f);
                if (which == 2) orbit.Rotate(0f, -10000f);   // 위에서 내려다보기: 올릴 수 있는 끝까지 (OrbitView가 maxPitch에서 멈춘다)
            }
            RefreshButtons();
        }

        void SetVideoBig(bool big)
        {
            _videoBig = big;
            _body?.EnableInClassList("lesson-body--video", big);
            if (_sizeHint != null) _sizeHint.text = big ? "눌러서 작게" : "눌러서 크게";
            // 칸 크기가 바뀌면 GeometryChangedEvent → Bind()가 3D 그림 크기를 다시 맞춘다
        }

        void SetJoinOpen(bool open)
        {
            _joinOpen = open;
            if (_roomToggle != null) _roomToggle.text = open ? "방 연결 닫기" : "방 연결 열기";
            _joinCard?.EnableInClassList("join-card--hidden", !open);
        }

        static void Switch(Button sw, bool on)
        {
            if (sw == null) return;
            sw.EnableInClassList("sw--off", !on);
            var text = sw.Q<Label>();
            if (text != null) text.text = on ? "On" : "Off";
        }

        void SetLessonView(LessonStage.View v)
        {
            _lessonView = v;
            if (stage != null && _active == _stageRender) stage.SetView(v);
            RefreshButtons();
        }

        void SetRole(bool teacher)
        {
            bool nameIsDefault = _name.value == "" || _name.value == DefaultName(_teacher);
            _teacher = teacher;
            if (nameIsDefault) _name.SetValueWithoutNotify(DefaultName(teacher));
            if (stage != null) stage.SetRole(teacher);
            RefreshButtons();
        }

        static string DefaultName(bool teacher) => teacher ? "instructor" : "student";

        void SetSource(bool dance)
        {
            _dance = dance;
            if (stage != null)
            {
                if (dance) stage.UseDance();
                else stage.UseMocap();
            }
            RefreshButtons();
        }

        void RefreshButtons()
        {
            On(_viewOverlay, _lessonView == LessonStage.View.Overlay);
            On(_viewSide, _lessonView == LessonStage.View.SideBySide);
            On(_viewMine, _lessonView == LessonStage.View.MineOnly);
            On(_roleTeacher, _teacher);
            On(_roleStudent, !_teacher);
            On(_srcMocap, !_dance);
            On(_srcDance, _dance);
            _legendMe.EnableInClassList("legend__dot--teacher", _teacher);
            _legendMe.EnableInClassList("legend__dot--student", !_teacher);
            _legendMeText.text = "나";
            _legendPeerText.text = _teacher ? "수강생" : "강사";

            On(_angleFront, _angle == 0);
            On(_angleSide, _angle == 1);
            On(_angleTop, _angle == 2);
            _lesson?.EnableInClassList("role-teacher", _teacher);
            if (_rolePill != null) _rolePill.text = _teacher ? "강사 · 호스트" : "수강생";
            if (_branchEyebrow != null) _branchEyebrow.text = _teacher ? "Teacher · 호스트" : "Student";
            if (_branchTitle != null) _branchTitle.text = _teacher ? "강사 피드백" : "틀린 곳 보기";
            if (_branchDesc != null) _branchDesc.text = _teacher ? "수강생 검토 → 포인트 마크 → 코멘트 전송" : "교정 지점 → 구간 재시도 → 완료";
            if (_branch != null) _branch.style.backgroundImage = new StyleBackground(_teacher ? _branchTeacher : _branchStudent);
            Switch(_preMic, _mic.value);
            Switch(_preCam, _camera.value);
            Switch(_preRec, _recConsent);
            _btnMic?.EnableInClassList("round--off", !_mic.value);
            _btnCam?.EnableInClassList("round--off", !_camera.value);
            // 마이크 점: 아직 실제 소리 크기를 재지 않는다. 켜면 디자인처럼 7칸, 끄면 0칸
            if (_micDots != null)
                for (int i = 0; i < _micDots.childCount; i++) _micDots[i].EnableInClassList("mic-dots__dot--on", _mic.value && i < 7);
        }

        static void On(Button b, bool on) => b?.EnableInClassList("seg__item--on", on);

        // ───────────────────────── 방 연결 ─────────────────────────

        void OnJoinClicked()
        {
            if (link == null) { _message.text = "LiveKit 연결 부품(LessonLiveKit)이 없어요"; return; }
            if (link.IsInRoom) { link.Leave(); _message.text = "방에서 나왔어요"; return; }
            if (_busy) return;
            link.publishCamera = _camera.value;
            link.publishMicrophone = _mic.value;
            SavePrefs();
            StartCoroutine(AppServerClient.LoggedIn ? JoinWithLogin() : FetchAndJoin());
        }

        // 로그인했을 때: 방 코드 + 화면에 보일 이름 → 앱 서버가 역할 · 입장권을 정해 준다 (#48)
        IEnumerator JoinWithLogin()
        {
            string code = _roomCode.value.Trim();
            string name = _displayName.value.Trim();
            if (code.Length != 6 || !int.TryParse(code, out _)) { _message.text = "방 코드 6자리 숫자를 넣어 주세요 (강사는 '방 만들기')"; yield break; }
            if (name.Length == 0) { _message.text = "화면에 보일 이름을 넣어 주세요"; yield break; }
            _busy = true;
            _message.text = "앱 서버에서 입장권 받는 중…";
            AppServerClient.JoinData data = null;
            yield return AppServerClient.Join(code, name, r => { if (r.Ok) data = r.Data; else _message.text = r.Error; });
            _busy = false;
            if (data == null) { if (!AppServerClient.LoggedIn) entry?.ShowScreen("login"); yield break; }

            bool teacher = data.role == "instructor";
            _teacher = teacher;
            if (stage != null) stage.SetRole(teacher);
            RefreshButtons();
            _joinedCode = data.code;
            _message.text = $"방 {data.code}에 {(teacher ? "강사" : "수강생")}로 들어가는 중…";
            link.Join(data.serverUrl, data.token);
        }

        // 앱 서버(개발용 #34) → LiveKit 주소 + 입장권 → 방에 들어가기
        IEnumerator FetchAndJoin()
        {
            _busy = true;
            _message.text = "앱 서버에서 입장권 받는 중…";
            var body = JsonUtility.ToJson(new TokenRequest { room = room.Trim(), identity = _name.value.Trim() });
            var url = _server.value.Trim().TrimEnd('/') + "/api/livekit/token";
            // UnityWebRequest는 프로젝트 설정이 http://를 막아서 C# 기본 HttpClient를 쓴다 (AppServerTokenPanel과 같음)
            var task = Http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted || task.IsCanceled)
            {
                _message.text = "앱 서버에 연결하지 못했어요. 서버가 켜져 있는지, 주소·포트가 맞는지 확인해 주세요";
                _busy = false;
                yield break;
            }
            using var res = task.Result;
            var read = res.Content.ReadAsStringAsync();
            while (!read.IsCompleted) yield return null;
            _busy = false;
            if (!res.IsSuccessStatusCode)
            {
                _message.text = (int)res.StatusCode == 400 ? "이름은 영문 · 숫자 · - · _ 로 1~64자예요" : $"입장권을 받지 못했어요 (HTTP {(int)res.StatusCode})";
                yield break;
            }
            var data = JsonUtility.FromJson<TokenResponse>(read.Result);
            _message.text = $"LiveKit {data.serverUrl} 에 들어가는 중…";
            link.Join(data.serverUrl, data.token);
        }

        // ───────────────────────── 매 프레임 ─────────────────────────

        void Update()
        {
            PollChat();
            GuardKeys();
            SyncSignal();   // 매 프레임 (보낼 때는 LessonStage가 바뀔 때 + 0.5초마다만 true)
            if (Time.unscaledTime >= _nextBar) { _nextBar = Time.unscaledTime + 0.1f; RefreshPlayBar(); }
            if (link != null)
            {
                _peerImage.image = link.RemoteVideo;
                _myImage.image = link.LocalVideo;

                _peerHint.style.display = link.RemoteVideo != null ? DisplayStyle.None : DisplayStyle.Flex;
            }

            // 화면 크기가 바뀌면(창 크기 조절) 다시 맞춘다
            if (_active != null && _active.panel != null)
            {
                var wb = _active.worldBound;
                var s = _active.panel.visualTree.layout;
                if (s.width > 0 && s.height > 0 && wb.width >= 2f && wb.height >= 2f)
                {
                    var r = new Rect(wb.x / s.width, 1f - wb.yMax / s.height, wb.width / s.width, wb.height / s.height);
                    if (r != _boundRect) Bind();
                }
            }

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            if (stage != null) _stageStatus.text = stage.status;
            RefreshChatCard();

            bool inRoom = link != null && link.IsInRoom;
            bool connected = link != null && link.IsConnected;
            _join.text = inRoom ? "나가기" : "방에 들어가기";
            if (_leave != null) _leave.style.display = inRoom ? DisplayStyle.Flex : DisplayStyle.None;
            _join.EnableInClassList("join-button--leave", inRoom);
            _join.SetEnabled(!_busy);
            _server.SetEnabled(!inRoom);
            _name.SetEnabled(!inRoom);
            _roomCode?.SetEnabled(!inRoom);
            _displayName?.SetEnabled(!inRoom);
            _roomCreate?.SetEnabled(!inRoom && !_busy);
            _camera.SetEnabled(!inRoom);
            _mic.SetEnabled(!inRoom);
            // 마이크 · 영상은 방에 들어갈 때 정해진다 (들어간 뒤에 켜고 끄는 기능은 아직 없다) → 방 안에서는 못 누르게
            _preMic?.SetEnabled(!inRoom); _preCam?.SetEnabled(!inRoom);
            _btnMic?.SetEnabled(!inRoom); _btnCam?.SetEnabled(!inRoom);
            // 방에 들어간 순간 방 연결 칸을 닫고, 나오면 다시 연다
            if (connected != _wasConnected) { _wasConnected = connected; SetJoinOpen(!connected); }
            if (_silhouette != null) _silhouette.style.display = link != null && link.RemoteVideo != null ? DisplayStyle.None : DisplayStyle.Flex;
            if (_myLabel != null) _myLabel.style.display = link != null && link.LocalVideo != null ? DisplayStyle.None : DisplayStyle.Flex;

            string state = link == null ? "연결 부품 없음" : !inRoom ? "연결 전" : !connected ? link.Status
                : link.PeerCount == 0 ? $"연결됨 · 상대를 기다리는 중" : $"연결됨 · {link.PeerName}";
            _roomState.text = state;
            foreach (var k in new[] { "chip--waiting", "chip--connected", "chip--lost" })
                _roomState.EnableInClassList(k, k == (connected ? "chip--connected" : inRoom ? "chip--lost" : "chip--waiting"));

            if (connected)
                _message.text = (AppServerClient.LoggedIn && _joinedCode.Length > 0 ? $"방 코드 {_joinedCode}" : $"방 '{link.RoomName}'") + $" · 관절 보냄 {link.PoseSent} · 받음 {link.PoseRecv}" + (link.PoseBad > 0 ? $" · 못 읽음 {link.PoseBad}" : "");
            else if (inRoom && !_busy) _message.text = link.Status;

            _peerName.text = connected && link.PeerCount > 0 ? $"{link.PeerName} · 라이브" : (_teacher ? "수강생" : "강사") + " · 기다리는 중";

        }

        // ───────────────────────── 설정 남기기 ─────────────────────────

        void LoadPrefs()
        {
            _teacher = PlayerPrefs.GetInt(KeyTeacher, 0) == 1;
            _dance = PlayerPrefs.GetInt(KeyDance, 0) == 1;
            _server.SetValueWithoutNotify(PlayerPrefs.GetString(KeyServer, appServerUrl));
            _name.SetValueWithoutNotify(PlayerPrefs.GetString(KeyName, DefaultName(_teacher)));
            _camera.SetValueWithoutNotify(PlayerPrefs.GetInt(KeyCamera, 1) == 1);
            _mic.SetValueWithoutNotify(PlayerPrefs.GetInt(KeyMic, 0) == 1);
            _roomCode?.SetValueWithoutNotify(PlayerPrefs.GetString(KeyCode6, ""));
            _displayName?.SetValueWithoutNotify(PlayerPrefs.GetString(KeyDisplay, ""));
        }

        void SavePrefs()
        {
            if (_server == null) return;
            if (!AppServerClient.LoggedIn) PlayerPrefs.SetString(KeyServer, _server.value.Trim());   // 로그인했으면 로그인 화면의 주소를 쓴다
            PlayerPrefs.SetString(KeyName, _name.value.Trim());
            PlayerPrefs.SetInt(KeyTeacher, _teacher ? 1 : 0);
            PlayerPrefs.SetInt(KeyDance, _dance ? 1 : 0);
            PlayerPrefs.SetInt(KeyCamera, _camera.value ? 1 : 0);
            PlayerPrefs.SetInt(KeyMic, _mic.value ? 1 : 0);
            if (_roomCode != null) PlayerPrefs.SetString(KeyCode6, _roomCode.value.Trim());
            if (_displayName != null) PlayerPrefs.SetString(KeyDisplay, _displayName.value.Trim());
            PlayerPrefs.Save();
        }
    }
}
