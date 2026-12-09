// ③ 입장 · 레슨 룸 · 설정 화면 (12/4 다시 짬, 기준 = HTML 프로토타입). 모양은 Entry/EntryScreens.uxml + Theme/WeivTheme.uss
//
// ③ 입장: 내 3D(B의 LessonStage, 내 동작만) · 방 코드(강사 = 방 만들기) · 이름 · 마이크 · 영상 · 동작 기록 → "방 입장하기"
//          = 앱 서버 /api/rooms/{code}/join → 역할(방을 만든 계정 = 강사) + LiveKit 입장권 → LessonLiveKit.Join → 레슨 룸
// 레슨 룸 (결정 0020 · 0023)
//   - 실시간: 둘이 춘다. 강사 = "체크포인트 시작 ~ 정지" → 오른쪽 목록. "다른 곳 표시" = 뼈 방향이 다른 곳을 빨갛게 (실시간에서도)
//   - 체크포인트 보기: 그 구간을 되풀이 (나와 상대 모두 녹화 — 멈춤 · 0.5×가 둘 다에). 멈춤 · 2초 · 0.5× · 구간 정하기. 다른 곳은 늘 계산
//     강사가 조작하면 레슨 신호로 수강생 화면도 같이 움직인다 (수강생은 방 안에서 따라가기만)
//   - 3D 칸 클릭 = 관절 가리키기 (강사, 상대 화면에도). 거울 모드 = 내 화면만 좌우 뒤집기
//   - 영상통화: 상대 영상 + 내 영상, 방 안에서 마이크 · 영상 켜고 끄기, 상대가 끈 것도 보인다. ↗ = 영상을 크게
//   - 채팅: 오른쪽 카드. 방 안의 두 사람만, 저장하지 않는다
//   - 수업 기록(동작 기록 켰을 때): 방에 들어가면 LessonRecord.Begin, 나가면 End. "서버에 남기기"가 켜져 있으면 LessonSync로 앱 서버에도
// 설정: 계정 · 역할 · 동작 기록 · 서버에 남기기 · 내 동작(폰 3대 / 영상 춤)
// 단축키 (글 칸 밖에서): Space = 멈춤/재생 (실시간 강사는 체크포인트 시작/정지) · ← → 2초 · L 실시간 · T 체크포인트 보기 · M 거울 · V 마이크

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
        bool _chatBig;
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
            Hook("view-overlay", () => SetLessonView(LessonStage.View.Overlay));
            Hook("view-side", () => SetLessonView(LessonStage.View.SideBySide));
            Hook("view-mine", () => SetLessonView(LessonStage.View.MineOnly));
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
            _tkTrack?.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!CanControl || !InTake || _tkTrack.layout.width <= 0f) return;
                var r = stage.Record;
                r.Seek(Mathf.Clamp01(e.localPosition.x / _tkTrack.layout.width) * r.Viewing.Length);
            });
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
            _myVideo.Add(_myImage);

            // 채팅
            _chatCard = _root.Q("chat-card");
            _chatList = _root.Q<ScrollView>("chat-list");
            _chatText = _root.Q<TextField>("chat-text");
            _chatState = _root.Q<Label>("chat-state");
            _chatHint = _root.Q<Label>("chat-hint");
            Hook("chat-send", SendChatSoon);
            _chatBigBtn = _root.Q<Button>("chat-big");
            Hook("chat-big", () => SetChatBig(!_chatBig));
            // 채팅 카드를 누르면 크게 (크게/작게 단추를 누른 것은 단추가 처리)
            _chatCard?.RegisterCallback<PointerDownEvent>(e =>
            {
                var t = e.target as VisualElement;
                if (_chatBig || (t != null && (t == _chatBigBtn || t.GetFirstAncestorOfType<Button>() == _chatBigBtn))) return;
                SetChatBig(true);
            }, TrickleDown.TrickleDown);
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
            if (entry != null) { entry.ScreenShown += OnScreenShown; entry.LogoutRequested += OnLogout; }
            AppServerClient.Changed += RefreshAccount;
            LoadPrefs();
        }

        void OnDisable()
        {
            if (entry != null) { entry.ScreenShown -= OnScreenShown; entry.LogoutRequested -= OnLogout; }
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
            _message.text = "방 만드는 중…";
            StartCoroutine(AppServerClient.CreateRoom(r =>
            {
                _busy = false;
                if (!r.Ok) { _message.text = r.Error; if (!AppServerClient.LoggedIn) entry?.ShowScreen("login"); return; }
                _roomCode.value = r.Data.code;
                _message.text = $"방 코드 {r.Data.code} — 수강생에게 알려 주고 '방 입장하기'를 누르세요";
                SavePrefs();
            }));
        }

        void OnEnterClicked()
        {
            if (link == null) { _message.text = "LiveKit 연결 부품(LessonLiveKit)이 없어요"; return; }
            if (InRoom) { entry?.ShowScreen("lesson"); return; }   // 이미 방 안 = 레슨 룸으로
            if (_busy) return;
            if (!AppServerClient.LoggedIn) { entry?.ShowScreen("login"); return; }
            StartCoroutine(JoinWithLogin());
        }

        IEnumerator JoinWithLogin()
        {
            string code = _roomCode.value.Trim();
            string name = _displayName.value.Trim();
            if (code.Length != 6 || !int.TryParse(code, out _)) { _message.text = "방 코드 6자리 숫자를 넣어 주세요 (강사는 '방 만들기')"; yield break; }
            if (name.Length == 0) { _message.text = "화면에 보일 이름을 넣어 주세요"; yield break; }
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
            link.publishMicrophone = _mic;
            link.sendPose = !(entry != null && entry.WithoutPhones);   // 폰 없이 = 내 3D는 보내지 않는다
            link.Join(data.serverUrl, data.token);
            _message.text = "";
            entry?.ShowScreen("lesson");
            entry?.Toast($"방 {data.code}에 {(_teacher ? "강사" : "수강생")}로 들어왔어요");
        }

        void Leave()
        {
            if (link != null && link.IsInRoom) link.Leave();
            entry?.ShowScreen("preview");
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
            }
        }

        // ───────────────────────── 레슨 룸: 실시간 · 체크포인트 ─────────────────────────

        void GoLive()
        {
            if (!CanControl) return;
            if (InTake) stage.CloseCheckpoint();
            if (!stage.IsLive) stage.GoLive();
        }

        // number = 0 → 가장 최근 체크포인트
        void OpenTake(int number)
        {
            if (!CanControl || stage == null) return;
            var list = stage.Record.Checkpoints;
            if (list.Count == 0) { entry?.Toast(_teacher ? "체크포인트가 아직 없어요 · '체크포인트 시작'으로 남겨요" : "강사가 체크포인트를 남기면 볼 수 있어요"); return; }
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

        void ToggleMark()
        {
            if (!_teacher || stage == null) return;
            var r = stage.Record;
            if (InTake) { entry?.Toast("체크포인트를 보는 중에는 남길 수 없어요 · 실시간으로 돌아가요"); return; }
            if (!r.IsRecording) { entry?.Toast("동작 기록이 꺼져 있어요 · 설정에서 켜고 방에 다시 들어와요"); return; }
            if (r.IsMarking)
            {
                var c = r.StopCheckpoint();
                entry?.Toast(c != null ? $"체크포인트 {c.Number} 남김 · {c.Length:0.0}초" : $"너무 짧아요 ({r.minCheckpointSec:0}초 이상)");
            }
            else r.StartCheckpoint();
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
                case KeyCode.F10:   // 혼자 연습 (전시 체험, 수정안 5): 강사가 남긴 가장 최근 체크포인트를 혼자 따라 춘다
                    if (stage == null || Connected) { entry?.Toast("방에 들어가 있을 때는 혼자 연습을 못 켜요"); break; }
                    if (stage.Record.Solo) { stage.StopSolo(); entry?.Toast("혼자 연습 끝"); }
                    else entry?.Toast(stage.StartSolo() ? "혼자 연습 · Space = 시작 · 끝나면 Space = 다음 시도 · T = 다음 체크포인트" : "혼자 연습: " + stage.Record.status);
                    break;
                case KeyCode.F11: if (stage != null && stage.Music != null) { stage.Music.Next(); entry?.Toast("다음 곡을 읽어요"); } break;
                case KeyCode.V: if (link != null && link.HasMic) link.SetMicOn(!link.MicOn); break;
                case KeyCode.Escape: if (_videoBig) SetVideoBig(false); else if (_chatBig) SetChatBig(false); break;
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
            _liveCtl?.EnableInClassList("ctrl__group--hidden", take);
            _takeCtl?.EnableInClassList("ctrl__group--hidden", !take);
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
                _stageTitle.text = take ? (r.followLive ? $"체크포인트 {r.Viewing.Number} 따라 추기 · 강사 녹화 + {(_teacher ? "수강생" : "나")} 실시간 · 시도 {r.Attempt}" : $"체크포인트 {r.Viewing.Number} 보기 · {(_teacher ? "수강생" : "강사 시범")} + 나 · 둘 다 녹화")
                    : r.IsMarking ? $"● 실시간 · 체크포인트 {r.MarkingNumber} 녹화 중" : r.IsCountingDown ? $"● 실시간 · {Mathf.CeilToInt(r.CountdownLeft)}…" : "● 실시간";

            // 체크포인트 보기 막대
            if (take)
            {
                float len = Mathf.Max(r.Viewing.Length, 0.01f);
                _tkPlay.text = r.Playing ? "멈춤" : "재생";
                _tkSlow?.EnableInClassList("ctrl__btn--on", r.Speed < 0.99f);
                if (_tkTime != null) _tkTime.text = $"{r.Position:0.0} / {len:0.0}초";
                if (_tkHead != null) _tkHead.style.left = Length.Percent(r.Position / len * 100f);
                if (_tkRange != null) { _tkRange.style.left = Length.Percent(r.LoopFrom / len * 100f); _tkRange.style.width = Length.Percent(Mathf.Max(0f, r.LoopTo - r.LoopFrom) / len * 100f); }
                _tkUnpin?.SetEnabled(_teacher && r.ActivePin != null);
                if (_tkPins != null && _tkPins.childCount != r.Viewing.Pins.Count)
                {
                    _tkPins.Clear();
                    foreach (var p in r.Viewing.Pins) { var d = new VisualElement(); d.AddToClassList("tl__pin"); d.style.left = Length.Percent(p.AtSec / len * 100f); _tkPins.Add(d); }
                }
                foreach (var n in new[] { "tk-back", "tk-play", "tk-fwd", "tk-slow", "tk-in", "tk-out", "tk-all" }) _root.Q<Button>(n)?.SetEnabled(can);
            }

            // 3D 칸 위 표시: 오른쪽 위 = 다른 곳, 왼쪽 아래 = 무대 상태(짧게), 오른쪽 아래 = 할 일
            bool diffOn = take || _diffLive;
            if (_stageStatus != null)
            {
                bool peer = take || (Connected && link.PeerCount > 0);
                _stageStatus.EnableInClassList("status--none", !diffOn || !peer);
                _stageStatus.EnableInClassList("status--bad", r.DiffCount > 0);
                _stageStatus.EnableInClassList("status--good", r.DiffCount == 0);
                _stageStatus.text = r.DiffCount > 0 ? $"다른 곳 {r.DiffCount}곳" : "잘 맞아요";
            }
            bool pinShown = take && !r.Playing && r.ActivePin != null;
            string lessonLine = stage.LessonLine;
            if (_stageBadge != null && lessonLine.Length > 0) _stageBadge.text = lessonLine + (_mirror ? " · 거울" : "");
            else if (_stageBadge != null)
                _stageBadge.text = (take ? $"체크포인트 {r.Viewing.Number} · {r.Loops + 1}번째 바퀴" + (r.Speed < 0.99f ? " · 0.5×" : "") + (r.Playing ? "" : " · 멈춤") : stage.status) + (_mirror ? " · 거울" : "");
            bool follow = take && r.followLive;
            if (_legendPeerText != null)
                _legendPeerText.text = follow ? (_teacher ? "수강생 (실시간)" : "강사 (녹화)") : pinShown && _teacher ? "수강생 · 잡아 준 자세" : (_teacher ? "수강생" : "강사") + (take ? " (녹화)" : "");
            if (_legendMeText != null) _legendMeText.text = follow ? (_teacher ? "나 (녹화)" : "나 (실시간)") : pinShown && !_teacher ? "나 · 잡아 준 자세" : take ? "나 (녹화)" : "나";

            // 시도가 끝날 때마다: 자주 틀린 곳을 알려 준다 (수정안 5)
            int attemptsNow = r.AllAttempts.Count;
            if (attemptsNow > _attemptsSeen && take) entry?.Toast($"시도 {r.AllAttempts[attemptsNow - 1].Attempt} 끝 · " + r.FrequentLine(r.Viewing.Number));
            _attemptsSeen = attemptsNow;

            // 수강생 "통과": 빨간 곳 없이 한 바퀴 → 알림 + 목록에 표시
            if (take && !_teacher && r.CleanLoops > _lastClean && r.CleanLoops > 0 && _passed.Add(r.Viewing.Number))
                entry?.Toast("한 바퀴를 빨간색 없이 돌았어요 · 통과!");
            _lastClean = take ? r.CleanLoops : 0;
            if (_stageHint != null)
            {
                string hint = follow
                    ? (r.AttemptDone ? r.FrequentLine(r.Viewing.Number) + " · 재생(Space) = 다음 시도"
                       : r.InPreRoll && r.Playing ? "곧 시작해요…"
                       : _teacher ? (r.Playing ? "멈추면(Space) 양쪽 화면이 같은 순간에 멈춰요 · 뒤(B) · 옆(S)으로 돌려 보여 주세요" : "멈춘 자세에 수강생이 몸을 맞춰 봐요 · 재생(Space) = 이어서")
                                  : (r.Playing ? "강사 녹화(회색)를 따라 춰요 · 빨간 곳이 강사와 다른 곳" : "멈춘 강사 자세에 내 몸을 맞춰 보세요"))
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

        // 체크포인트 목록: 바뀐 때만 다시 만든다
        void RefreshTakes()
        {
            if (_takeList == null || stage == null) return;
            var r = stage.Record;
            var list = r.Checkpoints;
            int viewing = InTake ? r.Viewing.Number : 0;
            int pins = 0; foreach (var c0 in list) pins += c0.Pins.Count;
            string key = $"{list.Count}|{viewing}|{_passed.Count}|{pins}|{r.IsMarking}|{_teacher}";
            if (_takeCount != null) _takeCount.text = list.Count > 0 ? $"{list.Count}개" : "";
            if (key == _takesKey) return;
            _takesKey = key;
            _takeList.Clear();
            if (list.Count == 0)
            {
                var empty = new Label(_teacher ? "아직 없어요 · 실시간에서 '체크포인트 시작'을 눌러 남겨요" : "아직 없어요 · 강사가 남기면 여기에 떠요");
                empty.AddToClassList("takes__empty");
                _takeList.Add(empty);
                return;
            }
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                var b = new Button { focusable = false };
                b.AddToClassList("take");
                if (c.Number == viewing) b.AddToClassList("take--on");
                var star = new Label(c.Number.ToString()); star.AddToClassList("take__star");
                if (c.Number == viewing) star.AddToClassList("take__star--on");
                var text = new VisualElement();
                var name = new Label($"체크포인트 {c.Number}"); name.AddToClassList("bold");
                var when = new Label($"{Clock(c.StartSec)} · {c.Length:0.0}초" + (c.Number == viewing ? " · 보는 중" : "")); when.AddToClassList("take__when");
                text.Add(name); text.Add(when);
                var tags = new VisualElement(); tags.AddToClassList("take__tags");
                if (c.Pins.Count > 0) { var pt = new Label($"핀 {c.Pins.Count}"); pt.AddToClassList("take__tag"); tags.Add(pt); }
                if (!_teacher)
                {
                    bool ok = _passed.Contains(c.Number);
                    var t = new Label(ok ? "통과" : "연습 전"); t.AddToClassList("take__tag");
                    if (ok) t.AddToClassList("take__tag--good");
                    tags.Add(t);
                }
                b.Add(star); b.Add(text); b.Add(tags);
                int number = c.Number;
                b.clicked += () => { if (InTake && stage.Record.Viewing.Number == number) GoLive(); else OpenTake(number); };
                b.SetEnabled(CanControl);
                _takeList.Add(b);
            }
        }

        static string Clock(float sec) { int s = Mathf.Max(0, Mathf.FloorToInt(sec)); return $"{s / 60:00}:{s % 60:00}"; }

        // ───────────────────────── 화면 · 무대 그림 ─────────────────────────

        void OnScreenShown(string screen)
        {
            if (screen == "lesson") _lesson.schedule.Execute(() => { if (!(_root.panel?.focusController?.focusedElement is TextField)) _lesson.Focus(); });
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
            var orbit = stage != null ? stage.Orbit : null;
            if (orbit != null)
            {
                orbit.ResetView();
                if (which == 1 && orbit.rotateSpeed > 0f) orbit.Rotate(90f / orbit.rotateSpeed, 0f);
                if (which == 2 && orbit.rotateSpeed > 0f) orbit.Rotate(180f / orbit.rotateSpeed, 0f);   // 뒤에서 보기 (수정안 5: 정면 · 옆 · 뒤)
            }
            RefreshButtons();
        }

        // 채팅 크게: 영상은 작게, 체크포인트 목록은 숨긴다. 영상 크게와는 같이 켜지지 않는다
        void SetChatBig(bool big)
        {
            _chatBig = big;
            if (big && _videoBig) { _videoBig = false; _body?.RemoveFromClassList("room--video"); }
            _body?.EnableInClassList("room--chat", big);
            RefreshButtons();
        }

        void SetVideoBig(bool big)
        {
            _videoBig = big;
            if (big && _chatBig) { _chatBig = false; _body?.RemoveFromClassList("room--chat"); }
            _body?.EnableInClassList("room--video", big);
            RefreshButtons();
        }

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
            PlayerPrefs.SetInt(KeyTeacher, teacher ? 1 : 0);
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
            if (!InRoom && acc.HasValue && acc.Value != _teacher) SetRole(acc.Value);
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
            On(_angleFront, _angle == 0); On(_angleSide, _angle == 1); On(_angleTop, _angle == 2);
            On(_srcMocap, !_dance); On(_srcDance, _dance);
            if (_mirrorBtn != null) { _mirrorBtn.text = _mirror ? "⇋ 거울 모드 켜짐" : "⇋ 거울 모드 꺼짐"; _mirrorBtn.EnableInClassList("mirror--on", _mirror); }
            _diffBtn?.EnableInClassList("ctrl__btn--on", _diffLive);
            if (_legendPeerText != null) _legendPeerText.text = _teacher ? "수강생" : "강사";
            if (_chatBigBtn != null) { _chatBigBtn.text = _chatBig ? "↙ 작게" : "↗ 크게"; _chatBigBtn.EnableInClassList("vbig--on", _chatBig); }
            if (_vbig != null) { _vbig.text = _videoBig ? "↙ 작게 보기" : "↗ 크게 보기"; _vbig.EnableInClassList("vbig--on", _videoBig); }
            Switch(_preMic, _mic); Switch(_preCam, _cam); Switch(_preRec, _rec);
            Switch(_setRec, _rec); Switch(_setServer, _serverSave); Switch(_setLock, _lock);
            _root.Q("cam-off")?.EnableInClassList("waitbox--on", !_cam);
            bool inRoom = InRoom;
            bool micOn = inRoom ? link.MicOn : _mic, camOn = inRoom ? link.CamOn : _cam;
            _btnMic?.EnableInClassList("round--off", !micOn);
            _btnCam?.EnableInClassList("round--off", !camOn);
            _btnMic?.SetEnabled(!inRoom || link.HasMic);
            _btnCam?.SetEnabled(!inRoom || link.HasCam);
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
            if (!me && entry != null && entry.Current != "lesson") entry.Toast($"{name}: {text}");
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

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            // ③ 입장 칸
            if (_enterText != null) _enterText.text = inRoom ? "레슨 룸으로 돌아가기" : _busy ? "들어가는 중…" : "방 입장하기";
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
            if (_peerName != null) _peerName.text = peer ? $"{link.PeerName} · 라이브" : $"{(_teacher ? "수강생" : "강사")} · 기다리는 중";
            int pm = peer ? link.PeerMic : -1, pc = peer ? link.PeerCam : -1;
            if (_peerOff != null)
            {
                string off = !inRoom ? "방에 들어가면 상대 영상이 보여요" : !peer ? "상대가 들어오면 보여요" : pc == 0 ? $"{link.PeerName}님이 영상을 껐어요" : "";
                _peerOff.text = off;
                _peerOff.EnableInClassList("call__off--on", off.Length > 0 && (pc == 0 || link.RemoteVideo == null));
            }
            if (_peerMicTag != null) { _peerMicTag.text = pm == 0 ? "🔇 상대 마이크 꺼짐" : ""; _peerMicTag.EnableInClassList("call__talk--on", pm == 0); }
            if (_silhouette != null) _silhouette.style.display = link != null && link.RemoteVideo != null ? DisplayStyle.None : DisplayStyle.Flex;
            if (_myLabel != null) _myLabel.style.display = link != null && link.LocalVideo != null ? DisplayStyle.None : DisplayStyle.Flex;

            // 채팅 칸: 방에 들어갔을 때만
            _chatCard?.EnableInClassList("chat--hidden", !connected);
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
        }

        void SavePrefs()
        {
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
