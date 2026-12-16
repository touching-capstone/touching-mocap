// 입장 미리보기 · 라이브 레슨 · 구간 재생 · 구간 기록 (12/10 다시 짬, 기준 = Figma "시나리오 버전 ui" 데스크톱 · 수강생)
// 모양은 Entry/EntryScreens.uxml + Theme/WeivTheme.uss
//
// 입장 미리보기: 내 3D(B의 LessonStage, 내 동작만) · 내 카메라 → "레슨룸 입장"
//          = 앱 서버 /api/rooms/{초대 코드}/join → 역할(방을 만든 계정 = 강사) + LiveKit 입장권 → LessonLiveKit.Join → 라이브 레슨
// 라이브 레슨 (결정 0020 · 0023)
//   - 큰 칸 = 상대 영상, 오른쪽 위 = 3D(나 + 상대), 그 아래 = 내 영상. ⇅ = 영상과 3D 자리 바꾸기
//   - 아래 손잡이 → 통화 메뉴: 마이크 · 카메라 · 음악 · 채팅 · 설정(보는 방향 · 거울 · 다른 곳 표시 · 동작 기록 · 내 동작)
//   - 왼쪽 위 체크포인트 숫자 → 구간 기록(안무 파트 목록) → 고르면 구간 재생
// 구간 재생: 강사가 남긴 구간을 되풀이. 나란히 / 겹쳐 보기 / 내 동작만 · ‹ −2초 ▶ +2초 › · 구간 반복 · 시도별 교정 횟수(자주 틀린 곳)
//     강사가 조작하면 레슨 신호로 수강생 화면도 같이 움직인다 (수강생은 방 안에서 따라가기만). 강사가 재생하면 수강생 화면도 저절로 구간 재생이 된다
//   - 3D 칸 클릭 = 관절 가리키기 (강사, 상대 화면에도). 멈춘 채 관절 끌기 = 핀
//   - 채팅: 방 안의 두 사람만, 저장하지 않는다
//   - 수업 기록(동작 기록 켰을 때): 방에 들어가면 LessonRecord.Begin, 나가면 End. 로그인했으면 LessonSync로 앱 서버에도
// 강사 화면은 아직 디자인 전 → 수강생 화면에 임시 단추(체크포인트 시작 · 따라 추기 · 라이브로)만 얹었다
// 단축키 (글 칸 밖에서): Space = 멈춤/재생 (라이브의 강사는 체크포인트 시작/정지) · ← → 2초 · L 라이브 · T 구간 재생 · F/S/B 정면·옆·뒤 · M 거울 · V 마이크 · F10 혼자 연습 · F11 다음 곡

