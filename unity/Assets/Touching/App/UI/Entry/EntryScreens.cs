// 노트북 앱 화면 넘기기 + 입장 흐름 (12/10 다시 짬, 기준 = Figma "시나리오 버전 ui" 데스크톱 · 수강생)
//   로그인 → 오늘은 무엇을 할까요(home) → 초대 코드(code) → QR 연결(connect) → 연결 확인(check)
//   → 준비 · 측정 · 위치 보정(calib, 한 화면이 세 모양) → 입장 미리보기(preview) → 라이브 레슨(lesson) ⇄ 구간 기록(parts)
// 모양은 EntryScreens.uxml + Theme/WeivTheme.uss. 입장 · 레슨룸의 동작은 LessonRoomScreen, 로그인은 LoginScreen
//
// 데이터는 모두 기존 코드에서 읽는다
//   - 노트북 주소 · 연결 코드 · 카메라 상태: PhoneConnectPanel (#116, B 수신기 위)
//   - 카메라 칸의 막대 인형: 카메라가 보낸 2D 관절, 수신기 TryPeek로 보기만. 정면 칸은 정면 영상(FrontVideo, 내 노트북 안에서만 — 결정 0009)
//   - 준비 · 측정 · 위치 보정: B의 CameraCalibrator · CalibrationView 숫자 (#207). 빌드한 앱은 보정 계산(파이썬)이 없어 지난번 위치만 쓴다
//   - 성별(남 · 여) = 3D 캐릭터 고르기 (LessonStage.SetCharacter, 0 = 남 · 1 = 여)
//   - 웹캠 2대는 카메라가 필요한 화면에 있는 동안 자동으로 켠다 (#241)

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Touching.App.Connect;
using Touching.App.Server;
using Touching.Core;
using Touching.Sources;
using Touching.Triangulate;
using Touching.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    [RequireComponent(typeof(UIDocument))]
    public class EntryScreens : MonoBehaviour
    {
        [SerializeField] PhoneConnectPanel connect;
        [Tooltip("예전 방식 (쓰지 않음, 씬 호환용)")]
        [SerializeField] Camera myCharacterCamera;
        [Tooltip("개발용: 카메라 없이도 '다음'을 누를 수 있게")]
        [SerializeField] bool allowWithoutPhones;

        /// <summary>입장 미리보기 화면이 뜰 때 (예전 이름 호환)</summary>
        public event Action EnterLessonRequested;
        /// <summary>화면이 바뀔 때: "login" · "home" · "code" · "connect" · "check" · "calib" · "preview" · "lesson" · "parts"</summary>
        public event Action<string> ScreenShown;
        public event Action LogoutRequested;
        /// <summary>"복습 영상"을 눌렀을 때 (레슨룸이 혼자 연습을 켠다)</summary>
        public event Action ReviewRequested;
        /// <summary>레슨룸 · 구간 기록 화면에서 뒤로 가기를 눌렀을 때 (레슨룸이 처리한다)</summary>
        public event Action BackRequested;
        public string Current { get; private set; } = "login";
        /// <summary>카메라 없이 들어가기를 골랐나 (입장 미리보기에서 내 3D 대신 안내를 보인다)</summary>
        public bool WithoutPhones { get; private set; }
        public bool AllowWithoutPhones => allowWithoutPhones;
        /// <summary>복습 중인가 (레슨룸이 정한다). 복습은 카메라를 쓰지 않는다</summary>
        public bool ReviewMode { get; set; }
        /// <summary>나만의 연습실로 가는 중이거나 안에 있는가 (레슨룸이 정한다). 연결 → 측정 → 미리보기는 레슨과 같고, 마지막에 방 대신 연습실로 간다</summary>
        public bool PracticeMode { get; set; }

        const string KeyGender = "Touching.App.Gender";
        Label _homeNextText;
        static readonly int[] Cams = { 1, 2, 3 };
        static readonly string[] CamNames = { "정면", "왼쪽 뒤", "오른쪽 뒤" };
        static readonly string[] ScreenNames = { "login", "home", "code", "connect", "check", "calib", "preview", "lesson", "parts", "review", "make" };
        static readonly Color Ink = new Color(0.16f, 0.21f, 0.24f);
        static readonly Color Pink = new Color(0.957f, 0.416f, 0.675f);

        VisualElement _root, _app, _back, _brand;
        readonly Dictionary<string, VisualElement> _screens = new Dictionary<string, VisualElement>();
        Label _address, _code, _connectHint, _charHint, _toast, _calibChip, _checkCount, _codeHint;
        readonly Label[] _codeBox = new Label[6];
        TextField _roomCode;
        VisualElement _qr, _preWait;
        Label _qrTitle, _qrDesc;
        Texture2D _qrTex;
        string _qrShown;
        Button _next, _calibNext, _checkNext;
        bool _teacher, _started;
        float _toastUntil;
        readonly bool[] _isWebcam = new bool[3];

        // 준비 · 측정 · 위치 보정
        const float CalibSeconds = 30f;
        VisualElement _calibCard, _calibFill, _calibMap, _calibRing, _mapMe;
        readonly VisualElement[] _mapPill = new VisualElement[3];
        Label _calibTitle, _calibMsg, _calibSeen, _calibCover, _calibNote, _calibBtnText, _calibLeft, _calibPhase, _calibError, _readyCount, _heightShow;
        TextField _calibHeight;
        Button _calibBtn, _calibReuse, _genderM, _genderF;
        CameraCalibrator _calib;
        LessonStage _stage;
        string _calibNoteText = "";
        readonly Label[] _cvStateText = new Label[3], _cvPct = new Label[3];
        readonly VisualElement[] _cvFill = new VisualElement[3], _cvHuman = new VisualElement[3];
        readonly SkeletonView[] _cvSkel = new SkeletonView[3];
        readonly List<CalibrationView.TopCam> _mapCams = new List<CalibrationView.TopCam>();
        readonly List<Vector2> _mapPath = new List<Vector2>();
        string _mapKey = "";
        bool _calibHasExisting, _calibMeasured, _genderApplied;
        string _recFor = "";   // 추천을 마지막으로 고른 측정 결과 파일
        int _calibMode = -1;   // 0 준비 · 1 측정 · 2 위치 보정
        float _calibNextRead, _calibRetryAt, _ringFrac;

        // 연결 확인 카드 · 입장 미리보기의 내 카메라 칸 · 연결된 카메라 목록
        readonly CamUi[] _cards = new CamUi[3];
        CamUi _front;
        readonly Texture[] _video = new Texture[3];
        readonly Image[] _cvVideo = new Image[3];
        readonly List<Label[]> _camLists = new List<Label[]>();
        readonly Frame2D _frame = new Frame2D();
        readonly uint[] _lastSeq = new uint[3];
        readonly bool[] _hasSeq = new bool[3];
        float _nextRefresh;

        struct CamUi
        {
            public Label Status, Info, Hint, LiveText, Title;
            public VisualElement LiveDot, Avatar, DevIcon;
            public SkeletonView Skeleton;
            public Image Video;
        }

        void OnEnable()
        {
            if (connect == null) connect = FindFirstObjectByType<PhoneConnectPanel>();
            if (connect != null)
            {
                connect.ShowOnScreen = false;   // 예전 개발용 IMGUI 화면 대신 이 화면을 쓴다
                connect.CodeChanged += OnCodeChanged;
            }

            _root = GetComponent<UIDocument>().rootVisualElement;
            _app = _root.Q("app-root");
            CaretBlink.Attach(_root);
            if (_root.Q("screen-login") != null && GetComponent<LoginScreen>() == null) gameObject.AddComponent<LoginScreen>();

            _screens.Clear();
            foreach (var n in ScreenNames)
            {
                var s = _root.Q("screen-" + n);
                if (s != null) _screens[n] = s;
            }
            _toast = _root.Q<Label>("toast");
            _back = _root.Q("back");
            _brand = _root.Q("brand");
            Hook("back", Back);
            Hook("top-logout", () => LogoutRequested?.Invoke());
            _homeNextText = _root.Q<Label>("home-next-text");
            Hook("home-next", () => ShowScreen(_teacher ? "make" : "code"));   // 강사 = 레슨 룸 만들기, 수강생 = 초대 코드
            Hook("home-review", () => ReviewRequested?.Invoke());
            ReadWebcams();

            // 초대 코드
            _roomCode = _root.Q<TextField>("room-code");
            _codeHint = _root.Q<Label>("code-hint");
            for (int i = 0; i < 6; i++) _codeBox[i] = _root.Q<Label>($"code-d{i + 1}");
            if (_roomCode != null)
            {
                _roomCode.RegisterValueChangedCallback(e =>
                {
                    string digits = Regex.Replace(e.newValue ?? "", "[^0-9]", "");
                    if (digits != e.newValue) _roomCode.SetValueWithoutNotify(digits);
                    if (_codeHint != null) _codeHint.text = "";
                    RefreshCode();
                });
                _roomCode.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) CodeNext(); }, TrickleDown.TrickleDown);
            }
            Hook("code-next", CodeNext);

            // QR 연결
            _address = _root.Q<Label>("laptop-address");
            _code = _root.Q<Label>("confirm-code");
            _qr = _root.Q("qr-image");
            _qrTitle = _root.Q<Label>("qr-title");
            _qrDesc = _root.Q<Label>("qr-desc");
            _qrShown = null;
            _connectHint = _root.Q<Label>("connect-hint");
            _next = _root.Q<Button>("next");
            Hook("new-code", () => connect?.NewCode());
            Hook("next", () => { WithoutPhones = false; ShowScreen("check"); });
            // 카메라가 없는 노트북(보기만): 연결 · 측정을 건너뛰고 입장 미리보기로 (내 3D는 보내지 않는다)
            Hook("skip-phones", () => { WithoutPhones = true; ShowScreen("preview"); });

            // 연결 확인
            for (int i = 0; i < 3; i++) _cards[i] = BindCam(_root.Q($"cam-{i + 1}"), i);
            _front = BindCam(_root.Q("pv-1"), 0);
            _checkCount = _root.Q<Label>("check-count");
            _checkNext = _root.Q<Button>("check-next");
            Hook("check-next", () => { WithoutPhones = false; ShowScreen("calib"); });
            Hook("check-disconnect", () => { connect?.NewCode(); Toast("연결 코드를 새로 만들었어요 · 휴대폰에서 다시 연결해 주세요"); ShowScreen("connect"); });
            _camLists.Clear();
            BuildCamList(_root.Q("camlist-calib"));
            BuildCamList(_root.Q("camlist-preview"));

            // 준비 · 측정 · 위치 보정
            _calibCard = _root.Q("calib");
            _calibTitle = _root.Q<Label>("calib-title");
            _calibFill = _root.Q("calib-fill");
            _calibMap = _root.Q("calib-map");
            if (_calibMap != null) { _calibMap.generateVisualContent += DrawCalibMap; BuildMapPills(); }
            _calibRing = _root.Q("calib-ring");
            if (_calibRing != null) _calibRing.generateVisualContent += DrawRing;
            _calibMsg = _root.Q<Label>("calib-msg");
            _calibSeen = _root.Q<Label>("calib-seen");
            _calibCover = _root.Q<Label>("calib-cover");
            _calibNote = _root.Q<Label>("calib-note");
            _calibBtnText = _root.Q<Label>("calib-btn-text");
            _calibLeft = _root.Q<Label>("calib-left");
            _calibPhase = _root.Q<Label>("calib-phase");
            _calibError = _root.Q<Label>("calib-error");
            _readyCount = _root.Q<Label>("ready-count");
            _heightShow = _root.Q<Label>("height-show");
            _calibHeight = _root.Q<TextField>("calib-height");
            _calibBtn = _root.Q<Button>("calib-btn");
            _calibReuse = _root.Q<Button>("calib-reuse");
            _calibNext = _root.Q<Button>("calib-next");
            _genderM = _root.Q<Button>("gender-m");
            _genderF = _root.Q<Button>("gender-f");
            if (_calibBtn != null) _calibBtn.clicked += OnCalibClicked;
            Hook("calib-reuse", () => { if (_calib != null && !_calib.Busy && !_calib.UseRecommended()) _calib.ShowExisting(); ShowScreen("preview"); });
            Hook("calib-next", () => ShowScreen("preview"));
            Hook("calib-redo", () => { _calibMeasured = false; _calibNoteText = ""; });
            Hook("height-minus", () => StepHeight(-1));
            Hook("height-plus", () => StepHeight(1));
            Hook("gender-m", () => SetGender(0));
            Hook("gender-f", () => SetGender(1));
            BuildCalibCams(_root.Q("calib-cams"));
            _calib = null; _calibHasExisting = false; _calibRetryAt = 0f; _mapKey = ""; _calibMode = -1; _genderApplied = false;
            SetGender(ExhibitMode.On ? 1 : PlayerPrefs.GetInt(KeyGender, 1), false);   // 처음 = 여자. 전시는 늘 여자에서 시작 (12/17)

            // 입장 미리보기
            _preWait = _root.Q("pre-wait");
            _charHint = _root.Q<Label>("char-hint");
            _calibChip = _root.Q<Label>("calib-chip");

            _started = false;   // 첫 화면은 로그인 자리에서 시작하고, 다른 화면 코드가 다 켜진 뒤(LoginScreen.Start) 전시 모드의 처음 화면으로 간다
            ShowScreen(_screens.ContainsKey("login") ? "login" : "connect");
            _started = true;
            OnCodeChanged(connect != null ? connect.ConfirmCode : "----");
            RefreshCode();
            _nextRefresh = 0;
        }

        void OnDisable()
        {
            if (connect != null) connect.CodeChanged -= OnCodeChanged;
            if (_qrTex != null) { Destroy(_qrTex); _qrTex = null; }
        }

        void Hook(string name, Action onClick)
        {
            var b = _root.Q<Button>(name);
            if (b != null) b.clicked += onClick;
        }

        // 웹캠 보내기 설정(data/webcam.json)의 "--webcam 장치=이름:번호"에서 어느 카메라 번호가 웹캠인지 읽는다. 나머지는 휴대폰
        void ReadWebcams()
        {
            for (int i = 0; i < 3; i++) _isWebcam[i] = false;
            try
            {
                var cfg = WebcamLauncher.Instance.Settings;
                if (cfg == null) return;   // 자동 켜기를 꺼 둬도(손으로 켜도) 어느 번호가 웹캠인지는 같은 설정에서 읽는다
                foreach (Match m in Regex.Matches(cfg.args ?? "", @"--webcam\s+\S*?:(\d)"))
                {
                    int cam = m.Groups[1].Value[0] - '0';
                    if (cam >= 1 && cam <= 3) _isWebcam[cam - 1] = true;
                }
            }
            catch (Exception) { }
        }

        string DevName(int i) => _isWebcam[i] ? "웹캠" : "휴대폰";

        CamUi BindCam(VisualElement card, int i)
        {
            var ui = new CamUi();
            if (card == null) return ui;
            ui.Status = card.Q<Label>("status");
            ui.Info = card.Q<Label>("info");
            ui.Hint = card.Q<Label>("hint");
            ui.Title = card.Q<Label>("title");
            ui.LiveDot = card.Q("live-dot");
            ui.LiveText = card.Q<Label>("live-text");
            ui.DevIcon = card.Q("dev-icon");
            ui.Avatar = card.Q(className: "avatar");
            var view = card.Q("viewport");
            ui.Skeleton = new SkeletonView { LineColor = new Color(Ink.r, Ink.g, Ink.b, 0.9f) };
            ui.Skeleton.AddToClassList("cam-card__skeleton");
            view.Insert(0, ui.Skeleton);
            ui.Video = CamImage(i);   // 영상이 오면 막대 인형 대신 영상을 보여 준다 (웹캠 = 세 대 다, 폰 = 정면만)
            view.Insert(0, ui.Video);
            if (ui.Title != null) ui.Title.text = $"{CamNames[i]} · {DevName(i)}";
            if (ui.DevIcon != null)
            {
                ui.DevIcon.EnableInClassList("ic-webcam", _isWebcam[i]);
                ui.DevIcon.EnableInClassList("ic-smartphone", !_isWebcam[i]);
            }
            return ui;
        }

        /// <summary>카메라 영상 칸. 정면만 거울처럼 뒤집는다 (레슨룸의 내 영상과 같게, #218). 뒤에서 찍는 두 대는 그대로</summary>
        static Image CamImage(int i)
        {
            var img = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            img.AddToClassList("fill");
            if (i == 0) img.style.scale = new Scale(new Vector3(-1f, 1f, 1f));
            return img;
        }

        void BuildCamList(VisualElement box)
        {
            if (box == null) return;
            box.Clear();
            var states = new Label[3];
            for (int i = 0; i < 3; i++)
            {
                var row = new VisualElement(); row.AddToClassList("camrow");
                var iconBox = new VisualElement(); iconBox.AddToClassList("camrow__icon");
                var icon = new VisualElement(); icon.AddToClassList("ic"); icon.AddToClassList("ic--20"); icon.AddToClassList("ic--ink");
                icon.AddToClassList(_isWebcam[i] ? "ic-webcam" : "ic-smartphone");
                iconBox.Add(icon);
                row.Add(iconBox);
                row.Add(L(i == 0 ? "정면 카메라" : $"{CamNames[i]} {DevName(i)}", "camrow__name"));
                states[i] = L("대기", "camrow__state");
                row.Add(states[i]);
                box.Add(row);
            }
            _camLists.Add(states);
        }

        // ───────────────────────── 화면 넘기기 ─────────────────────────

        /// <summary>화면 바꾸기: "login" · "home" · "code" · "connect" · "check" · "calib" · "preview" · "lesson" · "parts"</summary>
        public void ShowScreen(string name)
        {
            if (name == "chat" || name == "settings") name = "lesson";
            // 전시 모드: 로그인 · 처음 화면 자리 = 정해 둔 처음 화면 (방에서 나와도 여기로 = 다음 관람객)
            if (ExhibitMode.On && _started && (name == "login" || name == "home"))
            {
                name = ExhibitMode.Start;
                if (name == "review" && Current != "review") { ReviewRequested?.Invoke(); return; }
            }
            if (!_screens.ContainsKey(name)) name = _screens.ContainsKey("home") ? "home" : "connect";
            bool keepCode = name == "code" && Current == "connect";   // 카메라 연결에서 뒤로 온 것 = 넣은 코드를 남긴다
            foreach (var kv in _screens) kv.Value.EnableInClassList("screen--hidden", kv.Key != name);
            Current = name;
            if (_back != null) _back.style.display = name == "login" || (ExhibitMode.On && name == ExhibitMode.Start) ? DisplayStyle.None : DisplayStyle.Flex;
            if (_brand != null) _brand.style.display = name == "login" || name == "calib" ? DisplayStyle.None : DisplayStyle.Flex;
            if (name == "calib" && (_calib == null || !_calib.Busy)) { _calibMeasured = false; _calibNoteText = ""; }
            // 초대 코드 화면: 빈 칸에서 시작한다 (지난번 코드 6자리가 남아 있으면 칸이 꽉 차서 더 못 친다, 12/10).
            // 뒤로 온 것이면 코드를 남기고 전체를 골라 둔다 → 그대로 다음으로 가거나, 바로 새로 칠 수 있다
            if (name == "code")
            {
                if (!keepCode && _roomCode != null && _roomCode.enabledSelf) _roomCode.value = "";
                RefreshCode();
                _roomCode?.schedule.Execute(() => { _roomCode.Focus(); if (keepCode) _roomCode.SelectAll(); }).ExecuteLater(50);
            }
            if (name == "preview") EnterLessonRequested?.Invoke();
            ScreenShown?.Invoke(Current);
        }

        // 왼쪽 위 뒤로 가기
        void Back()
        {
            switch (Current)
            {
                case "home": LogoutRequested?.Invoke(); break;   // 처음 화면의 뒤로 = 로그아웃하고 로그인 화면으로
                case "code": ShowScreen("home"); break;
                case "make": ShowScreen("home"); break;
                case "connect" when PracticeMode: ReviewRequested?.Invoke(); break;   // 연습실로 가던 길 = 복습 목록으로
                case "connect": ShowScreen(_teacher ? "make" : "code"); break;
                case "check": ShowScreen("connect"); break;
                case "calib":
                    if (_calib != null && _calib.Busy) { _calib.Cancel(); _calibNoteText = ""; }
                    else if (_calibMode == 2) _calibMeasured = false;
                    else ShowScreen("check");
                    break;
                case "preview": ShowScreen(WithoutPhones ? "connect" : "calib"); break;
                case "lesson":
                case "parts":
                case "review": BackRequested?.Invoke(); break;
            }
        }

        /// <summary>역할에 따라 only-teacher / only-student 칸을 바꾼다</summary>
        public void SetRole(bool teacher)
        {
            _teacher = teacher;
            _app?.EnableInClassList("role-teacher", teacher);
            _app?.EnableInClassList("role-student", !teacher);
            if (_homeNextText != null) _homeNextText.text = teacher ? "레슨 룸 만들기" : "레슨 입장";
        }

        /// <summary>화면 아래에 잠깐 뜨는 한 줄</summary>
        public void Toast(string text)
        {
            if (_toast == null) return;
            _toast.text = text;
            _toast.EnableInClassList("toast--on", true);
            _toastUntil = Time.unscaledTime + 2.6f;
        }

        static Label L(string text, string cls) { var l = new Label(text); l.AddToClassList(cls); return l; }

        // ───────────────────────── 초대 코드 ─────────────────────────

        void RefreshCode()
        {
            string v = _roomCode != null ? _roomCode.value ?? "" : "";
            for (int i = 0; i < 6; i++)
            {
                if (_codeBox[i] == null) continue;
                _codeBox[i].text = i < v.Length ? v[i].ToString() : "";
                _codeBox[i].EnableInClassList("code-box--now", i == Mathf.Min(v.Length, 5));
            }
        }

        void CodeNext()
        {
            string v = _roomCode != null ? (_roomCode.value ?? "").Trim() : "";
            if (v.Length != 6) { if (_codeHint != null) _codeHint.text = _teacher ? "초대 코드 6자리를 넣거나 '방 만들기'를 눌러 주세요" : "강사에게 받은 초대 코드 6자리를 넣어 주세요"; return; }
            if (_codeHint != null) _codeHint.text = "";
            ShowScreen("connect");
        }

        // ───────────────────────── 준비 · 측정 · 위치 보정 ─────────────────────────

        void StepHeight(int d)
        {
            if (_calibHeight == null || (_calib != null && _calib.Busy)) return;
            if (!float.TryParse(_calibHeight.value.Trim(), out float h)) h = 170f;
            _calibHeight.value = Mathf.Clamp(Mathf.Round(h) + d, 100f, 220f).ToString("0");
        }

        // 성별 = 3D 캐릭터 (0 남 · 1 여)
        int _gender = 1;
        void SetGender(int g, bool save = true)
        {
            g = g == 1 ? 1 : 0;
            _genderM?.EnableInClassList("seg__item--on", g == 0);
            _genderF?.EnableInClassList("seg__item--on", g == 1);
            _gender = g;
            if (save && !ExhibitMode.On) { PlayerPrefs.SetInt(KeyGender, g); PlayerPrefs.Save(); }
            _genderApplied = false;
        }

        void ApplyGender()
        {
            if (_genderApplied) return;
            if (_stage == null) _stage = FindFirstObjectByType<LessonStage>();
            if (_stage == null) return;
            int g = _gender;
            if (_stage.characters != null && g < _stage.characters.Length && _stage.CharacterIndex != g) _stage.SetCharacters(g, -1);
            _genderApplied = true;
        }

        void OnCalibClicked()
        {
            if (_calib == null) return;
            if (_calib.Busy) { _calib.Cancel(); _calibNoteText = ""; _calibMeasured = false; return; }
            if (!float.TryParse(_calibHeight.value.Trim(), out float h) || h < 100f || h > 220f)
            {
                _calibNoteText = "키를 100~220cm 사이로 넣어 주세요.";
                return;
            }
            _calibNoteText = "";
            _calibMeasured = true;
            _calib.Begin(h, CalibSeconds);   // 안 되면 CameraCalibrator가 Failed + 이유(Message)를 남긴다
        }

        // 준비 그림의 카메라 자리 표시 3개 + "나" (결과에서는 계산된 자리로 옮긴다)
        void BuildMapPills()
        {
            _calibMap.Clear();
            string[] cls = { "map-pill--sage", "map-pill--lilac", "map-pill--peach" };
            for (int i = 0; i < 3; i++)
            {
                var p = new VisualElement { pickingMode = PickingMode.Ignore };
                p.AddToClassList("map-pill"); p.AddToClassList(cls[i]);
                var icon = new VisualElement(); icon.AddToClassList("ic"); icon.AddToClassList("ic--ink");
                icon.AddToClassList(_isWebcam[i] ? "ic-webcam" : "ic-smartphone");
                p.Add(icon);
                p.Add(new Label(i == 0 ? "정면 카메라" : $"{CamNames[i]} · {DevName(i)}"));
                _calibMap.Add(p);
                _mapPill[i] = p;
            }
            _mapMe = new Label("나") { pickingMode = PickingMode.Ignore };
            _mapMe.AddToClassList("map-me");
            _calibMap.Add(_mapMe);
        }

        // 준비 그림에서의 자리 (칸 크기에 대한 비율): 정면 = 아래 가운데, 왼쪽 뒤 = 오른쪽 위, 오른쪽 뒤 = 왼쪽 위 (Figma 그대로)
        static readonly Vector2[] PlanAt = { new Vector2(0.5f, 0.84f), new Vector2(0.69f, 0.185f), new Vector2(0.31f, 0.185f) };
        static readonly Vector2 PlanMe = new Vector2(0.5f, 0.48f);

        // 카메라마다: 이름 · 상태 · 막대 인형(카메라가 본 모습) · 화면 인식 범위
        void BuildCalibCams(VisualElement box)
        {
            if (box == null) return;
            box.Clear();
            int[] order = { 0, 2, 1 };   // 정면 · 오른쪽 뒤 · 왼쪽 뒤
            string[] tile = { "tile--sage", "tile--lilac", "tile--peach" };
            foreach (int i in order)
            {
                var cv = new VisualElement(); cv.AddToClassList("tile"); cv.AddToClassList(tile[i]); cv.AddToClassList("cv");
                var head = new VisualElement(); head.AddToClassList("cv__head");
                head.Add(L(CamNames[i], "bold"));
                _cvStateText[i] = L("대기", "state");
                head.Add(_cvStateText[i]);
                var view = new VisualElement(); view.AddToClassList("cv__view");
                view.style.overflow = Overflow.Hidden;
                _cvVideo[i] = CamImage(i); _cvVideo[i].scaleMode = ScaleMode.ScaleToFit; view.Add(_cvVideo[i]);   // 측정 중에는 잘리지 않게: 전신이 들어오는지 봐야 한다
                _cvHuman[i] = new VisualElement { pickingMode = PickingMode.Ignore }; _cvHuman[i].AddToClassList("cv__human");
                view.Add(_cvHuman[i]);
                _cvSkel[i] = new SkeletonView { LineColor = new Color(Ink.r, Ink.g, Ink.b, 0.9f) }; _cvSkel[i].AddToClassList("cam-card__skeleton");
                view.Add(_cvSkel[i]);
                var row = new VisualElement(); row.AddToClassList("cv__row");
                row.Add(L("화면 인식 범위", "muted")); _cvPct[i] = L("0%", "bold"); row.Add(_cvPct[i]);
                var bar = new VisualElement(); bar.AddToClassList("bar");
                _cvFill[i] = new VisualElement(); _cvFill[i].AddToClassList("bar__fill"); bar.Add(_cvFill[i]);
                cv.Add(head); cv.Add(view); cv.Add(row); cv.Add(bar);
                box.Add(cv);
            }
        }

        void RefreshCalib()
        {
            if (_calibCard == null || Time.unscaledTime < _calibNextRead) return;
            _calibNextRead = Time.unscaledTime + 0.1f;   // 엔진 숫자는 매 프레임 바뀌지만 화면은 0.1초마다면 충분하다
            if (_calib == null)
            {
                _calib = FindFirstObjectByType<CameraCalibrator>();   // PhoneMocap(카메라 3D)이 켜질 때 붙는다
                if (_calib != null) { _calib.showOnScreen = false; _calibHeight.SetValueWithoutNotify(_calib.heightCm.ToString("0")); }
            }
            if (_heightShow != null) _heightShow.text = _calibHeight.value;
            if (_calib == null)
            {
                SetCalibMode(0);
                _calibBtn.SetEnabled(false); _calibReuse?.SetEnabled(false);
                if (_calibNote != null) _calibNote.text = "카메라의 3D가 켜지면 측정할 수 있어요.";
                if (_calibChip != null) _calibChip.text = "";
                return;
            }
            var st = _calib.State;
            if (!_calibHasExisting && st == CameraCalibrator.Step.Idle && Time.unscaledTime >= _calibRetryAt)
            {
                _calibRetryAt = Time.unscaledTime + 2f;
                _calibHasExisting = _calib.ShowExisting();   // PhoneMocap이 늦게 읽을 수 있어 2초마다 다시
                if (_calibHasExisting) _calib.FindRecommended();
            }
            bool canStart = CameraCalibrator.CanMeasure;   // 보정 계산(파이썬)이 있는 컴퓨터에서만 (에디터 · 전시 PC)
            bool busy = _calib.Busy;
            if (st == CameraCalibrator.Step.Failed && _calibMeasured) { _calibMeasured = false; _calibNoteText = "측정하지 못했어요 · " + _calib.Message; }
            int mode = busy ? 1 : _calibMeasured && st == CameraCalibrator.Step.Done ? 2 : 0;
            SetCalibMode(mode);

            _calibBtn.SetEnabled(canStart || busy);
            if (_calibBtnText != null) _calibBtnText.text = busy ? "측정 취소" : "측정 시작 · 30초";
            _calibReuse?.SetEnabled(_calibHasExisting && !busy);
            // 추천 = 같은 날 · 같은 카메라 배치로 잰 것 중 오차가 가장 작은 것 (12/16). 측정이 끝난 화면에서는 방금 것보다 나은 게 있을 때만
            if (mode == 2 && _recFor != _calib.ResultFile) { _recFor = _calib.ResultFile; _calib.FindRecommended(); }
            bool hasRec = _calib.RecommendedFile.Length > 0;
            if (_calibReuse != null)
            {
                _calibReuse.text = !_calibHasExisting && !hasRec ? "지난번 위치가 없어요"
                    : hasRec ? $"{(mode == 2 ? "추천 · 오차가 더 작은 위치 쓰기" : "추천 위치 쓰기")} · {ShortDate(_calib.RecommendedCreated)} · 오차 {_calib.RecommendedErrorPx:0.#}px"
                    : $"지난번 위치 그대로 쓰기 · {ShortDate(_calib.LastCreated)} · 오차 {_calib.ErrorPx:0.#}px";
                string made = hasRec ? _calib.RecommendedCreated : _calib.LastCreated;
                if ((hasRec || _calibHasExisting) && !(made ?? "").StartsWith(System.DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)))
                    _calibReuse.text += " · 오늘 잰 값 아님";   // 카메라를 새로 세웠는데 옛 위치를 쓰면 팔다리가 엉킨다
                _calibReuse.EnableInClassList("when-result", mode == 2 && hasRec && _calib.RecommendedErrorPx < _calib.ErrorPx - 0.05f);
            }
            _calibHeight.SetEnabled(canStart && !busy);

            float goal = Mathf.Max(_calib.seconds, 1f);
            if (mode == 1)
            {
                float left = Mathf.Max(_calib.Remaining, 0f);
                bool ready = st == CameraCalibrator.Step.GetReady, computing = st == CameraCalibrator.Step.Computing;
                if (_calibLeft != null) _calibLeft.text = computing ? "0" : Mathf.CeilToInt(left).ToString();
                if (_calibPhase != null) _calibPhase.text = ready ? "곧 시작해요 · 가운데에 서 주세요" : computing ? "카메라 위치 계산 중…" : $"{goal:0}초 측정 중";
                _ringFrac = computing ? 1f : ready ? 0f : Mathf.Clamp01(1f - left / goal);
                _calibRing?.MarkDirtyRepaint();
                _calibMsg.text = ready ? "준비…" : computing ? "카메라 위치 계산 중…" : "작은 원을 그리며 걷고 · 팔을 크게 움직여 주세요";
                _calibFill.style.width = Length.Percent((computing ? 1f : Mathf.Clamp01(_calib.SeenAllSeconds / goal)) * 100f);
                if (_calibSeen != null) _calibSeen.text = $"{_calib.SeenAllSeconds:0}초 / {goal:0}초";
                if (_calibCover != null) _calibCover.text = $"평균 인식 범위 {_calib.Coverage * 100f:0}%";
                RefreshCalibCams();
            }
            else RefreshCalibMap(mode == 2);

            if (_calibError != null)
                _calibError.text = _calib.ErrorPx >= 0f ? $"오차 {_calib.ErrorPx:0.#}px · {(_calib.ErrorPx > 20f ? "커요, 다시 맞추기를 권해요" : _calib.ErrorPx < 10f ? "좋음" : "보통")}" : "측정 완료";
            if (_calibNote != null)
                _calibNote.text = mode == 1 ? "측정하는 동안 카메라 이동 금지"
                    : _calibNoteText.Length > 0 ? _calibNoteText
                    : mode == 2 ? (_calib.PathReady && _calib.WalkPath.Count > 0 ? "분홍 선 = 걸은 길" : "")
                    : !canStart ? (_calibHasExisting ? "빌드한 앱에서는 지난번 위치를 써요." : "보정 파일도 계산 도구도 없어요 — " + CameraCalibrator.ToolRoot + " 에 .venv와 tools가 있어야 해요.")
                    : _calibHasExisting ? "카메라를 옮겼으면 다시 측정해 주세요." : "위치를 측정하지 않으면 3D가 정확하지 않아요.";
            if (_calibChip != null) _calibChip.text = st == CameraCalibrator.Step.Done ? $"위치 보정 완료 · 오차 {_calib.ErrorPx:0.#}px" : _calibHasExisting ? $"지난번 위치 사용 · {ShortDate(_calib.LastCreated)}" : "";
        }

        void SetCalibMode(int mode)
        {
            if (mode == _calibMode) return;
            _calibMode = mode;
            _calibCard.EnableInClassList("calib--ready", mode == 0);
            _calibCard.EnableInClassList("calib--measure", mode == 1);
            _calibCard.EnableInClassList("calib--result", mode == 2);
            if (_calibTitle != null) _calibTitle.text = mode == 0 ? "준비" : mode == 1 ? "측정" : "위치 보정";
            _mapKey = "";
        }

        static string ShortDate(string created) =>
            string.IsNullOrEmpty(created) ? "만든 때 모름" : created.Length >= 16 ? created.Substring(5, 11).Replace('T', ' ') : created;

        Texture VideoOf(int i) { var fv = FrontVideo.Instance; return fv != null ? fv.TextureOf(Cams[i]) : null; }

        void RefreshCalibCams()
        {
            var receiver = connect != null ? connect.Receiver : null;
            for (int i = 0; i < 3; i++)
            {
                if (_cvStateText[i] == null) continue;
                int cam = Cams[i];
                bool on = _calib.CamConnected(cam), sees = _calib.CamSees(cam);
                _cvStateText[i].text = !on ? "● 연결 안 됨" : sees ? "● 연결" : "● 사람 안 보임";
                _cvStateText[i].EnableInClassList("state--ok", sees);
                _cvStateText[i].EnableInClassList("state--off", !on);
                _cvStateText[i].EnableInClassList("state--warn", on && !sees);
                int cov = _calib.CamCoverage(cam), n = 0;
                for (int k = 0; k < CalibrationView.Bins; k++) if ((cov & (1 << k)) != 0) n++;
                float pct = n * 100f / CalibrationView.Bins;
                _cvPct[i].text = $"{pct:0}%";
                _cvFill[i].style.width = Length.Percent(pct);
                bool pose = on && receiver != null && receiver.TryPeek(cam, _frame);
                if (pose) _cvSkel[i].Set(_frame); else _cvSkel[i].ClearPose();
                var tex = VideoOf(i);
                _cvVideo[i].image = tex;
                _cvSkel[i].style.display = tex != null ? DisplayStyle.None : DisplayStyle.Flex;
                _cvHuman[i].style.display = pose || tex != null ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        // 준비 = 놓는 법 그림 (정해진 자리), 결과 = 계산된 자리 + 걸은 길
        void RefreshCalibMap(bool result)
        {
            if (_calibMap == null) return;
            var r = _calibMap.contentRect;
            var cams = _calib.ResultCams;
            var path = result && _calib.PathReady ? _calib.WalkPath : null;
            bool measured = result && cams.Count > 0;
            string key = $"{measured}|{_calib.ResultFile}|{cams.Count}|{(path != null ? path.Count : -1)}|{r.width:0}|{r.height:0}";
            if (key == _mapKey) return;
            _mapKey = key;
            _mapCams.Clear(); _mapPath.Clear();
            if (measured)
            {
                for (int i = 0; i < cams.Count; i++) _mapCams.Add(cams[i]);
                if (path != null) for (int i = 0; i < path.Count; i++) _mapPath.Add(path[i]);
            }
            for (int i = 0; i < 3; i++)
            {
                if (_mapPill[i] == null) continue;
                Vector2 at = new Vector2(PlanAt[i].x * r.width, PlanAt[i].y * r.height);
                bool show = true;
                if (measured)
                {
                    show = false;
                    foreach (var c in _mapCams) if (c.Cam == Cams[i]) { at = MapPoint(c.Pos, r) - new Vector2(r.x, r.y); show = true; }
                }
                _mapPill[i].style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                _mapPill[i].style.left = at.x; _mapPill[i].style.top = at.y;
            }
            if (_mapMe != null)
            {
                _mapMe.style.display = measured ? DisplayStyle.None : DisplayStyle.Flex;
                _mapMe.style.left = PlanMe.x * r.width; _mapMe.style.top = PlanMe.y * r.height;
            }
            _calibMap.MarkDirtyRepaint();
        }

        // 위에서 본 좌표(미터) → 칸 안의 자리. x = 세계 X(오른쪽), y = 세계 Z. +Z = 정면 카메라 쪽 → y가 클수록 아래로 그려서 정면이 그림 아래에 온다
        Vector2 MapPoint(Vector2 p, Rect r)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            void Grow(Vector2 q) { minX = Mathf.Min(minX, q.x); maxX = Mathf.Max(maxX, q.x); minY = Mathf.Min(minY, q.y); maxY = Mathf.Max(maxY, q.y); }
            foreach (var c in _mapCams) Grow(c.Pos);
            foreach (var q in _mapPath) Grow(q);
            const float padX = 110f, padY = 50f;
            float w = Mathf.Max(maxX - minX, 0.5f), h = Mathf.Max(maxY - minY, 0.5f);
            float scale = Mathf.Min((r.width - padX * 2f) / w, (r.height - padY * 2f) / h);
            float ox = r.x + (r.width - w * scale) * 0.5f, oy = r.y + (r.height - h * scale) * 0.5f;
            return new Vector2(ox + (p.x - minX) * scale, oy + (p.y - minY) * scale);
        }

        void DrawCalibMap(MeshGenerationContext mgc)
        {
            var r = _calibMap.contentRect;
            if (r.width < 10f || r.height < 10f) return;
            var g = mgc.painter2D;
            // 바닥 격자
            g.strokeColor = new Color(0.85f, 0.88f, 0.84f, 1f); g.lineWidth = 1f;
            float gx0 = r.x + r.width * 0.12f, gx1 = r.xMax - r.width * 0.12f, gy0 = r.y + r.height * 0.09f, gy1 = r.yMax - r.height * 0.1f;
            for (int i = 0; i <= 17; i++) { float x = Mathf.Lerp(gx0, gx1, i / 17f); g.BeginPath(); g.MoveTo(new Vector2(x, gy0)); g.LineTo(new Vector2(x, gy1)); g.Stroke(); }
            for (int i = 0; i <= 9; i++) { float y = Mathf.Lerp(gy0, gy1, i / 9f); g.BeginPath(); g.MoveTo(new Vector2(gx0, y)); g.LineTo(new Vector2(gx1, y)); g.Stroke(); }
            if (_mapCams.Count == 0)
            {
                // 준비: 카메라 → 나 방향 선
                var me = new Vector2(r.x + PlanMe.x * r.width, r.y + PlanMe.y * r.height);
                g.strokeColor = new Color(Ink.r, Ink.g, Ink.b, 0.28f); g.lineWidth = 1.5f;
                foreach (var a in PlanAt) { g.BeginPath(); g.MoveTo(new Vector2(r.x + a.x * r.width, r.y + a.y * r.height)); g.LineTo(me); g.Stroke(); }
                return;
            }
            if (_mapPath.Count >= 2)
            {
                g.strokeColor = new Color(Pink.r, Pink.g, Pink.b, 0.85f);
                g.lineWidth = 2f; g.lineJoin = LineJoin.Round;
                g.BeginPath(); g.MoveTo(MapPoint(_mapPath[0], r));
                for (int i = 1; i < _mapPath.Count; i++) g.LineTo(MapPoint(_mapPath[i], r));
                g.Stroke();
            }
            foreach (var c in _mapCams)
            {
                var at = MapPoint(c.Pos, r);
                var f = c.Forward.sqrMagnitude > 1e-6f ? c.Forward.normalized : Vector2.zero;
                g.strokeColor = new Color(Ink.r, Ink.g, Ink.b, 0.45f); g.lineWidth = 2f;
                g.BeginPath(); g.MoveTo(at); g.LineTo(at + f * 70f); g.Stroke();
            }
        }

        // 남은 시간 고리: 회색 바탕 + 지나간 만큼 분홍
        void DrawRing(MeshGenerationContext mgc)
        {
            var r = _calibRing.contentRect;
            if (r.width < 10f) return;
            var g = mgc.painter2D;
            var c = r.center; float rad = Mathf.Min(r.width, r.height) * 0.5f - 5f;
            g.lineWidth = 8f; g.lineCap = LineCap.Round;
            g.strokeColor = new Color(0.957f, 0.957f, 0.945f, 1f);
            g.BeginPath(); g.Arc(c, rad, 0f, 360f); g.Stroke();
            if (_ringFrac <= 0.001f) return;
            g.strokeColor = Pink;
            g.BeginPath(); g.Arc(c, rad, -90f, -90f + 360f * Mathf.Clamp01(_ringFrac)); g.Stroke();
        }

        // ───────────────────────── QR · 카메라 상태 ─────────────────────────

        void ShowQr(string text)
        {
            if (_qr == null || text == _qrShown) return;
            _qrShown = text;
            if (_qrTex != null) { Destroy(_qrTex); _qrTex = null; }
            if (text.Length > 0) _qrTex = QrTexture.Make(text);
            bool ok = _qrTex != null;
            _qr.style.backgroundImage = ok ? new StyleBackground(_qrTex) : new StyleBackground(StyleKeyword.None);
            if (_qrTitle != null) { _qrTitle.text = ok ? "" : "QR을 만들지 못했어요"; _qrTitle.style.display = ok ? DisplayStyle.None : DisplayStyle.Flex; }
            if (_qrDesc != null) _qrDesc.text = ok ? "QR 인식이 안 되면 연결 코드를 입력해 주세요." : "노트북 주소를 찾지 못했어요. 와이파이를 확인해 주세요.";
        }

        void OnCodeChanged(string code) { if (_code != null) _code.text = code; }

        // ───────────────────────── 웹캠 자동 켜기 (#241) ─────────────────────────
        // 카메라가 필요한 화면(QR 연결 · 연결 확인 · 준비/측정 · 입장 미리보기 · 레슨룸)에 있으면 웹캠 보내기 프로그램을 켜고, 나가면 끈다.
        // "카메라 없이 들어가기"를 골랐으면 입장 미리보기 · 레슨룸에서는 켜지 않는다. 설정 = data/webcam.json (WebcamLauncher 머리말)

        /// <summary>지금 카메라가 필요한 화면인가</summary>
        public bool NeedsCameras => Current == "connect" || Current == "check" || Current == "calib"
            || ((Current == "preview" || Current == "lesson" || Current == "parts") && !WithoutPhones && !ReviewMode);
        /// <summary>화면에 보여 줄 웹캠 상태 한 줄</summary>
        public string WebcamLine
        {
            get
            {
                var w = WebcamLauncher.Instance;
                return w.State switch
                {
                    WebcamLauncher.Status.Off => "웹캠 꺼짐",
                    WebcamLauncher.Status.Disabled => "웹캠 자동 켜기 꺼짐",
                    WebcamLauncher.Status.Starting => "웹캠 켜는 중…",
                    WebcamLauncher.Status.Running => "웹캠 켜짐",
                    _ => "웹캠 문제: " + w.Message,
                };
            }
        }
        bool _portBusyShown;
        WebcamLauncher.Status _webcamShown = WebcamLauncher.Status.Off;

        void UpdateWebcams()
        {
            var w = WebcamLauncher.Instance;
            string code = connect != null && connect.RequireHello ? connect.ConfirmCode : "";
            w.Want(NeedsCameras, code);
            if (NeedsCameras) FrontVideo.Ensure();   // 정면 영상(TCP 9871)을 미리 받아 둔다 → 레슨룸 영상통화가 바로 쓴다
            var fv = FrontVideo.Instance;
            bool busy = NeedsCameras && fv != null && fv.PortBusy;
            if (busy && !_portBusyShown) Toast("카메라 화면을 못 받아요 · WEIV가 하나 더 켜져 있으면 꺼 주세요");
            _portBusyShown = busy;
            if (w.State == _webcamShown) return;
            _webcamShown = w.State;
            if (w.State == WebcamLauncher.Status.Starting) Toast("웹캠을 켜는 중이에요 (몇 초 걸려요)");
            else if (w.State == WebcamLauncher.Status.Running) Toast("웹캠이 연결됐어요");
            else if (w.State == WebcamLauncher.Status.Failed) Toast("웹캠을 켜지 못했어요 · " + w.Message);
        }

        // 위치 맞추기가 지금도 맞는지 (PhoneMocap.LiveGrade): 미리보기에서는 늘, 레슨룸에서는 나쁠 때만 보인다
        Label _qualityPre, _qualityLive;
        float _qualityAt;
        void UpdateQuality()
        {
            if (Time.unscaledTime < _qualityAt || _root == null) return;
            _qualityAt = Time.unscaledTime + 0.5f;
            if (_qualityPre == null) _qualityPre = _root.Q<Label>("quality-pre");
            if (_qualityLive == null) _qualityLive = _root.Q<Label>("quality-live");
            if (_stage == null) _stage = FindFirstObjectByType<LessonStage>();
            var m = _stage != null ? _stage.Mocap : null;
            int g = m != null && m.isActiveAndEnabled ? m.LiveGrade : 0;
            string t = g > 0 ? m.LiveQualityText : "";
            SetQuality(_qualityPre, t, g, g == 0);
            SetQuality(_qualityLive, g == 3 ? "카메라 위치가 틀어졌어요 · 다시 맞추기 권장" : "", g, g != 3);
        }
        static void SetQuality(Label l, string text, int grade, bool hide)
        {
            if (l == null) return;
            l.text = text;
            l.EnableInClassList("quality--none", hide);
            l.EnableInClassList("quality--mid", grade == 2);
            l.EnableInClassList("quality--bad", grade == 3);
        }

        void Update()
        {
            UpdateWebcams();
            ApplyGender();
            UpdateQuality();
            if (_toast != null && _toastUntil > 0f && Time.unscaledTime > _toastUntil) { _toastUntil = 0f; _toast.EnableInClassList("toast--on", false); }
            // 초대 코드 화면에서는 글 칸이 늘 눌려 있게 (다른 곳을 눌러 빠져도 바로 칠 수 있게)
            if (Current == "code" && _roomCode != null && _roomCode.enabledSelf && _root.panel != null)
            {
                var f = _root.panel.focusController?.focusedElement as VisualElement;
                if (f != _roomCode && (f == null || f.GetFirstAncestorOfType<TextField>() != _roomCode)) _roomCode.Focus();
            }
            if (Current == "calib") RefreshCalib();
            else if (Time.unscaledTime >= _calibNextRead + 1f) { _calibNextRead = 0f; RefreshCalib(); }   // 다른 화면에서도 가끔 (지난번 위치 읽기)
            if (connect == null) return;

            // 정면 영상 (내 노트북 안에서만 보여 준다)
            for (int i = 0; i < 3; i++) _video[i] = Current == "check" || (i == 0 && Current == "preview") ? VideoOf(i) : null;
            for (int i = 0; i < 3; i++) if (_cards[i].Video != null) _cards[i].Video.image = _video[i];
            if (_front.Video != null) _front.Video.image = _video[0];

            var receiver = connect.Receiver;
            int live = 0, withPerson = 0;
            for (int i = 0; i < 3; i++)
            {
                var st = connect.GetCamState(Cams[i], out float fps, out int w, out int h);
                bool on = st == PhoneConnectPanel.CamState.Connected || st == PhoneConnectPanel.CamState.NoPerson;
                if (on) live++;
                if (st == PhoneConnectPanel.CamState.Connected) withPerson++;
                if (on && receiver != null && receiver.TryPeek(Cams[i], _frame))
                {
                    if (!_hasSeq[i] || _frame.Seq != _lastSeq[i])
                    {
                        _lastSeq[i] = _frame.Seq; _hasSeq[i] = true;
                        _cards[i].Skeleton?.Set(_frame);
                        if (i == 0) _front.Skeleton?.Set(_frame);
                    }
                }
                else if (!on)
                {
                    _hasSeq[i] = false;
                    _cards[i].Skeleton?.ClearPose();
                    if (i == 0) _front.Skeleton?.ClearPose();
                }
                if (Time.unscaledTime >= _nextRefresh) Refresh(i, st, fps, h, _video[i] != null);
            }
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            _address.text = connect.LaptopAddress.Length > 0 ? connect.LaptopAddress : "와이파이 확인";
            ShowQr(connect.QrText);
            if (_connectHint != null)
                _connectHint.text = connect.RecentlyRejected()
                    ? "붙지 못한 기기가 있어요. 연결 코드와 카메라 번호(1 정면 · 2 왼쪽 뒤 · 3 오른쪽 뒤)를 확인해 주세요."
                    : $"{live} / 3 연결 · {WebcamLine}";
            _next.SetEnabled(true);
            if (_checkCount != null) _checkCount.text = live == 3 ? "3대 모두 연결됐어요" : $"{live} / 3 연결";
            _checkNext?.SetEnabled(live >= 2 || allowWithoutPhones);   // 3D는 카메라 2대부터 계산된다
            if (_readyCount != null) _readyCount.text = $"{live}대";
            if (_charHint != null) _charHint.text = WithoutPhones ? "카메라 없이 · 상대 화면만 봐요" : withPerson >= 2 ? "움직이면 따라 움직여요" : $"카메라 {live}대 연결 · 모든 카메라에 전신이 보이게 서 주세요";
            _preWait?.EnableInClassList("waitbox--on", WithoutPhones);
        }

        void Refresh(int i, PhoneConnectPanel.CamState st, float fps, int height, bool video)
        {
            bool on = st == PhoneConnectPanel.CamState.Connected || st == PhoneConnectPanel.CamState.NoPerson;
            foreach (var states in _camLists)
            {
                if (states[i] == null) continue;
                states[i].text = on ? "● 연결됨" : st == PhoneConnectPanel.CamState.Lost ? "끊김" : "대기";
                states[i].EnableInClassList("camrow__state--off", !on);
            }
            var c = _cards[i];
            if (c.Status != null)
            {
                c.Status.text = "● " + PhoneConnectPanel.Label(st);
                c.Status.EnableInClassList("state--ok", st == PhoneConnectPanel.CamState.Connected);
                c.Status.EnableInClassList("state--warn", st == PhoneConnectPanel.CamState.NoPerson || st == PhoneConnectPanel.CamState.NoJoints);
                c.Status.EnableInClassList("state--off", st == PhoneConnectPanel.CamState.Lost);
            }
            string res = height >= 1080 ? "HD" : height > 0 ? $"{height}p" : "";
            if (c.Info != null) c.Info.text = on ? $"{res} · {fps:F0} fps" : "—";
            bool showVideo = video;
            if (c.Skeleton != null)
            {
                c.Skeleton.style.display = showVideo ? DisplayStyle.None : DisplayStyle.Flex;
                c.Avatar?.EnableInClassList("avatar--gone", showVideo || c.Skeleton.HasPose);
            }
            if (c.Hint != null)
            {
                c.Hint.style.display = showVideo || (c.Skeleton != null && c.Skeleton.HasPose) ? DisplayStyle.None : DisplayStyle.Flex;
                c.Hint.text = st switch
                {
                    PhoneConnectPanel.CamState.Connected => "관절 받는 중",
                    PhoneConnectPanel.CamState.NoPerson => "전신이 보이게 서 주세요",
                    PhoneConnectPanel.CamState.NoJoints => "화면에 사람이 보이게 해 주세요",
                    PhoneConnectPanel.CamState.Lost => "연결이 끊겼어요",
                    _ => _isWebcam[i] ? "웹캠을 기다리는 중" : "휴대폰에서 QR을 찍어 주세요",
                };
            }
            if (i != 0 || _front.Skeleton == null) return;
            _front.Skeleton.style.display = video ? DisplayStyle.None : DisplayStyle.Flex;
            _front.Avatar?.EnableInClassList("avatar--gone", video || _front.Skeleton.HasPose);
            _front.LiveDot?.EnableInClassList("live__dot--off", !on);
            if (_front.LiveText != null) _front.LiveText.text = on ? "내 카메라" : "내 카메라 · " + PhoneConnectPanel.Label(st);
        }
    }
}
