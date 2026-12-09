// 노트북 앱 화면 넘기기 + 홈 · 입장 준비(① 폰 연결 · ② 위치 맞추기) (12/4 다시 짬, 기준 = HTML 프로토타입)
// 모양은 EntryScreens.uxml + Theme/WeivTheme.uss. ③ 입장 · 레슨 룸 · 설정의 동작은 LessonRoomScreen, 로그인은 LoginScreen
//
// 데이터는 모두 기존 코드에서 읽는다
//   - 노트북 주소 · 확인 번호 · 카메라 상태: PhoneConnectPanel (#116, B 수신기 위)
//   - 카메라 칸의 막대 인형: 폰이 보낸 2D 관절, 수신기 TryPeek로 보기만 (영상은 저장 · 전송하지 않는다, 결정 0009)
//   - 위치 맞추기: B의 CameraCalibrator · CalibrationView 숫자 (#207). 빌드한 앱은 보정 계산(파이썬)이 없어 지난번 위치만 쓴다
//   - 홈의 숫자 · 목록은 아직 서버에 없는 보기용 예시 (HTML 홈 그대로)

using System;
using System.Collections.Generic;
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
        [Tooltip("개발용: 폰 없이도 '다음'을 누를 수 있게")]
        [SerializeField] bool allowWithoutPhones;

        /// <summary>"방 입장하기"를 눌렀을 때 (예전 이름 호환)</summary>
        public event Action EnterLessonRequested;
        /// <summary>화면이 바뀔 때: "login" · "home" · "connect" · "calib" · "preview" · "lesson" · "settings"</summary>
        public event Action<string> ScreenShown;
        /// <summary>위쪽 줄 · 설정의 로그아웃</summary>
        public event Action LogoutRequested;
        public string Current { get; private set; } = "login";
        /// <summary>폰 없이 들어가기를 골랐나 (③ 입장에서 내 3D 대신 안내를 보인다)</summary>
        public bool WithoutPhones { get; private set; }
        public bool AllowWithoutPhones => allowWithoutPhones;

        static readonly int[] Cams = { 1, 2, 3 };
        static readonly string[] CamNames = { "정면", "왼쪽 뒤", "오른쪽 뒤" };
        static readonly string[] Steps = { "폰 연결", "위치 맞추기", "입장" };

        VisualElement _root, _app, _topbar;
        readonly Dictionary<string, VisualElement> _screens = new Dictionary<string, VisualElement>();
        readonly Dictionary<string, Button> _nav = new Dictionary<string, Button>();
        Label _address, _code, _connectHint, _charHint, _toast, _topUser, _calibChip;
        VisualElement _qr, _preWait;
        Label _qrTitle, _qrDesc;
        Texture2D _qrTex;
        string _qrShown;
        Button _next, _calibNext;
        bool _teacher;
        float _toastUntil;

        // ② 위치 맞추기
        const float CalibSeconds = 30f;
        VisualElement _calibCard, _calibFill, _calibMap;
        VisualElement[] _cstep = new VisualElement[3];
        Label _calibMsg, _calibSeen, _calibCover, _calibLeftTitle, _calibNote, _calibBtnText;
        TextField _calibHeight;
        Button _calibBtn, _calibReuse;
        CameraCalibrator _calib;
        string _calibNoteText = "";
        readonly VisualElement[] _cvState = new VisualElement[3], _cvDot = new VisualElement[3];
        readonly Label[] _cvStateText = new Label[3];
        readonly VisualElement[,] _cvCells = new VisualElement[3, CalibrationView.Bins];
        readonly SkeletonView[] _cvSkel = new SkeletonView[3];
        readonly List<CalibrationView.TopCam> _mapCams = new List<CalibrationView.TopCam>();
        readonly List<Vector2> _mapPath = new List<Vector2>();
        string _mapKey = "";
        bool _calibHasExisting;
        float _calibNextRead, _calibRetryAt;

        // ① 폰 카드 · ③ 정면 카메라 칸
        readonly CamUi[] _cards = new CamUi[3];
        CamUi _front;
        readonly Frame2D _frame = new Frame2D();
        readonly uint[] _lastSeq = new uint[3];
        readonly bool[] _hasSeq = new bool[3];
        float _nextRefresh;

        struct CamUi
        {
            public Label Status, Info, Hint, LiveText;
            public VisualElement LiveDot;
            public SkeletonView Skeleton;
            public StickIcon Icon;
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
            EntryBackground.Build(_root.Q("glow-layer"));
            CaretBlink.Attach(_root);
            if (_root.Q("screen-login") != null && GetComponent<LoginScreen>() == null) gameObject.AddComponent<LoginScreen>();

            _screens.Clear();
            foreach (var n in new[] { "login", "home", "connect", "calib", "preview", "lesson", "settings" })
            {
                var s = _root.Q("screen-" + n);
                if (s != null) _screens[n] = s;
            }
            _topbar = _root.Q("topbar");
            _topUser = _root.Q<Label>("top-user");
            _toast = _root.Q<Label>("toast");
            foreach (var n in new[] { "home", "entry", "lesson", "settings" })
            {
                var b = _root.Q<Button>("nav-" + n);
                if (b == null) continue;
                _nav[n] = b;
                string target = n == "entry" ? "connect" : n;
                b.clicked += () => ShowScreen(target);
            }
            Hook("top-logout", () => LogoutRequested?.Invoke());
            Hook("set-logout", () => LogoutRequested?.Invoke());
            Hook("home-next", () => ShowScreen("connect"));

            // ① 폰 연결
            _address = _root.Q<Label>("laptop-address");
            _code = _root.Q<Label>("confirm-code");
            _qr = _root.Q("qr-image");
            _qrTitle = _root.Q<Label>("qr-title");
            _qrDesc = _root.Q<Label>("qr-desc");
            _qrShown = null;
            _connectHint = _root.Q<Label>("connect-hint");
            _next = _root.Q<Button>("next");
            for (int i = 0; i < 3; i++) _cards[i] = BindCam(_root.Q($"cam-{i + 1}"));
            _front = BindCam(_root.Q("pv-1"));
            Hook("new-code", () => connect?.NewCode());
            Hook("next", () => { WithoutPhones = false; ShowScreen("calib"); });
            // 폰이 없는 노트북(원격 수강생): 위치 맞추기를 건너뛰고 ③ 입장으로 (내 3D는 보내지 않는다)
            Hook("skip-phones", () => { WithoutPhones = true; ShowScreen("preview"); });

            // ② 위치 맞추기
            _calibCard = _root.Q("calib");
            _calibFill = _root.Q("calib-fill");
            _calibMap = _root.Q("calib-map");
            if (_calibMap != null) _calibMap.generateVisualContent += DrawCalibMap;
            _calibMsg = _root.Q<Label>("calib-msg");
            _calibSeen = _root.Q<Label>("calib-seen");
            _calibCover = _root.Q<Label>("calib-cover");
            _calibLeftTitle = _root.Q<Label>("calib-left-title");
            _calibNote = _root.Q<Label>("calib-note");
            _calibBtnText = _root.Q<Label>("calib-btn-text");
            _calibHeight = _root.Q<TextField>("calib-height");
            _calibBtn = _root.Q<Button>("calib-btn");
            _calibReuse = _root.Q<Button>("calib-reuse");
            _calibNext = _root.Q<Button>("calib-next");
            for (int i = 0; i < 3; i++) _cstep[i] = _root.Q($"cs{i + 1}");
            if (_calibBtn != null) _calibBtn.clicked += OnCalibClicked;
            Hook("calib-reuse", () => { if (_calib != null && !_calib.Busy) _calib.ShowExisting(); ShowScreen("preview"); });
            Hook("calib-back", () => ShowScreen("connect"));
            Hook("calib-next", () => ShowScreen("preview"));
            BuildCalibCams(_root.Q("calib-cams"));
            _calib = null; _calibHasExisting = false; _calibRetryAt = 0f; _mapKey = "";

            // ③ 입장
            _preWait = _root.Q("pre-wait");
            _charHint = _root.Q<Label>("char-hint");
            _calibChip = _root.Q<Label>("calib-chip");
            Hook("join-back", () => ShowScreen(WithoutPhones ? "connect" : "calib"));

            for (int i = 1; i <= 3; i++) BuildStepper(_root.Q($"stepper-{i}"), i);
            BuildHome();

            ShowScreen(_screens.ContainsKey("login") ? "login" : "connect");
            OnCodeChanged(connect != null ? connect.ConfirmCode : "----");
            AppServerClient.Changed += RefreshUser;
            RefreshUser();
            _nextRefresh = 0;
        }

        void OnDisable()
        {
            if (connect != null) connect.CodeChanged -= OnCodeChanged;
            AppServerClient.Changed -= RefreshUser;
            if (_qrTex != null) { Destroy(_qrTex); _qrTex = null; }
        }

        void Hook(string name, Action onClick)
        {
            var b = _root.Q<Button>(name);
            if (b != null) b.clicked += onClick;
        }

        static CamUi BindCam(VisualElement card)
        {
            var ui = new CamUi();
            if (card == null) return ui;
            ui.Status = card.Q<Label>("status");
            ui.Info = card.Q<Label>("info");
            ui.Hint = card.Q<Label>("hint");
            ui.LiveDot = card.Q("live-dot");
            ui.LiveText = card.Q<Label>("live-text");
            ui.Skeleton = new SkeletonView();
            ui.Skeleton.AddToClassList("cam-card__skeleton");
            card.Q("viewport").Insert(0, ui.Skeleton);
            ui.Icon = new StickIcon();
            if (ui.Hint != null) ui.Hint.parent.Insert(ui.Hint.parent.IndexOf(ui.Hint), ui.Icon);
            return ui;
        }

        // ───────────────────────── 화면 넘기기 ─────────────────────────

        /// <summary>화면 바꾸기: "login" · "home" · "connect" · "calib" · "preview" · "lesson" · "settings" ("chat"은 레슨 룸)</summary>
        public void ShowScreen(string name)
        {
            if (name == "chat") name = "lesson";
            if (!_screens.ContainsKey(name)) name = "connect";
            foreach (var kv in _screens) kv.Value.EnableInClassList("screen--hidden", kv.Key != name);
            Current = name;
            _topbar?.EnableInClassList("topbar--hidden", name == "login");
            string tab = name == "home" ? "home" : name == "lesson" ? "lesson" : name == "settings" ? "settings" : "entry";
            foreach (var kv in _nav) kv.Value.EnableInClassList("nav__item--on", kv.Key == tab);
            if (name == "preview") EnterLessonRequested?.Invoke();
            ScreenShown?.Invoke(Current);
        }

        /// <summary>역할에 따라 색(수강생 라임 · 강사 핑크)과 only-teacher / only-student 칸을 바꾼다</summary>
        public void SetRole(bool teacher)
        {
            _teacher = teacher;
            _app?.EnableInClassList("role-teacher", teacher);
            _app?.EnableInClassList("role-student", !teacher);
            var title = _root?.Q<Label>("home-title");
            if (title != null) title.text = $"{(AppServerClient.Username.Length > 0 ? AppServerClient.Username + "님의 " : "")}{(teacher ? "강사 대시보드" : "마이페이지")}";
            BuildHome();
        }

        /// <summary>화면 아래에 잠깐 뜨는 한 줄</summary>
        public void Toast(string text)
        {
            if (_toast == null) return;
            _toast.text = text;
            _toast.EnableInClassList("toast--on", true);
            _toastUntil = Time.unscaledTime + 2.2f;
        }

        void RefreshUser()
        {
            string u = AppServerClient.Username;
            if (_topUser != null) { _topUser.text = u.Length > 0 ? u : ""; _topUser.style.display = u.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None; }
            var avatar = _root?.Q<Label>("home-avatar");
            if (avatar != null) avatar.text = u.Length > 0 ? u.Substring(0, Mathf.Min(2, u.Length)) : "나";
            SetRole(_teacher);
        }

        void BuildStepper(VisualElement box, int now)
        {
            if (box == null) return;
            box.Clear();
            for (int i = 1; i <= 3; i++)
            {
                var s = new VisualElement();
                s.AddToClassList("step");
                s.AddToClassList(i < now ? "step--done" : i == now ? "step--now" : "step--todo");
                var no = new Label(i < now ? "✓" : i.ToString()); no.AddToClassList("step__no");
                var tx = new Label(Steps[i - 1]); tx.AddToClassList("step__text");
                s.Add(no); s.Add(tx);
                box.Add(s);
            }
        }

        // ───────────────────────── 홈 (보기용 예시, HTML DATA 그대로) ─────────────────────────

        void BuildHome()
        {
            if (_root == null) return;
            var date = _root.Q<Label>("home-date");
            if (date != null) date.text = "오늘 · " + DateTime.Now.ToString("M월 d일 (ddd)", new System.Globalization.CultureInfo("ko-KR"));
            var stats = _root.Q("home-stats");
            if (stats != null)
            {
                stats.Clear();
                var rows = _teacher
                    ? new[] { ("수업 시간", "34.5h", "이번 달 +4.2h"), ("교정 달성", "92%", "수강생 평균 +7%"), ("강의 일수", "12일", "이번 달 활동 기록") }
                    : new[] { ("연습 시간", "34.5h", "이번 달 +4.2h"), ("정렬도", "92%", "지난주 대비 +7%"), ("연속 연습", "12일", "최고 기록 18일") };
                for (int i = 0; i < rows.Length; i++)
                {
                    var c = new VisualElement(); c.AddToClassList("stat");
                    if (i == 1) c.AddToClassList("stat--acc");
                    if (i == 2) c.AddToClassList("stat--dark");
                    c.Add(L(rows[i].Item1, "stat__label")); c.Add(L(rows[i].Item2, "stat__value")); c.Add(L(rows[i].Item3, "stat__note"));
                    stats.Add(c);
                }
            }
            var todo = _root.Q("home-todo");
            if (todo != null)
            {
                todo.Clear();
                var items = _teacher
                    ? new[] { ("수강생 기본 스텝 토막 검토", true), ("후렴 훅 시범 준비", true), ("왼팔 라인 피드백", false), ("레슨 전 카메라·마이크 점검", false) }
                    : new[] { ("기본 스텝 8카운트 3회 반복", true), ("후렴 훅 동작 0.5배속 따라하기", true), ("2절 왼팔 라인 교정", false), ("레슨 전 카메라·마이크 점검", false) };
                foreach (var (t, done) in items)
                {
                    var r = new VisualElement(); r.AddToClassList("todo__item");
                    if (done) r.AddToClassList("todo__item--done");
                    var ck = new VisualElement(); ck.AddToClassList("todo__check");
                    r.Add(ck); r.Add(L(t, "todo__text"));
                    todo.Add(r);
                }
            }
            var tiles = _root.Q("home-tiles");
            if (tiles != null && tiles.childCount == 0)
            {
                var t = new[] { ("기본 스텝\n8카운트", "02:30", new Color32(0xC4, 0x3A, 0x4B, 255)), ("아이솔레이션\n웨이브", "03:10", new Color32(0x3B, 0x59, 0xCE, 255)),
                                ("팔 라인\n정렬 체크", "01:45", new Color32(0x8A, 0x9E, 0x50, 255)), ("후렴 훅\n동작 분해", "04:20", new Color32(0xCD, 0x5C, 0x93, 255)) };
                foreach (var (n, time, col) in t)
                {
                    var c = new VisualElement(); c.AddToClassList("tile");
                    c.style.backgroundColor = (Color)col;
                    c.Add(L(n, "tile__name")); c.Add(L(time, "tile__time"));
                    tiles.Add(c);
                }
            }
            var notes = _root.Q("home-notes");
            if (notes != null)
            {
                notes.Clear();
                var n = _teacher
                    ? new[] { ("남긴 핀 · 1개", "오른팔을 귀 옆까지 (후렴 2번째 체크포인트)"), ("수업 메모", "후렴 들어갈 때 시선은 정면, 턱은 살짝 아래로") }
                    : new[] { ("강사가 잡아 준 자세 · 핀 1", "오른팔을 귀 옆까지. 체크포인트 \"후렴 2번째\"에서 다시 볼 수 있어요"), ("내 메모", "후렴 들어갈 때 시선은 정면, 턱은 살짝 아래로") };
                for (int i = 0; i < n.Length; i++)
                {
                    var c = new VisualElement(); c.AddToClassList("note");
                    if (i == 0) c.AddToClassList("note--acc");
                    c.Add(L(n[i].Item1, "note__title")); c.Add(L(n[i].Item2, "note__text"));
                    notes.Add(c);
                }
            }
        }

        static Label L(string text, string cls) { var l = new Label(text); l.AddToClassList(cls); return l; }

        // ───────────────────────── ② 카메라 위치 맞추기 ─────────────────────────

        void OnCalibClicked()
        {
            if (_calib == null) return;
            if (_calib.Busy) { _calib.Cancel(); _calibNoteText = ""; return; }
            if (!float.TryParse(_calibHeight.value.Trim(), out float h) || h < 100f || h > 220f)
            {
                _calibNoteText = "키를 100~220cm 사이로 넣어 주세요.";
                return;
            }
            _calibNoteText = "";
            _calib.Begin(h, CalibSeconds);   // 안 되면 CameraCalibrator가 Failed + 이유(Message)를 남긴다
        }

        // 폰마다: 이름 · 상태 · 막대 인형(폰이 본 모습) · 화면 가로 8칸 · 지금 사람 자리 점
        void BuildCalibCams(VisualElement box)
        {
            if (box == null) return;
            box.Clear();
            for (int i = 0; i < 3; i++)
            {
                var cv = new VisualElement(); cv.AddToClassList("cv");
                var head = new VisualElement(); head.AddToClassList("cv__head");
                head.Add(L(CamNames[i], "bold"));
                var st = L("대기", "state"); _cvStateText[i] = st; _cvState[i] = st;
                head.Add(st);
                var view = new VisualElement(); view.AddToClassList("cv__view");
                _cvSkel[i] = new SkeletonView(); _cvSkel[i].AddToClassList("cam-card__skeleton");
                view.Add(_cvSkel[i]);
                var dot = new VisualElement(); dot.AddToClassList("cv__dot"); dot.pickingMode = PickingMode.Ignore;
                view.Add(dot); _cvDot[i] = dot;
                var bar = new VisualElement(); bar.AddToClassList("covbar");
                for (int k = 0; k < CalibrationView.Bins; k++)
                {
                    var cell = new VisualElement(); cell.AddToClassList("covbar__cell");
                    bar.Add(cell); _cvCells[i, k] = cell;
                }
                cv.Add(head); cv.Add(view); cv.Add(bar);
                box.Add(cv);
            }
        }

        void RefreshCalib()
        {
            if (_calibCard == null || Time.unscaledTime < _calibNextRead) return;
            _calibNextRead = Time.unscaledTime + 0.1f;   // 엔진 숫자는 매 프레임 바뀌지만 화면은 0.1초마다면 충분하다
            if (_calib == null)
            {
                _calib = FindFirstObjectByType<CameraCalibrator>();   // PhoneMocap(폰 3D)이 켜질 때 붙는다
                if (_calib != null) { _calib.showOnScreen = false; _calibHeight.SetValueWithoutNotify(_calib.heightCm.ToString("0")); }
            }
            if (_calib == null)
            {
                _calibMsg.text = "폰 3대의 3D가 켜지면 쓸 수 있어요.";
                _calibBtn.SetEnabled(false); _calibReuse?.SetEnabled(false);
                _calibCard.EnableInClassList("calib--map", false);
                if (_calibChip != null) _calibChip.text = "";
                return;
            }
            var st = _calib.State;
            if (!_calibHasExisting && st == CameraCalibrator.Step.Idle && Time.unscaledTime >= _calibRetryAt)
            {
                _calibRetryAt = Time.unscaledTime + 2f;
                _calibHasExisting = _calib.ShowExisting();   // 기본 = 지난번 위치 그대로 (PhoneMocap이 늦게 읽을 수 있어 2초마다 다시)
            }
            bool canStart = Application.isEditor;           // 빌드한 앱에는 보정 계산(파이썬)이 없다
            _calibBtn.SetEnabled(canStart);
            _calibReuse?.SetEnabled(_calibHasExisting && !_calib.Busy);
            if (_calibReuse != null) _calibReuse.text = _calibHasExisting ? $"지난번 위치 그대로 쓰기 · {ShortDate(_calib.LastCreated)} · 오차 {_calib.ErrorPx:0.#}px" : "지난번 위치가 없어요";
            _calibNext?.SetEnabled(!_calib.Busy);

            float fill = 0f, goal = Mathf.Max(_calib.seconds, 1f);
            string text, button = "시작 (30초)";
            int stepOn = 0;
            switch (st)
            {
                case CameraCalibrator.Step.GetReady:
                    text = $"준비: {Mathf.CeilToInt(Mathf.Max(_calib.Remaining, 0f))}초 뒤에 시작해요. 구역 가운데에 서 주세요.";
                    button = "취소"; stepOn = 1; break;
                case CameraCalibrator.Step.Recording:
                    text = $"걷는 중 · 남은 시간 {Mathf.CeilToInt(Mathf.Max(_calib.Remaining, 0f))}초. 화면 칸이 다 차게 구석구석 걸어요.";
                    fill = Mathf.Clamp01(_calib.SeenAllSeconds / goal);
                    button = "취소"; stepOn = 1; break;
                case CameraCalibrator.Step.Computing:
                    text = "카메라 위치 계산 중…"; fill = 1f; button = "취소"; stepOn = 2; break;
                case CameraCalibrator.Step.Done:
                    text = _calib.ErrorPx >= 0f ? $"맞춤 완료 · 오차 {_calib.ErrorPx:0.#}px" + (_calib.ErrorPx > 20f ? " · 오차가 커요, 다시 하는 걸 권해요" : _calib.ErrorPx < 10f ? " · 좋아요" : "") : "맞춤 완료 · " + _calib.Message;
                    fill = 1f; button = "다시 맞추기"; stepOn = 2; break;
                case CameraCalibrator.Step.Failed:
                    text = "맞추지 못했어요 · " + _calib.Message; button = "다시 시도"; break;
                default:
                    text = _calibHasExisting
                        ? $"지금은 지난번 위치를 써요 ({ShortDate(_calib.LastCreated)} · 오차 {_calib.ErrorPx:0.#}px). 폰을 옮겼으면 다시 맞춰요."
                        : "아직 맞춘 위치가 없어요. 키를 넣고 시작을 눌러요.";
                    break;
            }
            if (!canStart && !_calib.Busy)
                text = _calibHasExisting
                    ? $"빌드한 앱에서는 지난번 위치를 써요 ({ShortDate(_calib.LastCreated)} · 오차 {_calib.ErrorPx:0.#}px)."
                    : "빌드한 앱에서는 지난번 위치를 써요. 보정 파일이 없어요 — 에디터에서 맞춘 .cameras.json을 옮겨 주세요.";
            if (_calibNoteText.Length > 0 && !_calib.Busy) text = _calibNoteText;
            _calibMsg.text = text;
            if (_calibBtnText != null) _calibBtnText.text = button;
            _calibFill.style.width = Length.Percent(fill * 100f);
            if (_calibSeen != null) _calibSeen.text = $"{_calib.SeenAllSeconds:0}초 / {goal:0}초";
            _calibHeight.SetEnabled(canStart && !_calib.Busy);
            for (int i = 0; i < 3; i++) _cstep[i]?.EnableInClassList("cstep--on", i == stepOn);
            if (_calibNote != null) _calibNote.text = _calib.Busy ? "걷는 동안에는 다음으로 넘어갈 수 없어요" : _calibHasExisting || st == CameraCalibrator.Step.Done ? "" : "위치를 맞추지 않으면 3D가 정확하지 않아요";
            if (_calibChip != null) _calibChip.text = st == CameraCalibrator.Step.Done ? $"위치 맞춤 완료 · 오차 {_calib.ErrorPx:0.#}px" : _calibHasExisting ? $"지난번 위치 사용 · {ShortDate(_calib.LastCreated)}" : "";

            bool showMap = st == CameraCalibrator.Step.Done || (!_calib.Busy && st != CameraCalibrator.Step.Failed && _calibHasExisting);
            _calibCard.EnableInClassList("calib--map", showMap);
            if (_calibLeftTitle != null) _calibLeftTitle.text = showMap ? "위에서 본 폰 자리" + (_calib.PathReady && _calib.WalkPath.Count > 0 ? " · 걸은 길" : "") : "폰 3대가 본 모습";
            if (_calibCover != null) _calibCover.text = showMap ? "" : $"화면에 찍힌 곳 평균 {_calib.Coverage * 100f:0}%";
            if (showMap) RefreshCalibMap(); else RefreshCalibCams();
        }

        static string ShortDate(string created) =>
            string.IsNullOrEmpty(created) ? "만든 때 모름" : created.Length >= 16 ? created.Substring(5, 11).Replace('T', ' ') : created;

        void RefreshCalibCams()
        {
            var receiver = connect != null ? connect.Receiver : null;
            for (int i = 0; i < 3; i++)
            {
                if (_cvStateText[i] == null) continue;
                int cam = Cams[i];
                bool on = _calib.CamConnected(cam), sees = _calib.CamSees(cam);
                _cvStateText[i].text = !on ? "연결 안 됨" : sees ? "보임" : "사람 안 보임";
                _cvState[i].EnableInClassList("state--ok", sees);
                _cvState[i].EnableInClassList("state--off", !on);
                _cvState[i].EnableInClassList("state--warn", on && !sees);
                int cov = _calib.CamCoverage(cam);
                for (int k = 0; k < CalibrationView.Bins; k++) _cvCells[i, k].EnableInClassList("covbar__cell--on", (cov & (1 << k)) != 0);
                float x = _calib.CamX(cam);
                _cvDot[i].style.display = x >= 0f ? DisplayStyle.Flex : DisplayStyle.None;
                if (x >= 0f) _cvDot[i].style.left = Length.Percent(Mathf.Clamp01(x) * 100f);
                if (on && receiver != null && receiver.TryPeek(cam, _frame)) _cvSkel[i].Set(_frame); else _cvSkel[i].ClearPose();
            }
        }

        void RefreshCalibMap()
        {
            if (_calibMap == null) return;
            var cams = _calib.ResultCams;
            var path = _calib.PathReady ? _calib.WalkPath : null;
            string key = $"{_calib.State}|{_calib.ResultFile}|{cams.Count}|{(path != null ? path.Count : -1)}";
            if (key == _mapKey) return;
            _mapKey = key;
            _mapCams.Clear();
            for (int i = 0; i < cams.Count; i++) _mapCams.Add(cams[i]);
            _mapPath.Clear();
            if (path != null) for (int i = 0; i < path.Count; i++) _mapPath.Add(path[i]);
            _calibMap.MarkDirtyRepaint();
        }

        // x = 세계 X(오른쪽), y = 세계 Z. +Z = 정면 폰 쪽 → y가 클수록 아래로 그려서 정면 폰이 그림 아래에 온다
        void DrawCalibMap(MeshGenerationContext mgc)
        {
            var r = _calibMap.contentRect;
            if (_mapCams.Count == 0 || r.width < 10f || r.height < 10f) return;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            void Grow(Vector2 p) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y); }
            foreach (var c in _mapCams) Grow(c.Pos);
            foreach (var p in _mapPath) Grow(p);
            const float pad = 24f;
            float w = Mathf.Max(maxX - minX, 0.5f), h = Mathf.Max(maxY - minY, 0.5f);
            float scale = Mathf.Min((r.width - pad * 2f) / w, (r.height - pad * 2f) / h);
            float ox = r.x + (r.width - w * scale) * 0.5f, oy = r.y + (r.height - h * scale) * 0.5f;
            Vector2 To(Vector2 p) => new Vector2(ox + (p.x - minX) * scale, oy + (p.y - minY) * scale);
            var g = mgc.painter2D;
            var accent = _teacher ? new Color(0.941f, 0.337f, 0.624f) : new Color(0.725f, 0.851f, 0.431f);
            if (_mapPath.Count >= 2)
            {
                g.strokeColor = new Color(accent.r, accent.g, accent.b, 0.8f);
                g.lineWidth = 1.5f; g.lineJoin = LineJoin.Round;
                g.BeginPath(); g.MoveTo(To(_mapPath[0]));
                for (int i = 1; i < _mapPath.Count; i++) g.LineTo(To(_mapPath[i]));
                g.Stroke();
            }
            foreach (var c in _mapCams)
            {
                var at = To(c.Pos);
                var f = c.Forward.sqrMagnitude > 1e-6f ? c.Forward.normalized : Vector2.zero;
                Color col = c.Cam == 1 ? accent : new Color(0.96f, 0.96f, 0.97f);
                g.strokeColor = col; g.lineWidth = 2f;
                g.BeginPath(); g.MoveTo(at); g.LineTo(at + f * 16f); g.Stroke();
                g.fillColor = col;
                g.BeginPath(); g.Arc(at, 5f, 0f, 360f); g.Fill();
            }
        }

        // ───────────────────────── ① QR · 카메라 상태 ─────────────────────────

        void ShowQr(string text)
        {
            if (_qr == null || text == _qrShown) return;
            _qrShown = text;
            if (_qrTex != null) { Destroy(_qrTex); _qrTex = null; }
            if (text.Length > 0) _qrTex = QrTexture.Make(text);
            bool ok = _qrTex != null;
            _qr.style.backgroundImage = ok ? new StyleBackground(_qrTex) : new StyleBackground(StyleKeyword.None);
            if (_qrTitle != null) { _qrTitle.text = ok ? "" : "QR을 만들지 못했어요"; _qrTitle.style.display = ok ? DisplayStyle.None : DisplayStyle.Flex; }
            if (_qrDesc != null) _qrDesc.text = ok ? "폰 앱의 노트북 찾기에서 이 QR을 찍으면 바로 연결돼요." : "노트북 주소를 찾지 못했어요. 와이파이를 확인해 주세요.";
        }

        void OnCodeChanged(string code) { if (_code != null) _code.text = code; }

        // ───────────────────────── 웹캠 자동 켜기 (#241) ─────────────────────────
        // 카메라가 필요한 화면(연결 · 위치 맞추기 · 입장 · 레슨 룸)에 있으면 웹캠 보내기 프로그램을 켜고, 나가면 끈다.
        // "폰 없이 들어가기"를 골랐으면 입장 · 레슨 룸에서는 켜지 않는다. 설정 = data/webcam.json (WebcamLauncher 머리말)

        /// <summary>지금 카메라가 필요한 화면인가</summary>
        public bool NeedsCameras => Current == "connect" || Current == "calib" || ((Current == "preview" || Current == "lesson") && !WithoutPhones);
        /// <summary>화면에 보여 줄 웹캠 상태 한 줄 (디자인이 붙을 때 쓴다)</summary>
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
        WebcamLauncher.Status _webcamShown = WebcamLauncher.Status.Off;

        void UpdateWebcams()
        {
            var w = WebcamLauncher.Instance;
            string code = connect != null && connect.RequireHello ? connect.ConfirmCode : "";
            w.Want(NeedsCameras, code);
            if (w.State == _webcamShown) return;
            _webcamShown = w.State;
            if (w.State == WebcamLauncher.Status.Starting) Toast("웹캠을 켜는 중이에요 (몇 초 걸려요)");
            else if (w.State == WebcamLauncher.Status.Failed) Toast("웹캠을 켜지 못했어요 · " + w.Message);
        }

        void Update()
        {
            UpdateWebcams();
            if (_toast != null && _toastUntil > 0f && Time.unscaledTime > _toastUntil) { _toastUntil = 0f; _toast.EnableInClassList("toast--on", false); }
            if (Current == "calib") RefreshCalib();
            else if (Time.unscaledTime >= _calibNextRead + 1f) { _calibNextRead = 0f; RefreshCalib(); }   // 다른 화면에서도 가끔 (입장 화면의 "위치 맞춤" 표시)
            if (connect == null) return;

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
                if (Time.unscaledTime >= _nextRefresh) Refresh(i, st, fps, h);
            }
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            _address.text = connect.LaptopAddress.Length > 0 ? connect.LaptopAddress : "와이파이 확인";
            ShowQr(connect.QrText);
            bool allLive = live == 3;
            if (_connectHint != null)
                _connectHint.text = connect.RecentlyRejected()
                    ? (allLive ? "다른 폰이 틀린 확인 번호로 붙으려고 했어요. 지금 연결된 카메라는 그대로예요."
                               : "붙지 못한 폰이 있어요. 확인 번호와 카메라 번호(1 정면 · 2 왼쪽 뒤 · 3 오른쪽 뒤)를 확인해 주세요.")
                    : allLive ? "3대 모두 연결됐어요." : $"{live} / 3 연결 · 3대가 모두 연결되면 다음으로 넘어가요.";
            _next.SetEnabled(allLive || allowWithoutPhones);
            if (_charHint != null) _charHint.text = WithoutPhones ? "폰 없이 · 상대 화면만 봐요" : withPerson == 3 ? "폰 3대 · 움직이면 따라 움직여요" : $"폰 {live}대 연결 · 모든 카메라에 전신이 보이게 서 주세요";
            _preWait?.EnableInClassList("waitbox--on", WithoutPhones);
        }

        void Refresh(int i, PhoneConnectPanel.CamState st, float fps, int height)
        {
            bool on = st == PhoneConnectPanel.CamState.Connected || st == PhoneConnectPanel.CamState.NoPerson;
            var c = _cards[i];
            if (c.Status != null)
            {
                c.Status.text = PhoneConnectPanel.Label(st);
                c.Status.EnableInClassList("state--ok", st == PhoneConnectPanel.CamState.Connected);
                c.Status.EnableInClassList("state--warn", st == PhoneConnectPanel.CamState.NoPerson || st == PhoneConnectPanel.CamState.NoJoints);
                c.Status.EnableInClassList("state--off", st == PhoneConnectPanel.CamState.Lost);
            }
            string res = height >= 1080 ? "HD" : height > 0 ? $"{height}p" : "";
            if (c.Info != null) c.Info.text = on ? $"{res} · {fps:F0} fps" : "—";
            if (c.Hint != null)
            {
                c.Hint.style.display = c.Skeleton.HasPose ? DisplayStyle.None : DisplayStyle.Flex;
                c.Icon.style.display = c.Hint.style.display;
                c.Icon.EnableInClassList("stick-icon--dim", st != PhoneConnectPanel.CamState.Connected);
                c.Hint.text = st switch
                {
                    PhoneConnectPanel.CamState.Connected => "관절 받는 중",
                    PhoneConnectPanel.CamState.NoPerson => "전신이 보이게 서 주세요",
                    PhoneConnectPanel.CamState.NoJoints => "폰 화면에 사람이 보이게 해 주세요",
                    PhoneConnectPanel.CamState.Lost => "연결이 끊겼어요. 폰 앱을 확인해 주세요",
                    _ => "폰 앱에서 QR을 찍어 주세요",
                };
            }
            if (i != 0 || _front.Skeleton == null) return;
            _front.LiveDot?.EnableInClassList("live__dot--off", !on);
            if (_front.LiveText != null) _front.LiveText.text = on ? "LIVE" : PhoneConnectPanel.Label(st);
            if (_front.Hint != null)
            {
                _front.Hint.style.display = _front.Skeleton.HasPose ? DisplayStyle.None : DisplayStyle.Flex;
                _front.Icon.style.display = _front.Hint.style.display;
                _front.Hint.text = on ? "전신이 보이게 서 주세요" : "정면 폰을 기다리는 중";
            }
        }
    }
}