using System;
using System.Collections;
using System.Collections.Generic;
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
        [Header("예전 값 (씬 호환용, 쓰지 않음)")]
        [SerializeField] string appServerUrl = "";
        [SerializeField] string room = "";

        const string KeyDance = "Touching.App.Lesson.Dance";
        const string KeyCamera = "Touching.App.Lesson.Camera";
        const string KeyMic = "Touching.App.Lesson.Mic";
        const string KeyCode6 = "Touching.App.Lesson.RoomCode";
        const string KeyDisplay = "Touching.App.Lesson.DisplayName";
        const string KeyMirror = "Touching.App.Lesson.Mirror";
        const string KeyTeacher = "Touching.App.Lesson.Teacher";
        const string KeyRec = "Touching.App.Lesson.Record";
        const string KeyServerSave = "Touching.App.Lesson.ServerSave";
        const float StepSec = 2f;
        const int ChatLinesMax = 100;

        VisualElement _root, _lesson, _body, _stageRender, _charRender, _active, _peerVideo, _myVideo, _legendMe, _liveCtl, _takeCtl;
        VisualElement _tkTrack, _tkRange, _tkHead, _tkPins, _chatCard, _silhouette;
        Label _message, _enterText, _codeHint, _roomChip, _peerChip, _clock, _stageTitle, _stageStatus, _stageBadge, _stageHint, _stageFoot;
        Label _legendPeerText, _markNote, _tkTime, _takeCount, _peerName, _peerOff, _myLabel, _myMicTag, _peerMicTag, _setUser, _setRole;
        Label _chatState, _chatHint;
        Button _enter, _roomCreate, _preMic, _preCam, _preRec, _setRec, _setServer, _setLock, _modeLive, _modeTake, _markBtn, _diffBtn, _pbClear;
        Button _tkPlay, _tkSlow, _tkUnpin, _btnMic, _btnCam, _vbig, _mirrorBtn, _viewOverlay, _viewSide, _viewMine, _srcMocap, _srcDance;
        Button _angleFront, _angleSide, _angleTop;
        TextField _roomCode, _displayName, _chatText;
        ScrollView _takeList, _chatList;
        Image _peerImage, _myImage;

        bool _teacher, _dance, _busy, _mirror, _mic, _cam = true, _rec = true, _serverSave = true, _lock = true;
        bool _chatBig, _swap, _barOpen, _settingsOpen, _musicOpen;
        int _main, _savedNumber;
        Button _viewPeer;
        Button _cpOpen, _recBtn, _makeGen, _makeGo;
        Label _recText, _recChip, _recTime, _countNum, _savedName, _makeHint;
        VisualElement _recPill, _countRing, _cpPop, _savedCard, _recDot, _legendPeerDot, _legendDiffDot, _legendDiff;
        ScrollView _cpList;
        readonly Label[] _makeBoxes = new Label[6];
        string _madeCode = "", _cpKey = "";
        bool _cpPopOpen, _leaving;
        float _nextInfo;
        ScrollView _reviewParts, _reviewList;
        string _reviewKey = "";
        VisualElement _stageTile, _callBar, _menuHandle, _settingsCard, _musicCard, _tkPlayIcon, _mySilhouette;
        Label _cpText, _attemptTitle, _attemptLine, _myName, _musicName;
        Button _tkLoop, _musicMute;
        Button _chatBigBtn;
        bool _videoBig, _diffLive, _typing, _sendPending, _wasConnected, _wasInRoom;
        int _angle, _attemptsSeen;
        string _joinedCode = "";
        float _joinedAt, _nextRefresh, _nextBar;
        LessonStage.View _lessonView = LessonStage.View.Overlay;
        RenderTexture _boundTexture;
        Rect _boundRect;
        Vector2 _downPos;
        bool _downOnStage;
        readonly LessonSignal _signal = new LessonSignal();
        readonly byte[] _signalBuf = new byte[LessonSignalCodec.Size];
        LessonSync _sync;
        readonly HashSet<int> _passed = new HashSet<int>();   // 수강생: 빨간 곳 없이 한 바퀴 돈 체크포인트 (HTML "통과")
        int _lastClean;
        Label _legendMeText;
        string _takesKey = "";

        void OnEnable()
        {
            if (entry == null) entry = GetComponent<EntryScreens>();
            if (stage == null) stage = FindFirstObjectByType<LessonStage>();
            if (link == null) link = GetComponent<LessonLiveKit>();
            _root = GetComponent<UIDocument>().rootVisualElement;
            _lesson = _root.Q("screen-lesson");
            if (_lesson == null) { Debug.LogWarning("[레슨 룸] 화면 파일에 screen-lesson 이 없습니다"); enabled = false; return; }

            // ③ 입장
            _charRender = _root.Q("char-render");
            _roomCode = _root.Q<TextField>("room-code");
            _displayName = _root.Q<TextField>("display-name");
            _message = _root.Q<Label>("join-message");
            _codeHint = _root.Q<Label>("code-hint");
            _enter = _root.Q<Button>("enter-lesson");
            _enterText = _root.Q<Label>("enter-text");
            _roomCreate = _root.Q<Button>("room-create");
            _preMic = _root.Q<Button>("pre-mic");
            _preCam = _root.Q<Button>("pre-cam");
            _preRec = _root.Q<Button>("pre-rec");
            _stageTile = _root.Q("stage-tile");
            _callBar = _root.Q("call-bar");
            _menuHandle = _root.Q("menu-handle");
            _settingsCard = _root.Q("settings-card");
            _musicCard = _root.Q("music-card");
            _tkPlayIcon = _root.Q("tk-play-icon");
            _mySilhouette = _root.Q("my-silhouette");
            _cpText = _root.Q<Label>("cp-text");
            _attemptTitle = _root.Q<Label>("attempt-title");
            _attemptLine = _root.Q<Label>("attempt-line");
            _myName = _root.Q<Label>("my-name");
            _musicName = _root.Q<Label>("music-name");
            _tkLoop = _root.Q<Button>("tk-loop");
            _musicMute = _root.Q<Button>("music-mute");
            Hook("menu-handle", () => SetBar(!_barOpen));
            Hook("cp-badge", OnPartsBadge);
            // 강사: 구간 기록 · 체크포인트 목록 · 저장 완료 · 레슨 룸 만들기
            _cpOpen = _root.Q<Button>("cp-open"); _recBtn = _root.Q<Button>("rec-btn");
            _recText = _root.Q<Label>("rec-text"); _recChip = _root.Q<Label>("rec-chip"); _recTime = _root.Q<Label>("rec-time");
            _recPill = _root.Q("rec-pill"); _recDot = _root.Q("rec-btn-dot");
            _countRing = _root.Q("count-ring"); _countNum = _root.Q<Label>("count-num");
            _cpPop = _root.Q("cp-pop"); _cpList = _root.Q<ScrollView>("cp-list");
            _savedCard = _root.Q("saved-card"); _savedName = _root.Q<Label>("saved-name");
            _legendPeerDot = _root.Q("legend-peer-dot");
            _legendDiffDot = _root.Q("legend-diff-dot"); _legendDiff = _root.Q("legend-diff-text");
            _makeGen = _root.Q<Button>("make-gen"); _makeGo = _root.Q<Button>("make-go"); _makeHint = _root.Q<Label>("make-hint");
            for (int i = 0; i < 6; i++) _makeBoxes[i] = _root.Q<Label>("make-d" + (i + 1));
            _makeGo?.SetEnabled(false);
            Hook("cp-open", () => SetCpPop(!_cpPopOpen));
            Hook("rec-btn", ToggleMark);
            Hook("rec-cancel", CancelMark);
            _recCancel = _root.Q<Button>("rec-cancel");
            Hook("saved-open", () => { CloseSaved(); SetCpPop(true); });
            Hook("saved-play", () => { int n = _savedNumber; CloseSaved(); OpenTake(n); });
            Hook("make-gen", OnMakeGen);
            Hook("make-go", OnMakeGo);
            _reviewParts = _root.Q<ScrollView>("review-parts");
            _reviewList = _root.Q<ScrollView>("review-list");
            Hook("btn-music", () => OpenPop(_musicOpen ? "" : "music"));
            Hook("btn-chat", () => OpenPop(_chatBig ? "" : "chat"));
            Hook("btn-settings", () => OpenPop(_settingsOpen ? "" : "settings"));
            Hook("tk-opts", () => OpenPop(_settingsOpen ? "" : "settings"));
            Hook("settings-close", () => OpenPop(""));
            Hook("music-mute", () => { if (stage != null && stage.Music != null) stage.Music.mute = !stage.Music.mute; RefreshButtons(); });
            Hook("music-add", () => { if (stage != null && stage.Music != null) { stage.Music.OpenFolder(); entry?.Toast("곡 폴더를 열었어요 · 곡을 끌어 넣으면 바로 읽어요"); } });
            Hook("music-next", () => { if (stage != null && stage.Music != null) { stage.Music.Next(); entry?.Toast("다음 곡을 읽어요"); } });
            Hook("tk-loop", () => { if (CanControl && stage != null) { stage.Record.autoRepeat = !stage.Record.autoRepeat; RefreshButtons(); } else entry?.Toast("강사가 조작하고 있어요"); });
            Hook("tk-prev", () => StepPart(-1));
            Hook("tk-next", () => StepPart(1));
            Hook("room-create", OnCreateRoom);
            Hook("enter-lesson", OnEnterClicked);
            Hook("pre-mic", () => { _mic = !_mic; RefreshButtons(); });
            Hook("pre-cam", () => { _cam = !_cam; RefreshButtons(); });
            Hook("pre-rec", () => { _rec = !_rec; RefreshButtons(); });
            _displayName?.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) OnEnterClicked(); }, TrickleDown.TrickleDown);

            // 레슨 룸
            _body = _root.Q("lesson-body");
            _stageRender = _root.Q("stage-render");
            _roomChip = _root.Q<Label>("room-chip");
            _peerChip = _root.Q<Label>("peer-chip");
            _clock = _root.Q<Label>("clock");
            _stageTitle = _root.Q<Label>("stage-title");
            _stageStatus = _root.Q<Label>("stage-status");
            _stageBadge = _root.Q<Label>("stage-badge");
            _stageHint = _root.Q<Label>("stage-hint");
            _stageFoot = _root.Q<Label>("stage-foot");
            _legendMe = _root.Q("legend-me");
            _legendPeerText = _root.Q<Label>("legend-peer-text");
            _legendMeText = _root.Q<Label>("legend-me-text");
            _viewOverlay = _root.Q<Button>("view-overlay");
            _viewSide = _root.Q<Button>("view-side");
            _viewMine = _root.Q<Button>("view-mine");
            _angleFront = _root.Q<Button>("angle-front");
            _angleSide = _root.Q<Button>("angle-side");
            _angleTop = _root.Q<Button>("angle-top");
            _mirrorBtn = _root.Q<Button>("mirror");
            _modeLive = _root.Q<Button>("mode-live");
            _modeTake = _root.Q<Button>("mode-take");
            _liveCtl = _root.Q("live-ctl");
            _takeCtl = _root.Q("take-ctl");
            _markBtn = _root.Q<Button>("mark-btn");
            _markNote = _root.Q<Label>("mark-note");
            _diffBtn = _root.Q<Button>("diff-btn");
            _pbClear = _root.Q<Button>("pb-clear");
            _tkPlay = _root.Q<Button>("tk-play");
            _tkSlow = _root.Q<Button>("tk-slow");
            _tkUnpin = _root.Q<Button>("tk-unpin");
            _tkTrack = _root.Q("tk-track");
            _tkRange = _root.Q("tk-range");
            _tkHead = _root.Q("tk-head");
            _tkPins = _root.Q("tk-pins");
            _tkTime = _root.Q<Label>("tk-time");
            _takeCount = _root.Q<Label>("take-count");
            _takeList = _root.Q<ScrollView>("take-list");
            _peerName = _root.Q<Label>("peer-video-name");
            _peerVideo = _root.Q("peer-video");
            _peerOff = _root.Q<Label>("peer-off");
            _myVideo = _root.Q("my-video");
            _myLabel = _root.Q<Label>("my-video-label");
            _myMicTag = _root.Q<Label>("my-mic-tag");
            _peerMicTag = _root.Q<Label>("peer-mic-tag");
            _silhouette = _root.Q("peer-silhouette");
            _btnMic = _root.Q<Button>("btn-mic");
            _btnCam = _root.Q<Button>("btn-cam");
            _vbig = _root.Q<Button>("vbig-btn");

            Hook("leave", Leave);
            // 작은 영상 칸을 누르면 그 칸이 큰 화면이 된다 (작아진 3D를 누르면 처음으로)
            _peerVideo?.AddManipulator(new Clickable(() => { if (_main != 1 && !InTake) SetMain(1); }));
            _myVideo?.AddManipulator(new Clickable(() => { if (_main != 2 && !InTake) SetMain(2); }));
            Hook("view-overlay", () => SetLessonView(LessonStage.View.Overlay));
            Hook("view-side", () => SetLessonView(LessonStage.View.SideBySide));
            Hook("view-mine", () => SetLessonView(LessonStage.View.MineOnly));
            _viewPeer = _root.Q<Button>("view-peer");
            Hook("view-peer", () => SetLessonView(LessonStage.View.PeerOnly));
            Hook("angle-front", () => SetAngle(0));
            Hook("angle-side", () => SetAngle(1));
            Hook("angle-top", () => SetAngle(2));
            Hook("mirror", () => SetMirror(!_mirror));
            Hook("mode-live", GoLive);
            Hook("mode-take", () => OpenTake(0));
            Hook("mark-btn", ToggleMark);
            Hook("diff-btn", () => { _diffLive = !_diffLive; RefreshButtons(); });
            Hook("pb-clear", () => { if (CanControl) stage.ClearPoint(); });
            Hook("tk-back", () => TakeStep(-StepSec));
            Hook("tk-fwd", () => TakeStep(StepSec));
            Hook("tk-play", TakePlayPause);
            Hook("tk-slow", () => { if (!CanControl || !InTake) return; var r = stage.Record; r.Play(r.Speed < 0.99f ? 1f : 0.5f); if (!r.Playing) r.Pause(); });
            Hook("tk-in", () => { if (CanControl && InTake) { var r = stage.Record; r.SetLoop(r.Position, r.LoopTo); } });
            Hook("tk-out", () => { if (CanControl && InTake) { var r = stage.Record; r.SetLoop(r.LoopFrom, r.Position); } });
            Hook("tk-all", () => { if (CanControl && InTake) stage.Record.SetLoop(0f, 0f); });
            Hook("tk-unpin", () => { if (_teacher && InTake) stage.Record.RemovePin(); });
            // 재생 막대: 누르면 그 자리로, 잡고 끌면 따라가며 멈춘 화면으로 (12/14 안무가 피드백).
            // 올려 두거나 끄는 동안 그 자리의 녹화 장면을 작은 그림으로 막대 위에 보여 준다 (stage.Thumbs)
            MakeScrubPreview();
            _tkTrack?.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!CanControl || !InTake || _tkTrack.layout.width <= 0f) return;
                _scrubbing = true;
                _tkTrack.CapturePointer(e.pointerId);
                stage.Record.Pause();
                ScrubTo(e.localPosition.x);
            });
            _tkTrack?.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_scrubbing) ScrubTo(e.localPosition.x);
                else ShowScrubPreview(e.localPosition.x);
            });
            _tkTrack?.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!_scrubbing) return;
                _scrubbing = false;
                if (_tkTrack.HasPointerCapture(e.pointerId)) _tkTrack.ReleasePointer(e.pointerId);
                HideScrubPreview();
            });
            _tkTrack?.RegisterCallback<PointerLeaveEvent>(e => { if (!_scrubbing) HideScrubPreview(); });
            Hook("btn-mic", () => { if (link != null && link.IsInRoom) link.SetMicOn(!link.MicOn); else _mic = !_mic; RefreshButtons(); });
            Hook("btn-cam", () => { if (link != null && link.IsInRoom) link.SetCamOn(!link.CamOn); else _cam = !_cam; RefreshButtons(); });
            Hook("vbig-btn", () => SetVideoBig(!_videoBig));

            // 3D 칸 클릭 = 관절 가리키기. 드래그(돌려 보기)와 구분: 거의 안 움직이고 뗐을 때만
            // 강사가 체크포인트를 멈춘 채로 수강생 관절(팔꿈치 · 손목 · 무릎 · 발목)을 잡으면 = 핀 끌기 (그동안 돌려 보기는 끈다)
            _stageRender.RegisterCallback<PointerDownEvent>(e =>
            {
                _downPos = e.position; _downOnStage = true; _chatText?.Blur(); _lesson.Focus();
                if (stage != null && e.button == 0 && stage.BeginPinDrag(ToScreen(e.position)))   // 12/4: 수강생도 내 캐릭터를 끌어 핀을 고친다
                {
                    _stageRender.CapturePointer(e.pointerId);
                    stage.Point(_teacher, stage.PinJoint);
                    if (stage.Orbit != null) stage.Orbit.inputEnabled = false;
                }
            });
            _stageRender.RegisterCallback<PointerMoveEvent>(e => { if (stage != null && stage.PinDragging) stage.DragPin(ToScreen(e.position)); });
            _stageRender.RegisterCallback<PointerUpEvent>(e =>
            {
                if (stage != null && stage.PinDragging)
                {
                    stage.EndPinDrag(ToScreen(e.position));
                    _stageRender.ReleasePointer(e.pointerId);
                    _downOnStage = false;
                    Bind();
                    entry?.Toast(Connected ? $"핀으로 남겼어요 · {(_teacher ? "수강생" : "강사")} 화면에도 보여요" : "핀으로 남겼어요");
                    _takesKey = "";
                    return;
                }
                if (!_downOnStage) return;
                _downOnStage = false;
                if ((((Vector2)e.position) - _downPos).sqrMagnitude > 36f) return;
                if (_main != 0 && !InTake) { SetMain(0); return; }   // 작아진 3D 칸을 누르면 다시 크게
                PickAt(e.position);
            });
            _stageRender.RegisterCallback<PointerCaptureOutEvent>(_ => { if (stage != null && stage.PinDragging) { stage.CancelPinDrag(); Bind(); } });
            // 단축키: 레슨 룸 화면에 커서가 있을 때 (글 칸에서는 빼고)
            _lesson.focusable = true;
            _lesson.RegisterCallback<KeyDownEvent>(OnKey);

            // 영상은 Image 칸에 그린다 (웹캠 · LiveKit 영상은 RenderTexture가 아니라서)
            _peerImage = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            Fill(_peerImage);
            _peerVideo.Insert(0, _peerImage);   // 맨 아래 (위에 얹으면 내 영상 · 단추를 덮는다)
            _myImage = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            Fill(_myImage);
            _myImage.style.scale = new Scale(new Vector3(-1f, 1f, 1f));   // 내 모습은 거울처럼 좌우 반전. 보이는 것만 뒤집고 상대에게는 원래대로 간다
            _myVideo.Insert(0, _myImage);

            // 채팅
            _chatCard = _root.Q("chat-card");
            _chatList = _root.Q<ScrollView>("chat-list");
            _chatText = _root.Q<TextField>("chat-text");
            _chatState = _root.Q<Label>("chat-state");
            _chatHint = _root.Q<Label>("chat-hint");
            Hook("chat-send", SendChatSoon);
            _chatBigBtn = _root.Q<Button>("chat-big");
            Hook("chat-big", () => OpenPop(""));   // 채팅 창의 닫기
            if (_chatText != null)
            {
                // 안내 글자는 Unity placeholder 대신 칸 위에 얹은 글(chat-hint) — placeholder가 켜진 빈 칸에서 한글 조합을 시작하면 오류 (12/4)
                _chatText.RegisterValueChangedCallback(_ => RefreshChatHint());
                _chatText.RegisterCallback<KeyDownEvent>(e => { if (e.character != '\0' || e.keyCode == KeyCode.None) SetChatHint(false); }, TrickleDown.TrickleDown);
                _chatText.RegisterCallback<KeyDownEvent>(e =>
                {
                    bool enterKey = e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter;
                    bool enterChar = e.character == '\n' || e.character == '\r';
                    if (enterKey || enterChar) { if (enterKey) SendChatSoon(); e.StopPropagation(); }   // 줄 바꿈 글자가 칸에 들어가지 않게
                    else if (e.keyCode == KeyCode.Escape && _chatBig) SetChatBig(false);
                    // 다른 키는 막지 않는다 (막으면 글자가 칸에 안 들어간다, 12/4). 레슨 룸 단축키는 OnKey가 글 칸일 때 건너뛴다
                }, TrickleDown.TrickleDown);
            }

            // 설정
            _setUser = _root.Q<Label>("set-user");
            _setRole = _root.Q<Label>("set-role");
            _setRec = _root.Q<Button>("set-rec");
            _setServer = _root.Q<Button>("set-server");
            _setLock = _root.Q<Button>("set-lock");
            _srcMocap = _root.Q<Button>("src-mocap");
            _srcDance = _root.Q<Button>("src-dance");
            Hook("set-rec", () => { _rec = !_rec; RefreshButtons(); });
            Hook("set-server", () => { _serverSave = !_serverSave; RefreshButtons(); });
            Hook("set-lock", () => { _lock = !_lock; RefreshButtons(); });   // 보기용: 방은 코드를 아는 사람만 들어온다
            Hook("src-mocap", () => SetSource(false));
            Hook("src-dance", () => SetSource(true));

            _stageRender.RegisterCallback<GeometryChangedEvent>(_ => Bind());
            _charRender?.RegisterCallback<GeometryChangedEvent>(_ => Bind());
            if (entry != null) { entry.ScreenShown += OnScreenShown; entry.LogoutRequested += OnLogout; entry.BackRequested += OnBack; entry.ReviewRequested += OnReview; }
            AppServerClient.Changed += RefreshAccount;
            LoadPrefs();
        }

        void OnDisable()
        {
            if (entry != null) { entry.ScreenShown -= OnScreenShown; entry.LogoutRequested -= OnLogout; entry.BackRequested -= OnBack; entry.ReviewRequested -= OnReview; }
            AppServerClient.Changed -= RefreshAccount;
            SavePrefs();
        }

        void Start()
        {
            if (stage == null) { Debug.LogWarning("[레슨 룸] 3D 무대(LessonStage)가 장면에 없습니다"); return; }
            if (link != null)
            {
                if (link.myAvatar == null) link.myAvatar = stage.myAvatar;
                if (link.peerAvatar == null) link.peerAvatar = stage.peerAvatar;
                if (link.stage == null) link.stage = stage;   // 핀 (결정 0023)
            }
            // 밝은 디자인: 3D 칸 바탕을 비워서 카드 색이 비치게 한다
            stage.background = new Color(0.97f, 0.94f, 0.93f, 0f);
            if (stage.viewCamera != null) { stage.viewCamera.clearFlags = CameraClearFlags.SolidColor; stage.viewCamera.backgroundColor = stage.background; }
            SetMain(0);   // 기본 = 3D(나 + 강사)가 큰 화면, 강사 · 내 영상이 오른쪽 작은 칸 (12/10 현수)
            SetRole(_teacher);
            SetSource(_dance);
            SetMirror(PlayerPrefs.GetInt(KeyMirror, 1) == 1);   // 수정안 5: 거울 모드가 기본
            OnScreenShown(entry != null ? entry.Current : "lesson");
            RefreshAccount();
            RefreshButtons();
        }

        static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0; e.style.top = 0; e.style.right = 0; e.style.bottom = 0;
        }

        // ───────────────────────── 재생 막대 미리보기 (12/14) ─────────────────────────

        bool _scrubbing;
        VisualElement _scrubBox;
        Image _scrubImg;
        Label _scrubTime;
        const float ScrubW = 176f;

        void MakeScrubPreview()
        {
            if (_tkTrack == null || _root == null) return;
            _scrubBox = new VisualElement { pickingMode = PickingMode.Ignore };
            _scrubBox.AddToClassList("scrub");
            _scrubImg = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _scrubImg.AddToClassList("scrub__img");
            _scrubTime = new Label { pickingMode = PickingMode.Ignore };
            _scrubTime.AddToClassList("scrub__time");
            _scrubBox.Add(_scrubImg);
            _scrubBox.Add(_scrubTime);
            _scrubBox.style.display = DisplayStyle.None;
            _root.Add(_scrubBox);   // 막대 칸(player)은 넘치는 것을 자르므로 화면 맨 위 층에 둔다
        }

        void ScrubTo(float x)
        {
            if (!InTake) { _scrubbing = false; HideScrubPreview(); return; }
            var r = stage.Record;
            r.Seek(Mathf.Clamp01(x / _tkTrack.layout.width) * r.Viewing.Length);
            ShowScrubPreview(x);
        }

        void ShowScrubPreview(float x)
        {
            if (_scrubBox == null || !CanControl || !InTake || _tkTrack.layout.width <= 0f) { HideScrubPreview(); return; }
            var r = stage.Record;
            float f = Mathf.Clamp01(x / _tkTrack.layout.width);
            var thumbs = stage.Thumbs;
            var tex = thumbs.At(f, out _);
            _scrubImg.image = tex;
            _scrubImg.style.display = tex != null ? DisplayStyle.Flex : DisplayStyle.None;
            _scrubImg.style.height = ScrubW / thumbs.Aspect;
            _scrubTime.text = $"{Mmss(f * r.Viewing.Length)} / {Mmss(r.Viewing.Length)}";
            var wb = _tkTrack.worldBound;
            Vector2 at = _root.WorldToLocal(new Vector2(wb.x + f * wb.width, wb.y));
            _scrubBox.style.display = DisplayStyle.Flex;
            _scrubBox.style.left = at.x - ScrubW * 0.5f - 6f;
            _scrubBox.style.top = at.y - (tex != null ? ScrubW / thumbs.Aspect : 0f) - 46f;
            _scrubBox.BringToFront();
        }

        void HideScrubPreview() { if (_scrubBox != null) _scrubBox.style.display = DisplayStyle.None; }

        void Hook(string name, Action onClick)
        {
            var b = _root.Q<Button>(name);
            if (b != null) b.clicked += onClick;
        }

        bool InRoom => link != null && link.IsInRoom;
        bool Connected => link != null && link.IsConnected;
        bool InTake => stage != null && stage.InCheckpoint;
        /// <summary>내가 조작할 수 있나: 방 밖이면 누구나, 방 안이면 강사만 (수강생은 강사 신호를 따라간다)</summary>
        bool CanControl => stage != null && (_teacher || !Connected);

        // ───────────────────────── ③ 입장 ─────────────────────────

        void OnCreateRoom()
        {
            if (_busy || InRoom) return;
            if (!AppServerClient.LoggedIn) { entry?.ShowScreen("login"); return; }
            _busy = true;
            Msg("방 만드는 중…");
            StartCoroutine(AppServerClient.CreateRoom(r =>
            {
                _busy = false;
                if (!r.Ok) { Msg(r.Error); if (!AppServerClient.LoggedIn) entry?.ShowScreen("login"); return; }
                _roomCode.value = r.Data.code;
                Msg($"초대 코드 {r.Data.code} — 수강생에게 알려 주고 → 를 눌러요");
                SavePrefs();
            }));
        }

        // 초대 코드 화면(code-hint)과 입장 미리보기(join-message) 양쪽에 같은 말을 보인다
        void Msg(string text)
        {
            if (_message != null) _message.text = text;
            if (_codeHint != null) _codeHint.text = text;
        }

        void OnEnterClicked()
        {
            if (entry != null && entry.PracticeMode) { EnterPractice(); return; }
            if (link == null) { _message.text = "LiveKit 연결 부품(LessonLiveKit)이 없어요"; return; }
            if (InRoom) { entry?.ShowScreen("lesson"); return; }   // 이미 방 안 = 레슨 룸으로
            if (_busy) return;
            if (!AppServerClient.LoggedIn) { entry?.ShowScreen("login"); return; }
            if (InReview) EndReview();
            StartCoroutine(JoinWithLogin());
        }

        IEnumerator JoinWithLogin()
        {
            string code = _roomCode.value.Trim();
            string name = _displayName.value.Trim();
            if (code.Length != 6 || !int.TryParse(code, out _)) { Msg("초대 코드 6자리 숫자를 넣어 주세요"); entry?.ShowScreen("code"); yield break; }
            if (name.Length == 0) name = AppServerClient.Username.Length > 0 ? AppServerClient.Username : _teacher ? "강사" : "수강생";   // 새 디자인에는 이름 칸이 없다 → 아이디를 쓴다
            SavePrefs();
            _busy = true;
            _message.text = "방에 들어가는 중…";
            AppServerClient.JoinData data = null;
            yield return AppServerClient.Join(code, name, r => { if (r.Ok) data = r.Data; else _message.text = r.Error; });
            _busy = false;
            if (data == null) { if (!AppServerClient.LoggedIn) entry?.ShowScreen("login"); yield break; }

            SetRole(data.role == "instructor");
            _joinedCode = data.code;
            _joinedAt = Time.unscaledTime;
            link.publishCamera = _cam;
            link.localVideoOnly = ExhibitMode.On;
            link.publishMicrophone = _mic;
            link.sendPose = !(entry != null && entry.WithoutPhones);   // 폰 없이 = 내 3D는 보내지 않는다
            link.Join(data.serverUrl, data.token);
            _message.text = "";
            // 전시 모드: 겹쳐 보면 내 캐릭터가 강사를 가린다 → 나란히. 카메라 없이 들어왔으면 강사만 (내 캐릭터는 가만히 서 있다)
            if (ExhibitMode.On) _lessonView = link.sendPose ? LessonStage.View.SideBySide : LessonStage.View.PeerOnly;
            entry?.ShowScreen("lesson");
            entry?.Toast($"{(_teacher ? "강사" : "수강생")}로 레슨룸에 들어왔어요");
        }

        bool InReview => stage != null && stage.Record.Review;

        // 왼쪽 위 뒤로 가기 (레슨룸 · 구간 기록 · 복습)
        void OnBack()
        {
            if (entry == null) return;
            if (IsSavedOpen) { CloseSaved(); return; }
            if (_cpPopOpen) { SetCpPop(false); return; }
            if (entry.Current == "review") { EndReview(); entry.ShowScreen("home"); return; }
            if (InPractice) { EndPractice(); ShowReviewList(); return; }   // 연습실의 뒤로 = 수업 목록
            if (InReview) { EndReview(); ShowReviewList(); return; }   // 복습 재생의 뒤로 = 날짜 목록
            if (entry.Current == "parts") { entry.ShowScreen("lesson"); return; }
            if (InTake)
            {
                if (!CanControl) { entry.Toast("강사가 구간을 재생하고 있어요 · 강사가 닫으면 라이브로 돌아가요"); return; }
                if (stage.Record.Solo) stage.StopSolo();
                GoLive();
                return;
            }
            if (InRoom) Leave(); else entry.ShowScreen("preview");
        }

        // "복습 영상" = 날짜별 수업 목록 → 수업 카드 → 카메라 연결 · 측정 → 강사 녹화를 보며 실시간으로 따라 추기 (12/17, 예전에는 둘 다 녹화를 다시 보기만 했다).
        // 예전 방식은 카드 안의 작은 단추 "녹화만 보기" (전시 모드에는 없다)
        // 따라 추기(강사가 체크포인트를 찍고 열어 주는 것)는 라이브 레슨 안에서만 한다
        void OnReview()
        {
            if (entry == null || stage == null) return;
            if (InRoom) { entry.Toast("레슨 중에는 복습을 열 수 없어요"); entry.ShowScreen("lesson"); return; }
            EndPractice();
            ShowReviewList();
        }

        void ShowReviewList()
        {
            if (_reviewList == null) return;
            _reviewList.Clear();
            var lessons = LessonRecord.ListLessons();
            if (lessons.Count == 0)
            {
                var empty = new Label("아직 복습할 수업이 없어요 · 레슨에서 강사가 안무 파트를 남기면 날짜별로 여기에 모여요");
                empty.AddToClassList("takes__empty");
                _reviewList.Add(empty);
            }
            string[] tiles = { "tile--rose", "tile--lilac", "tile--peach", "tile--sage" };
            string[] days = { "일", "월", "화", "수", "목", "금", "토" };
            for (int i = 0; i < lessons.Count; i++)
            {
                var l = lessons[i];
                var b = new Button { focusable = false };
                b.AddToClassList("tile"); b.AddToClassList(tiles[i % tiles.Length]); b.AddToClassList("part");
                var badge = new VisualElement { pickingMode = PickingMode.Ignore }; badge.AddToClassList("part__badge");
                var bi = new VisualElement(); bi.AddToClassList("cp-badge__icon");
                var bic = new VisualElement(); bic.AddToClassList("ic"); bic.AddToClassList("ic--20"); bic.AddToClassList("ic--white"); bic.AddToClassList("ic-bookmark-check");
                bi.Add(bic); badge.Add(bi); badge.Add(new Label($"안무 파트 {l.Parts}개"));
                var cube = new VisualElement { pickingMode = PickingMode.Ignore }; cube.AddToClassList("part__cube");
                var date = new Label($"{l.When.Month}월 {l.When.Day}일 ({days[(int)l.When.DayOfWeek]})") { pickingMode = PickingMode.Ignore }; date.AddToClassList("day__date");
                var when = new Label($"{l.When.Year}년 · {l.When:HH:mm} 레슨") { pickingMode = PickingMode.Ignore }; when.AddToClassList("part__when");
                var play = new VisualElement { pickingMode = PickingMode.Ignore }; play.AddToClassList("part__play");
                var pi = new VisualElement(); pi.AddToClassList("ic"); pi.AddToClassList("ic--20"); pi.AddToClassList("ic--white"); pi.AddToClassList("ic-play");
                play.Add(pi);
                b.Add(cube); b.Add(badge); b.Add(date); b.Add(when); b.Add(play);
                string folder = l.Folder;
                b.clicked += () => GoPractice(folder);
                if (!ExhibitMode.On && !LessonRecord.IsRefined(folder))
                {
                    var replay = new Button { focusable = false, text = "녹화만 보기" };
                    replay.AddToClassList("part__practice");
                    replay.clicked += () => OpenReview(folder);
                    b.Add(replay);
                }
                _reviewList.Add(b);
            }
            entry.ShowScreen("review");
        }

        // ───────────────────────── 나만의 연습실 (12/11, 전시 체험) ─────────────────────────
        // 복습 영상 → 수업 카드 → 카메라 연결 → 측정 → 미리보기 → 연습실.
        // 왼쪽 = 강사 녹화 · 오른쪽 = 지금 추는 나. 방(LiveKit)에 들어가지 않고, 녹화 폴더에는 아무것도 쓰지 않는다

        string _practiceFolder = "";
        bool _roleBefore;
        bool InPractice => stage != null && stage.InPractice;

        void GoPractice(string folder)
        {
            if (entry == null || stage == null || InRoom) return;
            if (!entry.PracticeMode) _roleBefore = _teacher;
            _practiceFolder = folder;
            entry.PracticeMode = true;
            SetRole(false);   // 미리보기부터 수강생 색
            entry.ShowScreen("connect");
        }

        void EnterPractice()
        {
            if (stage == null || entry == null) return;
            SetRole(false);          // 연습하는 사람 = 수강생
            if (_dance) SetSource(false);
            if (!stage.StartPractice(_practiceFolder)) { entry.Toast("이 수업으로는 연습할 수 없어요 · " + stage.Record.status); return; }
            stage.NewPerson();
            stage.SetCharacters(-1, 1);   // 강사 = 여자 캐릭터 (12/10 안무가, 가상 강사와 같게)
            _lessonView = LessonStage.View.SideBySide;
            _reviewKey = ""; _takesKey = "";
            entry.ShowScreen("lesson");
            RefreshButtons();
            entry.Toast("연습실에 들어왔어요 · 재생(Space)을 누르면 시작해요");
        }

        // 다음 체험자 (N): 카메라 연결은 그대로 두고 처음부터
        void NextPerson()
        {
            if (!InPractice) return;
            EnterPractice();
            entry?.Toast("처음부터 다시 · 재생(Space)을 누르면 시작해요");
        }

        void EndPractice()
        {
            if (entry == null || !entry.PracticeMode) return;
            entry.PracticeMode = false;
            _practiceFolder = "";
            if (stage != null) { if (InTake) stage.CloseCheckpoint(); stage.StopSolo(); stage.Record.autoRepeat = false; }
            _takesKey = ""; _reviewKey = "";
            if (_teacher != _roleBefore) SetRole(_roleBefore);
            RefreshAccount();
        }

        // 수업 하나를 복습으로 연다: 첫 안무 파트부터 (강사 동작 + 그때 내가 따라 춘 동작, 둘 다 녹화)
        void OpenReview(string folder)
        {
            if (stage == null || entry == null) return;
            if (!stage.StartReview(folder)) { entry.Toast("이 수업은 열 수 없어요 · " + stage.Record.status); return; }
            entry.ReviewMode = true;
            _reviewKey = "";
            var list = stage.Record.Checkpoints;
            bool opened = false;
            for (int i = 0; i < list.Count && !opened; i++) opened = stage.ViewCheckpoint(list[i].Number);
            if (!opened) { EndReview(); entry.Toast("이 수업에는 볼 수 있는 동작 기록이 없어요"); return; }
            stage.Record.Play(1f);
            entry.ShowScreen("lesson");
        }

        void OpenReviewPart(int number)
        {
            if (!InReview) return;
            if (stage.ViewCheckpoint(number)) stage.Record.Play(1f);
            else entry?.Toast("이 안무 파트에는 동작 기록이 없어요");
        }

        void EndReview()
        {
            if (stage != null) { if (InTake) stage.CloseCheckpoint(); stage.StopSolo(); stage.Record.autoRepeat = false; }
            if (entry != null) entry.ReviewMode = false;
            _takesKey = ""; _reviewKey = "";
        }

        // 구간 재생 화면 왼쪽의 체크포인트 목록: 복습, 그리고 강사의 체크포인트 화면 (바뀐 때만 다시 만든다)
        bool ListMode => stage != null && (stage.Record.Review || InPractice || (InTake && _teacher));

        void RefreshReviewParts()
        {
            if (_reviewParts == null || stage == null) return;
            var r = stage.Record;
            if (!ListMode) { if (_reviewKey.Length > 0) { _reviewParts.Clear(); _reviewKey = ""; } return; }
            int viewing = InTake ? r.Viewing.Number : 0;
            string key = r.Folder + "|" + r.Checkpoints.Count + "|" + viewing + "|" + r.Review;
            if (key == _reviewKey) return;
            _reviewKey = key;
            _reviewParts.Clear();
            foreach (var c in r.Checkpoints)
            {
                int number = c.Number;
                _reviewParts.Add(PartPill(c, number == viewing, () => { if (InReview) OpenReviewPart(number); else OpenTake(number); }));
            }
        }

        // 이전 · 다음 안무 파트
        void StepPart(int d)
        {
            if (!InTake) return;
            if (!CanControl) { entry?.Toast("강사가 조작하고 있어요"); return; }
            var list = stage.Record.Checkpoints;
            int cur = stage.Record.Viewing.Number;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Number == cur) { int j = i + d; if (j >= 0 && j < list.Count) OpenTake(list[j].Number); return; }
        }

        void SetBar(bool open)
        {
            _barOpen = open;
            _callBar?.EnableInClassList("callbar--hidden", !open);
            _menuHandle?.EnableInClassList("menu-handle--up", open);
            if (!open) OpenPop("");
        }

        // 큰 화면에 무엇을 둘까: 0 = 3D(기본) · 1 = 강사 영상 · 2 = 내 영상. 큰 화면에 있던 3D는 그 작은 칸 자리로 간다
        void SetMain(int main)
        {
            _main = main; _swap = main != 1;
            _lesson.EnableInClassList("lesson--swap", main == 0);
            _lesson.EnableInClassList("lesson--main-me", main == 2);
            var big = main == 1 ? _peerVideo : main == 2 ? _myVideo : _stageTile;
            foreach (var t in new[] { _peerVideo, _myVideo, _stageTile }) t?.EnableInClassList("room-tile--small", t != big);
            big?.SendToBack();   // 큰 칸이 아래, 작은 칸이 위에 그려지게
            Bind();
        }

        // 왼쪽 위 책갈피: 강사 = 구간 기록 · 수강생 = 강사가 열어 줄 때만 본다
        void OnPartsBadge()
        {
            if (InReview || InTake) return;
            if (_teacher) { SetCpPop(!_cpPopOpen); return; }
            int n = stage != null ? stage.Record.Checkpoints.Count : 0;
            entry?.Toast(n > 0 ? $"강사가 남긴 안무 파트 {n}개 · 강사가 열면 내 화면도 같이 바뀌어요" : "강사가 안무 파트를 남기면 여기에 숫자가 올라가요");
        }

        // 작은 창은 한 번에 하나만: "settings" · "music" · "chat" · ""(모두 닫기)
        void OpenPop(string which)
        {
            _settingsOpen = which == "settings"; _musicOpen = which == "music"; _chatBig = which == "chat";
            _settingsCard?.EnableInClassList("pop--hidden", !_settingsOpen);
            _musicCard?.EnableInClassList("pop--hidden", !_musicOpen);
            _chatCard?.EnableInClassList("pop--hidden", !_chatBig);
            if (_chatBig) _chatText?.schedule.Execute(() => _chatText.Focus()).ExecuteLater(50);
            RefreshButtons();
        }

        static string Circled(int n) => n >= 1 && n <= 20 ? ((char)(0x2460 + n - 1)).ToString() : n.ToString();
        static string Ordinal(int n) => n == 1 ? "첫 번째" : n == 2 ? "두 번째" : n == 3 ? "세 번째" : n == 4 ? "네 번째" : n == 5 ? "다섯 번째" : $"{n}번째";
        static string Mmss(float sec) { int t = Mathf.Max(0, Mathf.FloorToInt(sec)); return $"{t / 60}:{t % 60:00}"; }

        // 방 나가기 = "오늘은 무엇을 할까요?"로 (12/10 현수). 강사가 나가면 수강생도 같이 나간다
        void Leave()
        {
            if (_leaving) return;
            if (_teacher && Connected) { StartCoroutine(EndLesson()); return; }
            if (link != null && link.IsInRoom) link.Leave();
            _roomCode?.SetEnabled(true);   // 방 안에서 잠가 둔 칸을 바로 풀어야 초대 코드 화면이 빈 칸으로 시작한다
            entry?.ShowScreen("home");
        }

        IEnumerator EndLesson()
        {
            _leaving = true;
            CloseSaved(); SetCpPop(false);
            if (stage != null && stage.Record.IsMarking) stage.Record.StopCheckpoint();
            if (InTake) GoLive();
            link.SendInfo(LessonLiveKit.InfoEnded, 1);
            yield return new WaitForSecondsRealtime(0.3f);
            link.SendInfo(LessonLiveKit.InfoEnded, 1);   // 한 번 더 (첫 것이 늦게 가도)
            yield return new WaitForSecondsRealtime(0.3f);
            if (link != null && link.IsInRoom) link.Leave();
            _leaving = false;
            // 다음 레슨은 새 초대 코드로
            _madeCode = "";
            foreach (var box in _makeBoxes) if (box != null) box.text = "—";
            if (_makeGen != null) { _makeGen.text = "초대코드 생성"; _makeGen.RemoveFromClassList("make-gen--copy"); }
            _makeGo?.SetEnabled(false);
            if (_makeHint != null) _makeHint.text = "";
            entry?.ShowScreen("home");
            entry?.Toast("레슨을 끝냈어요 · 수강생도 같이 나갔어요");
        }

        // ───────────────────────── 강사: 레슨 룸 만들기 ─────────────────────────

        // 초대코드 생성 → (코드가 생기면) 코드 복사
        void OnMakeGen()
        {
            if (_madeCode.Length == 6)
            {
                GUIUtility.systemCopyBuffer = _madeCode;
                if (_makeGen != null) _makeGen.text = "복사 완료";
                entry?.Toast($"초대 코드 {_madeCode} 를 복사했어요 · 수강생에게 보내 주세요");
                return;
            }
            if (_busy || InRoom) return;
            if (!AppServerClient.LoggedIn) { entry?.ShowScreen("login"); return; }
            _busy = true;
            if (_makeHint != null) _makeHint.text = "초대 코드를 만드는 중…";
            StartCoroutine(AppServerClient.CreateRoom(r =>
            {
                _busy = false;
                if (!r.Ok) { if (_makeHint != null) _makeHint.text = r.Error; if (!AppServerClient.LoggedIn) entry?.ShowScreen("login"); return; }
                _madeCode = r.Data.code;
                _roomCode.value = _madeCode;
                for (int i = 0; i < 6; i++) if (_makeBoxes[i] != null) _makeBoxes[i].text = i < _madeCode.Length ? _madeCode[i].ToString() : "—";
                if (_makeGen != null) { _makeGen.text = "코드 복사"; _makeGen.AddToClassList("make-gen--copy"); }
                _makeGo?.SetEnabled(true);
                if (_makeHint != null) _makeHint.text = "이 코드를 수강생에게 알려 주세요";
                SavePrefs();
            }));
        }

        void OnMakeGo()
        {
            if (_madeCode.Length != 6) return;
            _roomCode.value = _madeCode;
            entry?.ShowScreen("connect");   // 강사도 시범을 남기려면 카메라가 필요하다 → 수강생과 같은 연결 · 측정 흐름
        }

        // ───────────────────────── 강사: 체크포인트 목록 · 저장 완료 ─────────────────────────

        bool IsSavedOpen => _savedCard != null && !_savedCard.ClassListContains("pop--hidden");

        void ShowSaved(int number)
        {
            if (_savedCard == null) return;
            _savedNumber = number;
            if (_savedName != null) _savedName.text = $"안무 파트   {number:00}";
            SetCpPop(false);
            SetBar(false);
            _savedCard.RemoveFromClassList("pop--hidden");
        }

        void CloseSaved() { _savedCard?.AddToClassList("pop--hidden"); }

        // 빨간 단추: 남겨 둔 체크포인트 목록. 누르면 수강생과 같이 그 안무 파트로 들어간다
        void SetCpPop(bool open)
        {
            if (_cpPop == null) return;
            _cpPopOpen = open && _teacher && !InTake;
            _cpPop.EnableInClassList("pop--hidden", !_cpPopOpen);
            if (_cpPopOpen) { CloseSaved(); SetBar(false); _cpKey = ""; RefreshCpPop(); }
        }

        void RefreshCpPop()
        {
            if (!_cpPopOpen || _cpList == null || stage == null) return;
            var list = stage.Record.Checkpoints;
            string key = list.Count.ToString();
            if (key == _cpKey) return;
            _cpKey = key;
            _cpList.Clear();
            if (list.Count == 0)
            {
                var empty = new Label("아직 없어요 · 오른쪽 아래 '구간 기록'으로 시범을 남겨요");
                empty.AddToClassList("cp-pop__sub");
                _cpList.Add(empty);
                return;
            }
            foreach (var c in list)
            {
                int number = c.Number;
                _cpList.Add(PartPill(c, false, () => { SetCpPop(false); OpenTake(number); }));
            }
        }

        // 체크포인트 알약 단추 (책갈피 + "체크포인트 n")
        Button PartPill(Checkpoint c, bool on, Action click)
        {
            var b = new Button { focusable = false };
            b.AddToClassList("review-pill");
            if (on) b.AddToClassList("review-pill--on");
            var ic = new VisualElement { pickingMode = PickingMode.Ignore };
            ic.AddToClassList("ic"); ic.AddToClassList("ic--20"); ic.AddToClassList("ic--white"); ic.AddToClassList("ic-bookmark-check");
            b.Add(ic);
            b.Add(new Label($"체크포인트 {c.Number}  ·  {Mmss(c.Length)}") { pickingMode = PickingMode.Ignore });
            b.clicked += click;
            return b;
        }

        void OnLogout()
        {
            if (link != null && link.IsInRoom) link.Leave();
            StartCoroutine(AppServerClient.Logout(_ => entry?.ShowScreen("login")));
        }

        // 방에 들어간 순간 수업 기록을 시작하고, 나오면 끝낸다
        void OnRoomChanged(bool connected)
        {
            if (stage == null) return;
            var r = stage.Record;
            if (connected)
            {
                _chatList?.Clear();
                _passed.Clear();
                if (ExhibitMode.On) { ExhibitMode.DeleteTempLesson(); if (!r.IsRecording) r.Begin(ExhibitMode.TempLesson); return; }
                if (!_rec) return;
                if (_serverSave && AppServerClient.LoggedIn)
                {
                    if (_sync == null) _sync = gameObject.GetComponent<LessonSync>() ?? gameObject.AddComponent<LessonSync>();
                    _sync.stage = stage;
                    _sync.api = new LessonApi { BaseUrl = AppServerClient.ServerUrl, Token = AppServerClient.Token };
                    _ = _sync.Begin(_joinedCode);
                }
                else if (!r.IsRecording) r.Begin();
            }
            else
            {
                if (_chatBig) SetChatBig(false);
                if (InTake) stage.CloseCheckpoint();
                if (r.IsMarking) r.StopCheckpoint();
                if (_sync != null && _sync.IsActive) _ = _sync.Finish();
                else if (r.IsRecording) r.End();
                if (ExhibitMode.On) ExhibitMode.DeleteTempLesson();
            }
        }

        // ───────────────────────── 레슨 룸: 실시간 · 체크포인트 ─────────────────────────

        void GoLive()
        {
            if (!CanControl || InPractice) return;   // 연습실에는 "실시간 화면"이 따로 없다
            if (InTake) stage.CloseCheckpoint();
            if (!stage.IsLive) stage.GoLive();
        }

        // number = 0 → 가장 최근 체크포인트
        void OpenTake(int number)
        {
            if (!CanControl || stage == null) return;
            var list = stage.Record.Checkpoints;
            if (list.Count == 0) { entry?.Toast(_teacher ? "구간이 아직 없어요 · '체크포인트 시작'으로 남겨요" : "강사가 구간을 남기면 볼 수 있어요"); return; }
            if (stage.Record.IsMarking) stage.Record.StopCheckpoint();
            if (number <= 0 && stage.Record.Solo && InTake)   // 혼자 연습: T = 다음 체크포인트 (끝이면 처음으로)
            {
                int cur = stage.Record.Viewing.Number, idx = 0;
                for (int i = 0; i < list.Count; i++) if (list[i].Number == cur) idx = (i + 1) % list.Count;
                number = list[idx].Number;
            }
            if (number <= 0) number = list[list.Count - 1].Number;
            if (stage.ViewCheckpoint(number)) stage.Record.Play(1f);
            else entry?.Toast("이 체크포인트에는 상대 동작이 없어요 · 상대가 방에 있을 때 남긴 것만 같이 볼 수 있어요");
        }

        Button _recCancel;

        // 녹화 중 취소: 남기지 않고 버린다 (12/11 안무가)
        void CancelMark()
        {
            if (!_teacher || stage == null) return;
            if (stage.Record.CancelCheckpoint()) entry?.Toast("녹화를 취소했어요 · 남기지 않았어요");
        }

        void ToggleMark()
        {
            if (!_teacher || stage == null) return;
            var r = stage.Record;
            if (InTake) { entry?.Toast("체크포인트를 보는 중에는 남길 수 없어요 · 실시간으로 돌아가요"); return; }
            if (!r.IsRecording) { entry?.Toast("동작 기록이 꺼져 있어요 · 설정에서 켜고 방에 다시 들어와요"); return; }
            if (r.IsMarking)
            {
                var c = r.StopCheckpoint();
                if (c != null) ShowSaved(c.Number);
                else entry?.Toast($"너무 짧아요 ({r.minCheckpointSec:0}초 이상)");
            }
            else { CloseSaved(); SetCpPop(false); r.StartCheckpoint(); }
        }

        void TakeStep(float sec)
        {
            if (!CanControl || !InTake) return;
            var r = stage.Record;
            r.Seek(r.Position + sec);
        }

        void TakePlayPause()
        {
            if (!CanControl || !InTake) return;
            var r = stage.Record;
            if (r.Playing) r.Pause(); else r.Play(r.Speed);
        }

        void OnKey(KeyDownEvent e)
        {
            if (entry == null || entry.Current != "lesson") return;
            var focused = _root.panel?.focusController?.focusedElement as VisualElement;
            if (focused is TextField || (focused != null && focused.GetFirstAncestorOfType<TextField>() != null)) return;
            switch (e.keyCode)
            {
                case KeyCode.Space: if (InTake) TakePlayPause(); else ToggleMark(); break;
                case KeyCode.LeftArrow: TakeStep(-StepSec); break;
                case KeyCode.RightArrow: TakeStep(StepSec); break;
                case KeyCode.L: GoLive(); break;
                case KeyCode.T: OpenTake(0); break;
                case KeyCode.M: SetMirror(!_mirror); break;
                case KeyCode.F: SetAngle(0); break;
                case KeyCode.S: SetAngle(1); break;
                case KeyCode.B: SetAngle(2); break;
                case KeyCode.N: NextPerson(); break;   // 나만의 연습실: 다음 체험자
                case KeyCode.F10 when InPractice: break;
                case KeyCode.F10:   // 혼자 연습 (전시 체험, 수정안 5): 강사가 남긴 가장 최근 체크포인트를 혼자 따라 춘다
                    if (stage == null || Connected) { entry?.Toast("방에 들어가 있을 때는 혼자 연습을 못 켜요"); break; }
                    if (stage.Record.Solo) { stage.StopSolo(); entry?.Toast("혼자 연습 끝"); }
                    else entry?.Toast(stage.StartSolo() ? "혼자 연습 · Space = 시작 · 끝나면 Space = 다음 시도 · T = 다음 체크포인트" : "혼자 연습: " + stage.Record.status);
                    break;
                case KeyCode.F11: if (stage != null && stage.Music != null) { stage.Music.Next(); entry?.Toast("다음 곡을 읽어요"); } break;
                case KeyCode.V: if (link != null && link.IsInRoom) link.SetMicOn(!link.MicOn); break;
                case KeyCode.Escape: if (IsSavedOpen) CloseSaved(); else if (_cpPopOpen) SetCpPop(false); else if (_settingsOpen || _musicOpen || _chatBig) OpenPop(""); else if (_barOpen) SetBar(false); break;
                default: return;
            }
            e.StopPropagation();
            RefreshButtons();
        }

        // 화면(UI) 좌표 → 픽셀 (왼쪽 아래 0,0)
        Vector2 ToScreen(Vector2 panelPos)
        {
            var screen = _stageRender.panel != null ? _stageRender.panel.visualTree.layout : default;
            if (screen.width <= 0f || screen.height <= 0f) return Vector2.zero;
            return new Vector2(panelPos.x / screen.width * Screen.width, (1f - panelPos.y / screen.height) * Screen.height);
        }

        void PickAt(Vector2 panelPos)
        {
            if (!CanControl || _stageRender.panel == null) return;
            var px = ToScreen(panelPos);
            if (stage.PickJoint(px, out bool onPeer, out int joint)) stage.Point(onPeer, joint);
            else stage.ClearPoint();
        }

        // 레슨 신호 (결정 0020 · 0023): 강사는 바뀔 때 + 0.5초마다 보내고, 수강생은 받은 것으로 화면을 맞춘다
        void SyncSignal()
        {
            if (stage == null || !Connected) return;
            if (_teacher) { if (stage.PollSignal(_signal)) { LessonSignalCodec.Encode(_signal, _signalBuf); link.SendLesson(_signalBuf); } }
            else if (link.TryTakeLesson(_signalBuf) && LessonSignalCodec.TryDecode(_signalBuf, _signalBuf.Length, _signal)) stage.ApplySignal(_signal);
        }

        void RefreshStage()
        {
            if (stage == null) return;
            var r = stage.Record;
            bool take = InTake, can = CanControl;
            r.diffInLive = _diffLive && !take;
            _modeLive?.EnableInClassList("seg__item--on", !take);
            _modeTake?.EnableInClassList("seg__item--on", take);
            _modeLive?.SetEnabled(can); _modeTake?.SetEnabled(can);
            _lesson.EnableInClassList("lesson--take", take);
            _lesson.EnableInClassList("lesson--list", ListMode);
            RefreshReviewParts();
            RefreshCpPop();
            // 강사: 구간 기록 (준비 숫자 → 녹화 중 → 저장)
            bool marking = r.IsMarking, counting = r.IsCountingDown;
            _lesson.EnableInClassList("lesson--rec", (marking || counting) && !take);
            _lesson.EnableInClassList("lesson--count", counting && !take);
            _recChip?.EnableInClassList("hidden", !marking);
            _recPill?.EnableInClassList("hidden", !marking);
            _recCancel?.EnableInClassList("hidden", !marking || take || (Connected && !_teacher));
            _countRing?.EnableInClassList("hidden", !counting || take);
            if (_recTime != null && marking) _recTime.text = Clock(r.MarkingSeconds);
            if (_countNum != null && counting) _countNum.text = Mathf.CeilToInt(r.CountdownLeft).ToString();
            if (_recText != null) _recText.text = marking ? "녹화 종료 · 저장" : counting ? "취소" : "구간 기록";
            _recDot?.EnableInClassList("rec-btn__dot--stop", marking);
            _recBtn?.SetEnabled(Connected);
            if (_cpOpen != null) _cpOpen.style.display = marking || counting || IsSavedOpen ? DisplayStyle.None : StyleKeyword.Null;
            if (take && (_cpPopOpen || IsSavedOpen)) { SetCpPop(false); CloseSaved(); }
            _lesson.EnableInClassList("lesson--wide", take && _lessonView == LessonStage.View.SideBySide);
            _lesson.EnableInClassList("lesson--split", stage != null && stage.IsSplit);   // 나란히 = 가운데 선 (실시간에서도, 12/10)
            if (_cpText != null) _cpText.text = take ? $"안무 파트 {Circled(r.Viewing.Number)}" : (r.IsMarking ? r.MarkingNumber : r.Checkpoints.Count).ToString("00");
            _pbClear?.SetEnabled(can && stage.IsPointing);

            // 실시간: 체크포인트 남기는 중
            if (_markBtn != null)
            {
                _markBtn.text = r.IsMarking ? $"■ 체크포인트 {r.MarkingNumber} 정지" : r.IsCountingDown ? $"{Mathf.CeilToInt(r.CountdownLeft)}… (누르면 취소)" : "◉ 체크포인트 시작";
                _markBtn.SetEnabled(Connected || !InRoom);
            }
            if (_markNote != null)
                _markNote.text = r.IsMarking ? $"녹화 중 {r.MarkingSeconds:0.0}초 · 정지(Space)를 누르면 수강생 화면에도 떠요"
                    : r.IsCountingDown ? "3 · 2 · 1 뒤에 녹화와 음악이 시작돼요"
                    : Connected && !r.IsRecording ? "동작 기록이 꺼져 있어요 (설정)"
                    : "Space = 3·2·1 뒤 녹화 시작 · 다시 Space = 끝 · " + (stage.Music != null ? stage.Music.status : "");
            if (_stageTitle != null)
                _stageTitle.text = r.IsMarking ? $"라이브 레슨 · 파트 {Circled(r.MarkingNumber)} 녹화 중" : r.IsCountingDown ? "녹화 준비" : "라이브 레슨";

            // 체크포인트 보기 막대
            if (take)
            {
                float len = Mathf.Max(r.Viewing.Length, 0.01f);
                _tkPlayIcon?.EnableInClassList("ic-play", !r.Playing);
                _tkPlayIcon?.EnableInClassList("ic-pause", r.Playing);
                Switch(_tkSlow, r.Speed < 0.99f);
                _tkLoop?.EnableInClassList("chip-btn--on", r.autoRepeat);
                if (_tkTime != null) _tkTime.text = $"{Mmss(r.Position)} / {Mmss(len)}";
                // 시도별 교정 횟수 = 이 구간에서 자주 틀린 곳 (LessonRecord.FrequentLine)
                int tries = r.AttemptCount(r.Viewing.Number);
                if (_attemptTitle != null) _attemptTitle.text = r.Review ? (tries > 0 ? $"교정 횟수 · 시도 {tries}번" : "교정 횟수") : r.followLive ? $"{Ordinal(r.Attempt)} 시도 · 교정 횟수" : $"안무 파트 {Circled(r.Viewing.Number)} · 교정 횟수";
                if (_attemptLine != null) _attemptLine.text = r.Review ? (tries > 0 ? r.FrequentLine(r.Viewing.Number).Replace("자주 틀린 곳: ", "") : "이 파트는 따라 춘 기록이 없어요") : tries > 0 ? r.FrequentLine(r.Viewing.Number).Replace("자주 틀린 곳: ", "") : r.DiffCount > 0 ? $"지금 다른 곳 {r.DiffCount}곳" : "한 번 끝까지 추면 여기에 모여요";
                if (_tkHead != null) _tkHead.style.left = Length.Percent(r.Position / len * 100f);
                if (_tkRange != null) { _tkRange.style.left = Length.Percent(r.LoopFrom / len * 100f); _tkRange.style.width = Length.Percent(Mathf.Max(0f, r.LoopTo - r.LoopFrom) / len * 100f); }
                _tkUnpin?.SetEnabled(_teacher && r.ActivePin != null);
                if (_tkPins != null && _tkPins.childCount != r.Viewing.Pins.Count)
                {
                    _tkPins.Clear();
                    foreach (var p in r.Viewing.Pins) { var d = new VisualElement(); d.AddToClassList("tl__pin"); d.style.left = Length.Percent(p.AtSec / len * 100f); _tkPins.Add(d); }
                }
                foreach (var n in new[] { "tk-back", "tk-play", "tk-fwd", "tk-slow", "tk-prev", "tk-next" }) _root.Q<Button>(n)?.SetEnabled(can);
            }

            // 3D 칸 위 표시: 오른쪽 위 = 다른 곳, 왼쪽 아래 = 무대 상태(짧게), 오른쪽 아래 = 할 일
            bool diffOn = take || _diffLive;
            if (_stageStatus != null)
            {
                bool peer = take || (Connected && link.PeerCount > 0);
                _stageStatus.EnableInClassList("status--none", !diffOn || !peer || !stage.showDiffMarks);
                if (_legendDiff != null) _legendDiff.style.display = stage.showDiffMarks ? DisplayStyle.Flex : DisplayStyle.None;
                if (_legendDiffDot != null) _legendDiffDot.style.display = stage.showDiffMarks ? DisplayStyle.Flex : DisplayStyle.None;
                _stageStatus.EnableInClassList("status--bad", r.DiffCount > 0);
                _stageStatus.EnableInClassList("status--good", r.DiffCount == 0);
                _stageStatus.text = r.DiffCount > 0 ? $"다른 곳 {r.DiffCount}곳" : "잘 맞아요";
            }
            bool pinShown = take && !r.Playing && r.ActivePin != null;
            string lessonLine = stage.LessonLine;
            if (_stageBadge != null && lessonLine.Length > 0) _stageBadge.text = lessonLine + (_mirror ? " · 거울" : "");
            else if (_stageBadge != null)
                _stageBadge.text = (take ? $"체크포인트 {r.Viewing.Number} · {r.Loops + 1}번째 바퀴" + (r.Speed < 0.99f ? " · 0.5×" : "") + (r.Playing ? "" : " · 멈춤") : stage.status) + (_mirror ? " · 거울" : "");
            bool follow = take && (r.followLive || r.Solo) && !r.Review;
            if (_legendPeerText != null)
                _legendPeerText.text = follow ? (_teacher ? "수강생 (실시간)" : "강사 (녹화)") : pinShown && _teacher ? "수강생 · 잡아 준 자세" : (_teacher ? "수강생" : "강사") + (take ? " (녹화)" : "");
            if (_legendMeText != null) _legendMeText.text = follow ? (_teacher ? "나 (녹화)" : "나 (실시간)") : pinShown && !_teacher ? "나 · 잡아 준 자세" : take ? "나 (녹화)" : "나";

            // 시도가 끝날 때마다: 자주 틀린 곳을 알려 준다 (수정안 5)
            int attemptsNow = r.AllAttempts.Count;
            if (attemptsNow > _attemptsSeen && take && !r.Review) entry?.Toast($"시도 {r.AllAttempts[attemptsNow - 1].Attempt} 끝 · " + r.FrequentLine(r.Viewing.Number));
            _attemptsSeen = attemptsNow;

            // 수강생 "통과": 빨간 곳 없이 한 바퀴 → 알림 + 목록에 표시
            if (take && !r.Review && !_teacher && r.CleanLoops > _lastClean && r.CleanLoops > 0 && _passed.Add(r.Viewing.Number))
                entry?.Toast("한 바퀴를 빨간색 없이 돌았어요 · 통과!");
            _lastClean = take ? r.CleanLoops : 0;
            if (_stageHint != null)
            {
                string hint = follow
                    ? (r.AttemptDone ? r.FrequentLine(r.Viewing.Number) + " · 재생(Space) = 다음 시도"
                       : r.InPreRoll && r.Playing ? "곧 시작해요…"
                       : _teacher ? (r.Playing ? "멈추면(Space) 양쪽 화면이 같은 순간에 멈춰요 · 뒤(B) · 옆(S)으로 돌려 보여 주세요" : "멈춘 자세에 수강생이 몸을 맞춰 봐요 · 재생(Space) = 이어서")
                                  : (r.Playing ? "강사 녹화(핑크)를 따라 춰요" + (stage.showDiffMarks ? " · 빨간 곳이 강사와 다른 곳" : "") : "멈춘 강사 자세에 내 몸을 맞춰 보세요"))
                    : take && r.Review ? "복습 · 강사 시범과 그때의 내 동작을 다시 봐요"
                    : take
                    ? (_teacher ? (r.Playing ? "멈추면(Space) 관절을 잡고 끌어서 자세를 잡아 줄 수 있어요" : stage.PinDragging ? "놓으면 핀으로 남아요" : "수강생 팔꿈치 · 손목 · 무릎 · 발목을 잡고 끌어 보세요 → 핀으로 남아요")
                                : (r.Playing ? (pinShown ? "멈추면 강사가 잡아 준 자세가 내 캐릭터에 보여요" : "빨간색이 없어질 때까지 반복해요")
                                   : stage.PinDragging ? "놓으면 핀으로 남아요 · 강사 화면에도 보여요"
                                   : pinShown ? "내 캐릭터 = 잡아 준 자세 · 팔꿈치 · 손목 · 무릎 · 발목을 끌어 고칠 수 있어요" : "내 팔꿈치 · 손목 · 무릎 · 발목을 끌어 \"이렇게요?\" 하고 물어볼 수 있어요"))
                    : !Connected ? "방에 들어가면 상대와 같이 춰요" : link.PeerCount == 0 ? "상대가 들어오면 같이 춰요" : _teacher ? "관절을 누르면 가리켜요" : "";
                _stageHint.text = hint;
                _stageHint.EnableInClassList("hint--none", hint.Length == 0);
            }
            if (_stageFoot != null)
                _stageFoot.text = (can ? "단축키: Space " + (take ? "멈춤 · 재생(끝나면 다음 시도)" : _teacher ? "3·2·1 체크포인트 녹화 · 끝" : "") + " · ← → 2초 · L 실시간 · T 체크포인트 따라 추기 · F/S/B 정면·옆·뒤 · M 거울 · V 마이크 · F10 혼자 연습 · F11 다음 곡  |  드래그 = 돌리기 · 클릭 = 관절 가리키기 · 휠 = 확대" + (take ? (_teacher ? " · 멈춘 채 수강생 관절 끌기 = 핀" : " · 멈춘 채 내 관절 끌기 = 핀") : "")
                                       : "강사가 체크포인트 · 멈춤 · 가리키기를 하면 내 화면도 같이 움직여요  |  M 거울 · V 마이크 · 드래그 = 돌리기 · 휠 = 확대");
            RefreshTakes();
        }

        // 구간 기록(안무 파트 카드): 바뀐 때만 다시 만든다
        void RefreshTakes()
        {
            if (_takeList == null || stage == null) return;
            var r = stage.Record;
            var list = r.Checkpoints;
            int viewing = InTake ? r.Viewing.Number : 0;
            int pins = 0; foreach (var c0 in list) pins += c0.Pins.Count;
            string key = $"{list.Count}|{viewing}|{_passed.Count}|{pins}|{r.IsMarking}|{_teacher}|{r.AllAttempts.Count}";
            if (key == _takesKey) return;
            _takesKey = key;
            _takeList.Clear();
            if (list.Count == 0)
            {
                var empty = new Label(_teacher ? "아직 구간이 없어요 · 라이브에서 '체크포인트 시작'을 눌러 남겨요" : "아직 구간이 없어요 · 강사가 시범을 남기면 여기에 떠요");
                empty.AddToClassList("takes__empty");
                _takeList.Add(empty);
                return;
            }
            string[] tiles = { "tile--rose", "tile--lilac", "tile--peach", "tile--sage" };
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var b = new Button { focusable = false };
                b.AddToClassList("tile"); b.AddToClassList(tiles[i % tiles.Length]); b.AddToClassList("part");
                if (c.Number == viewing) b.AddToClassList("part--on");
                var badge = new VisualElement { pickingMode = PickingMode.Ignore }; badge.AddToClassList("part__badge");
                var bi = new VisualElement(); bi.AddToClassList("cp-badge__icon");
                var bic = new VisualElement(); bic.AddToClassList("ic"); bic.AddToClassList("ic--20"); bic.AddToClassList("ic--white"); bic.AddToClassList("ic-bookmark-check");
                bi.Add(bic); badge.Add(bi); badge.Add(new Label($"안무 파트 {Circled(c.Number)}"));
                var cube = new VisualElement { pickingMode = PickingMode.Ignore }; cube.AddToClassList("part__cube");
                int tries = r.AttemptCount(c.Number);
                string info = r.Review ? $"{Mmss(c.Length)} · 복습" : $"{Mmss(c.Length)} · " + (tries > 0 ? $"시도 {tries}번" : "연습 전") + (c.Pins.Count > 0 ? $" · 핀 {c.Pins.Count}" : "") + (!_teacher && _passed.Contains(c.Number) ? " · 통과" : "");
                var when = new Label(info) { pickingMode = PickingMode.Ignore }; when.AddToClassList("part__when");
                var play = new VisualElement { pickingMode = PickingMode.Ignore }; play.AddToClassList("part__play");
                var pi = new VisualElement(); pi.AddToClassList("ic"); pi.AddToClassList("ic--20"); pi.AddToClassList("ic--white"); pi.AddToClassList("ic-play");
                play.Add(pi);
                b.Add(cube); b.Add(badge); b.Add(when); b.Add(play);
                int number = c.Number;
                b.clicked += () =>
                {
                    if (!CanControl) { entry?.Toast("강사가 재생하면 같이 볼 수 있어요"); return; }
                    OpenTake(number);
                    if (InTake) entry?.ShowScreen("lesson");
                };
                _takeList.Add(b);
            }
        }

        static string Clock(float sec) { int s = Mathf.Max(0, Mathf.FloorToInt(sec)); return $"{s / 60:00}:{s % 60:00}"; }

        // ───────────────────────── 화면 · 무대 그림 ─────────────────────────

        void OnScreenShown(string screen)
        {
            if (screen == "lesson") _lesson.schedule.Execute(() => { if (!(_root.panel?.focusController?.focusedElement is TextField)) _lesson.Focus(); });
            if (screen == "login" || screen == "home" || screen == "code" || screen == "make") EndPractice();   // 연습실 흐름을 벗어났다
            if (screen == "settings") RefreshAccount();
            if (stage == null) return;
            _active = screen == "lesson" ? _stageRender : screen == "preview" ? _charRender : null;
            stage.SetView(screen == "lesson" ? _lessonView : LessonStage.View.MineOnly);
            Bind();
        }

        /// <summary>지금 보이는 칸에 무대 그림을 넣고, 그 칸 안의 드래그 · 휠만 받게 한다</summary>
        void Bind()
        {
            if (stage == null) return;
            if (stage.Orbit != null) stage.Orbit.inputEnabled = _active != null && !_typing && !stage.PinDragging;
            if (_active == null || _active.panel == null) return;
            var wb = _active.worldBound;
            var screen = _active.panel.visualTree.layout;
            if (!(wb.width >= 2f) || !(wb.height >= 2f) || !(screen.width >= 1f) || !(screen.height >= 1f)) return;
            var rect = new Rect(wb.x / screen.width, 1f - wb.yMax / screen.height, wb.width / screen.width, wb.height / screen.height);
            stage.Resize(Mathf.RoundToInt(rect.width * Screen.width), Mathf.RoundToInt(rect.height * Screen.height));
            stage.SetViewport(rect);
            _boundRect = rect;
            if (_boundTexture != stage.Texture || _active.style.backgroundImage.value.renderTexture != stage.Texture)
            {
                _boundTexture = stage.Texture;
                _active.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_boundTexture));
            }
            var other = _active == _stageRender ? _charRender : _stageRender;
            if (other != null) other.style.backgroundImage = StyleKeyword.None;
        }

        void SetAngle(int which)
        {
            _angle = which;
            if (stage != null) stage.ViewFrom(which == 1 ? 90f : which == 2 ? 180f : 0f);   // 정면 · 옆 · 뒤 (나란히 보기의 두 칸 모두)
            RefreshButtons();
        }

        void SetChatBig(bool big) => OpenPop(big ? "chat" : "");
        void SetVideoBig(bool big) { _videoBig = false; }   // 예전 "영상 크게"는 ⇅ 자리 바꾸기로 바뀌었다

        // 거울 모드: 나와 상대 캐릭터를 같이 뒤집는다. 가리킨 관절 번호는 자료 기준이라 그대로 맞는다
        void SetMirror(bool on)
        {
            _mirror = on;
            if (stage != null)
            {
                if (stage.myAvatar != null) stage.myAvatar.mirror = on;
                if (stage.peerAvatar != null) stage.peerAvatar.mirror = on;
            }
            PlayerPrefs.SetInt(KeyMirror, on ? 1 : 0);
            RefreshButtons();
        }

        void SetLessonView(LessonStage.View v)
        {
            _lessonView = v;
            if (stage != null && _active == _stageRender) stage.SetView(v);
            RefreshButtons();
        }

        void SetRole(bool teacher)
        {
            _teacher = teacher;
            if (stage != null) stage.SetRole(teacher);
            if (stage != null && stage.Record != null) stage.Record.teacher = teacher;
            entry?.SetRole(teacher);
            if (!ExhibitMode.On) PlayerPrefs.SetInt(KeyTeacher, teacher ? 1 : 0);
            // 범례 점: 강사 = 핑크, 수강생 = 라임
            foreach (var (dot, pink) in new[] { (_legendMe, teacher), (_legendPeerDot, !teacher) })
            {
                if (dot == null) continue;
                dot.EnableInClassList("dot--gray", false);
                dot.EnableInClassList("dot--pink", pink);
                dot.EnableInClassList("dot--lime", !pink);
            }
            if (!teacher) { SetCpPop(false); CloseSaved(); }
            if (_viewPeer != null) _viewPeer.text = teacher ? "수강생만" : "강사만";
            _takesKey = "";
            RefreshButtons();
        }

        void SetSource(bool dance)
        {
            _dance = dance;
            if (stage != null) { if (dance) stage.UseDance(); else stage.UseMocap(); }
            RefreshButtons();
        }

        void RefreshAccount()
        {
            // 방 밖에서는 계정 역할(가입할 때 고름)을 따른다. 역할 없는 예전 계정은 지난번 그대로
            var acc = AppServerClient.LoggedIn ? AppServerClient.IsInstructor : null;
            if (!InRoom && !(entry != null && entry.PracticeMode) && acc.HasValue && acc.Value != _teacher) SetRole(acc.Value);
            string kind = acc == true ? "강사 계정이에요. " : acc == false ? "수강생 계정이에요. " : "";
            if (_setUser != null) _setUser.text = AppServerClient.LoggedIn ? $"아이디: {AppServerClient.Username}" : "로그인 안 함";
            if (_setRole != null) _setRole.text = kind + (InRoom ? $"지금은 {(_teacher ? "강사" : "수강생")}로 방에 들어와 있어요. " : "")
                + (acc == false ? "강사에게 받은 방 코드로 들어가요." : "내가 만든 방에서는 강사, 남의 방에 코드로 들어가면 수강생이에요.");
        }

        static void Switch(Button sw, bool on) => sw?.EnableInClassList("sw--off", !on);
        static void On(Button b, bool on) => b?.EnableInClassList("seg__item--on", on);

        void RefreshButtons()
        {
            On(_viewOverlay, _lessonView == LessonStage.View.Overlay);
            On(_viewSide, _lessonView == LessonStage.View.SideBySide);
            On(_viewMine, _lessonView == LessonStage.View.MineOnly);
            On(_viewPeer, _lessonView == LessonStage.View.PeerOnly);
            On(_angleFront, _angle == 0); On(_angleSide, _angle == 1); On(_angleTop, _angle == 2);
            On(_srcMocap, !_dance); On(_srcDance, _dance);
            Switch(_mirrorBtn, _mirror);
            Switch(_diffBtn, _diffLive);
            if (_legendPeerText != null) _legendPeerText.text = _teacher ? "수강생" : "강사";
            if (_myName != null) _myName.text = _teacher ? "강사 · 나" : "수강생 · 나";
            _root.Q<Button>("btn-music")?.EnableInClassList("callbar__btn--on", _musicOpen);
            _root.Q<Button>("btn-chat")?.EnableInClassList("callbar__btn--on", _chatBig);
            _root.Q<Button>("btn-settings")?.EnableInClassList("callbar__btn--on", _settingsOpen);
            var music = stage != null ? stage.Music : null;
            Switch(_musicMute, music != null && !music.mute);
            if (_musicName != null) _musicName.text = music == null ? "음악 없음" : music.Name.Length > 0 ? music.Name : music.status;
            Switch(_preMic, _mic); Switch(_preCam, _cam); Switch(_preRec, _rec);
            Switch(_setRec, _rec); Switch(_setServer, _serverSave); Switch(_setLock, _lock);
            _root.Q("cam-off")?.EnableInClassList("waitbox--on", !_cam);
            bool inRoom = InRoom;
            bool micOn = inRoom ? link.MicOn : _mic, camOn = inRoom ? link.CamOn : _cam;
            _btnMic?.EnableInClassList("round--off", !micOn);
            _btnCam?.EnableInClassList("round--off", !camOn);
            // 끄고 들어왔어도 방 안에서 켤 수 있다 (입장 전 마이크 · 카메라 단추는 새 디자인에서 숨김, #242)
            _btnMic?.SetEnabled(true);
            _btnCam?.SetEnabled(true);
            _myMicTag?.EnableInClassList("call__mymic--on", inRoom && link.HasMic && !link.MicOn);
            _myVideo?.EnableInClassList("call__me--off", inRoom && link.HasCam && !link.CamOn);
            _preRec?.SetEnabled(!inRoom); _setRec?.SetEnabled(!inRoom); _setServer?.SetEnabled(!inRoom);
            _preMic?.SetEnabled(!inRoom); _preCam?.SetEnabled(!inRoom);
        }

        // ───────────────────────── 채팅 ─────────────────────────
        // 한글 입력(IME): Enter 순간 마지막 글자가 아직 조합 중일 수 있다 → 칸에서 커서를 빼서 조합을 끝내고, 잠깐 뒤에 보내고 비운다 (12/3)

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
            if (text.Length == 0 || !link.IsConnected) { RefocusChat(); return; }
            if (!link.SendChat(text)) { AddChatInfo("보내지 못했어요. 다시 해 주세요"); RefocusChat(); return; }
            AddChatMessage(link.MyName + " (나)", text, true, _teacher);
            _chatText.SetValueWithoutNotify("");
            RefreshChatHint();
            RefocusChat();
        }

        void RefreshChatHint() => SetChatHint(_chatText != null && string.IsNullOrEmpty(_chatText.value));
        void SetChatHint(bool show) { if (_chatHint != null) _chatHint.style.display = show ? DisplayStyle.Flex : DisplayStyle.None; }

        void RefocusChat()
        {
            _chatText.Focus();
            _chatText.schedule.Execute(() => _chatText.SelectRange(_chatText.value.Length, _chatText.value.Length));
        }

        // 채팅 칸에 글을 쓰는 동안은 3D 무대의 키보드 단축키(R · ↑↓ · Space · ← → · F8)를 끈다
        void GuardKeys()
        {
            if (stage == null) return;
            var focused = _root.panel?.focusController?.focusedElement as VisualElement;
            bool typing = focused is TextField || (focused != null && focused.GetFirstAncestorOfType<TextField>() != null);
            bool lesson = entry != null && entry.Current == "lesson";
            if (stage.Dance != null) stage.Dance.keys = !typing && !lesson;   // 레슨 룸에서는 Space · ← → 를 화면 단축키로 쓴다
            stage.devKeys = !typing && !lesson;
            if (typing == _typing) return;
            _typing = typing;
            if (stage.Orbit != null) stage.Orbit.inputEnabled = !typing && _active != null && !stage.PinDragging;
        }

        void PollChat()
        {
            if (link == null) return;
            while (link.TryTakeChat(out var name, out var text)) AddChatMessage(name, text, false, !_teacher);
        }

        void AddChatMessage(string name, string text, bool me, bool teacher)
        {
            if (_chatList == null) return;
            var card = new VisualElement();
            card.AddToClassList("schat-msg");
            if (me) card.AddToClassList("schat-msg--me");
            var who = Plain(new Label(name)); who.AddToClassList("schat-msg__name");
            if (teacher) who.AddToClassList("schat-msg__name--teacher");
            var body = Plain(new Label(text)); body.AddToClassList("schat-msg__text");
            body.selection.isSelectable = true;
            var time = new Label(DateTime.Now.ToString("HH:mm")); time.AddToClassList("schat-msg__time");
            card.Add(who); card.Add(body); card.Add(time);
            AppendChat(card);
            if (!me && entry != null && (entry.Current != "lesson" || !_chatBig)) entry.Toast($"{name}: {text}");
        }

        // 채팅 글 · 이름은 서식 없이 글자 그대로 (상대가 <size> 같은 태그로 내 화면을 바꾸지 못하게, 12/4)
        static Label Plain(Label label) { label.enableRichText = false; label.parseEscapeSequences = false; return label; }

        void AddChatInfo(string text) { var line = new Label(text); line.AddToClassList("schat-info"); AppendChat(line); }

        void AppendChat(VisualElement item)
        {
            if (_chatList == null) return;
            _chatList.Add(item);
            while (_chatList.contentContainer.childCount > ChatLinesMax) _chatList.contentContainer.RemoveAt(0);
            _chatList.schedule.Execute(() => { var c = _chatList.contentContainer; if (c.childCount > 0) _chatList.ScrollTo(c[c.childCount - 1]); });
        }

        // ───────────────────────── 매 프레임 ─────────────────────────

        void Update()
        {
            PollChat();
            GuardKeys();
            SyncSignal();
            if (Time.unscaledTime >= _nextBar) { _nextBar = Time.unscaledTime + 0.1f; RefreshStage(); }
            if (link != null)
            {
                _peerImage.image = link.RemoteVideo;
                _myImage.image = link.LocalVideo;
            }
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

            bool connected = Connected;
            if (connected != _wasConnected) { _wasConnected = connected; OnRoomChanged(connected); RefreshButtons(); }
            bool inRoom = InRoom;
            if (!inRoom && _wasInRoom && entry != null && entry.Current == "lesson") entry.Toast("방에서 나왔어요");
            _wasInRoom = inRoom;
            if (connected && stage != null)
            {
                if (Time.unscaledTime >= _nextInfo) { _nextInfo = Time.unscaledTime + 2f; link.SendInfo(LessonLiveKit.InfoCharacter, (byte)stage.CharacterIndex); }
                if (link.PeerCharacter >= 0 && link.PeerCharacter != stage.PeerCharacterIndex) stage.SetCharacters(-1, link.PeerCharacter);
                if (!_teacher && link.PeerEnded)
                {
                    link.Leave();
                    _roomCode?.SetEnabled(true);
                    entry?.ShowScreen("home");
                    entry?.Toast("강사가 레슨을 끝냈어요");
                }
            }

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            if (_musicOpen && _musicName != null && stage != null && stage.Music != null)   // 곡을 넣으면 이름이 바로 바뀌게
                _musicName.text = stage.Music.status;
            // ③ 입장 칸
            if (_enterText != null) _enterText.text = inRoom ? "레슨룸으로 돌아가기" : _busy ? "들어가는 중…" : entry != null && entry.PracticeMode ? "연습실 입장" : "레슨룸 입장";
            _enter?.SetEnabled(!_busy);
            _roomCode?.SetEnabled(!inRoom);
            _displayName?.SetEnabled(!inRoom);
            _roomCreate?.SetEnabled(!inRoom && !_busy);

            // 레슨 룸 제목 줄
            if (_roomChip != null) _roomChip.text = inRoom && _joinedCode.Length > 0 ? $"방 {_joinedCode}" : "방에 들어가기 전";
            if (_peerChip != null) _peerChip.text = !inRoom ? "—" : !connected ? link.Status : link.PeerCount == 0 ? "상대 기다리는 중" : $"{(_teacher ? "수강생" : "강사")} {link.PeerName}";
            if (_clock != null) { int t = inRoom ? Mathf.FloorToInt(Time.unscaledTime - _joinedAt) : 0; _clock.text = $"{t / 60:00}:{t % 60:00}"; }
            if (stage != null) RefreshButtons();

            // 영상통화 칸
            bool peer = connected && link.PeerCount > 0;
            if (_peerName != null) _peerName.text = peer ? link.PeerName : _teacher ? "수강생" : "강사";
            int pm = peer ? link.PeerMic : -1, pc = peer ? link.PeerCam : -1;
            if (_peerOff != null)
            {
                string off = !inRoom ? "방에 들어가면 상대 영상이 보여요" : !peer ? "상대가 들어오면 보여요" : pc == 0 ? $"{link.PeerName}님이 영상을 껐어요" : "";
                _peerOff.text = off;
                _peerOff.EnableInClassList("call__off--on", off.Length > 0 && (pc == 0 || link.RemoteVideo == null));
            }
            if (_peerMicTag != null) { _peerMicTag.text = pm == 0 ? "🔇 상대 마이크 꺼짐" : ""; _peerMicTag.EnableInClassList("call__talk--on", pm == 0); }
            if (_silhouette != null) _silhouette.style.display = link != null && link.RemoteVideo != null ? DisplayStyle.None : DisplayStyle.Flex;
            if (_mySilhouette != null) _mySilhouette.style.display = link != null && link.LocalVideo != null && (!inRoom || link.CamOn) ? DisplayStyle.None : DisplayStyle.Flex;

            // 채팅 칸: 방에 들어갔을 때만
            if (_chatState != null) _chatState.text = !connected ? "" : link.PeerCount == 0 ? "상대가 들어오면 전해져요" : $"{link.PeerName}님과";
        }

        // ───────────────────────── 설정 남기기 ─────────────────────────

        void LoadPrefs()
        {
            _teacher = PlayerPrefs.GetInt(KeyTeacher, 0) == 1;
            _dance = PlayerPrefs.GetInt(KeyDance, 0) == 1;
            _cam = PlayerPrefs.GetInt(KeyCamera, 1) == 1;
            _mic = PlayerPrefs.GetInt(KeyMic, 0) == 1;
            _rec = PlayerPrefs.GetInt(KeyRec, 1) == 1;
            _serverSave = PlayerPrefs.GetInt(KeyServerSave, 1) == 1;
            _roomCode?.SetValueWithoutNotify(PlayerPrefs.GetString(KeyCode6, ""));
            _displayName?.SetValueWithoutNotify(PlayerPrefs.GetString(KeyDisplay, ""));
            if (!ExhibitMode.On) return;
            var keys = gameObject.GetComponent<ExhibitKeys>() ?? gameObject.AddComponent<ExhibitKeys>();   // Option+숫자 = 가상 강사 조작
            keys.Say = m => entry?.Toast(m);
            // 전시 모드: 늘 수강생 · 카메라로 춤 · 마이크 끔 · 관람객 동작은 기록하지 않는다
            _teacher = _dance = _mic = _rec = _serverSave = false; _cam = true;
            _roomCode?.SetValueWithoutNotify(""); _displayName?.SetValueWithoutNotify(ExhibitMode.Name);
        }

        void SavePrefs()
        {
            if (ExhibitMode.On) return;
            PlayerPrefs.SetInt(KeyDance, _dance ? 1 : 0);
            PlayerPrefs.SetInt(KeyCamera, _cam ? 1 : 0);
            PlayerPrefs.SetInt(KeyMic, _mic ? 1 : 0);
            PlayerPrefs.SetInt(KeyRec, _rec ? 1 : 0);
            PlayerPrefs.SetInt(KeyServerSave, _serverSave ? 1 : 0);
            if (_roomCode != null) PlayerPrefs.SetString(KeyCode6, _roomCode.value.Trim());
            if (_displayName != null) PlayerPrefs.SetString(KeyDisplay, _displayName.value.Trim());
            PlayerPrefs.Save();
        }
    }
}
