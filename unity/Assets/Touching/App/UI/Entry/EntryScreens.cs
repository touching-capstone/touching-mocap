// 입장 준비 화면 컨트롤러 (#142): ① 휴대폰 카메라 연결 → ② 입장 전 미리보기 → ③ 레슨 룸 (#41, LessonRoomScreen)
// 디자인: Figma "weiv app" Page 4 (D 민지). 모양은 EntryScreens.uxml + Theme/WeivTheme.uss, 여기는 값 채우기·화면 넘기기만.
//
// 데이터는 모두 기존 코드에서 읽는다
//   - 노트북 주소 · 확인 번호 · 카메라 상태: PhoneConnectPanel (#116, B 수신기 위)
//   - 카메라 칸의 막대 인형: 폰이 보낸 2D 관절, 수신기 TryPeek로 보기만 (영상은 결정 0009 확정 뒤)
//   - 내 3D 캐릭터: B의 3D 무대(LessonStage)를 LessonRoomScreen이 "char-render" 칸에 넣는다 (#41).
//     예전 방식(myCharacterCamera가 찍는 RenderTexture)은 카메라를 넣었을 때만 쓴다

using System;
using System.Collections.Generic;
using Touching.App.Connect;
using Touching.Core;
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
        [Tooltip("예전 방식: 내 3D 캐릭터만 찍는 카메라. 3D 무대(LessonStage)를 쓰면 비운다")]
        [SerializeField] Camera myCharacterCamera;
        [Tooltip("개발용: 폰 없이도 '다음'·'레슨 룸 입장'을 누를 수 있게")]
        [SerializeField] bool allowWithoutPhones;

        /// <summary>"레슨 룸 입장"을 눌렀을 때</summary>
        public event Action EnterLessonRequested;
        /// <summary>화면이 바뀔 때: "login" · "connect" · "preview" · "lesson" · "chat"</summary>
        public event Action<string> ScreenShown;
        /// <summary>지금 보이는 화면: "connect" · "preview" · "lesson"</summary>
        public string Current { get; private set; } = "connect";

        static readonly int[] Cams = { 1, 2, 3 };

        VisualElement _login, _connect, _preview, _lesson, _chat;
        Label _address, _code, _previewStatus, _charHint, _connectHint, _charCount;
        VisualElement _qr;          // QR 그림 칸 (#172)
        Label _qrTitle, _qrDesc;
        Texture2D _qrTex;
        string _qrShown;            // 지금 그려진 QR의 글자. 주소나 확인 번호가 바뀌면 다시 그린다
        Button _next, _enter;
        // 카메라 위치 맞추기 카드 (제안 07 ⑤). 기능은 B의 CameraCalibrator, 여기는 화면만
        const string CalibIdleText = "폰 3대를 세운 뒤 한 번만. 30초 동안 구역을 구석구석 걸으며 팔을 크게 움직여요.";
        const float CalibSeconds = 30f;
        VisualElement _calibCard, _calibFill;
        Label _calibMsg;
        TextField _calibHeight;
        Button _calibBtn;
        CameraCalibrator _calib;
        string _calibNote = "";     // 키를 잘못 넣었을 때의 안내 (다음에 누를 때까지 보여 준다)
        // 위치 맞추기 숫자 (#207): 걷는 동안 폰 3줄, 끝난 뒤 · 지난번 위치는 위에서 본 그림
        static readonly string[] CamNames = { "정면", "왼쪽 뒤", "오른쪽 뒤" };
        VisualElement _calibCams, _calibMap;
        readonly VisualElement[] _camRows = new VisualElement[3], _camDots = new VisualElement[3];
        readonly VisualElement[,] _camCells = new VisualElement[3, CalibrationView.Bins];
        readonly List<CalibrationView.TopCam> _mapCams = new List<CalibrationView.TopCam>();
        readonly List<Vector2> _mapPath = new List<Vector2>();
        string _mapKey = "";
        bool _calibHasExisting;
        float _calibNextRead, _calibRetryAt;
        readonly CamUi[] _cards = new CamUi[3];
        readonly CamUi[] _pvs = new CamUi[3];
        VisualElement _charRender;
        RenderTexture _rt;
        readonly Frame2D _frame = new Frame2D();
        readonly uint[] _lastSeq = new uint[3];
        readonly bool[] _hasSeq = new bool[3];
        float _nextRefresh;
        const string ConnectHintText = "카메라 세 대의 상태가 모두 ‘연결됨’으로 바뀌면 다음 단계로 이동할 수 있어요.";

        struct CamUi
        {
            public Label Status, Info, Hint, LiveText;
            public VisualElement LiveDot;
            public SkeletonView Skeleton;
            public StickIcon Icon;      // 관절이 오기 전에 보이는 막대 사람 (Figma 카메라 칸)
        }

        void OnEnable()
        {
            if (connect == null) connect = FindFirstObjectByType<PhoneConnectPanel>();
            if (connect != null)
            {
                connect.ShowOnScreen = false;   // 예전 개발용 IMGUI 화면 대신 이 화면을 쓴다
                connect.CodeChanged += OnCodeChanged;
            }

            var root = GetComponent<UIDocument>().rootVisualElement;
            EntryBackground.Build(root.Q("glow-layer"));
            CaretBlink.Attach(root);   // 모든 글 칸의 커서를 다른 프로그램처럼 깜박이게 (12/3)

            _login = root.Q("screen-login");
            // 예전에 만든 Desktop 씬에는 LoginScreen이 없다 → 씬을 다시 만들지 않아도 로그인 화면이 동작하게 붙인다
            if (_login != null && GetComponent<LoginScreen>() == null) gameObject.AddComponent<LoginScreen>();
            _connect = root.Q("screen-connect");
            _preview = root.Q("screen-preview");
            _lesson = root.Q("screen-lesson");
            _chat = root.Q("screen-chat");   // ④ 세션 채팅 (#46). 채팅 동작은 LessonRoomScreen이 맡는다
            _address = root.Q<Label>("laptop-address");
            _code = root.Q<Label>("confirm-code");
            _qr = root.Q<VisualElement>("qr-image");
            _qrTitle = root.Q<Label>("qr-title");
            _qrDesc = root.Q<Label>("qr-desc");
            _qrShown = null;
            _previewStatus = root.Q<Label>("preview-status");
            _charHint = root.Q<Label>("char-hint");
            _charCount = root.Q<Label>("char-count");
            _connectHint = root.Q<Label>("connect-hint");
            _charRender = root.Q("char-render");
            _calibCard = root.Q("calib");
            _calibFill = root.Q("calib-fill");
            _calibMsg = root.Q<Label>("calib-msg");
            _calibHeight = root.Q<TextField>("calib-height");
            _calibBtn = root.Q<Button>("calib-btn");
            if (_calibBtn != null) _calibBtn.clicked += OnCalibClicked;
            _calib = null;
            _calibHasExisting = false; _calibRetryAt = 0f;
            _mapKey = "";
            BuildCalibCams(root.Q("calib-cams"));
            _calibMap = root.Q("calib-map");
            if (_calibMap != null) _calibMap.generateVisualContent += DrawCalibMap;
            _next = root.Q<Button>("next");
            _enter = root.Q<Button>("enter-lesson");

            for (int i = 0; i < 3; i++)
            {
                _cards[i] = Bind(root.Q($"cam-{i + 1}"));
                _pvs[i] = Bind(root.Q($"pv-{i + 1}"));
            }

            root.Q<Button>("new-code").clicked += () => connect?.NewCode();
            _next.clicked += () => Show(_preview);
            root.Q<Button>("nav-entry").clicked += () => Show(_connect);
            _enter.clicked += () =>
            {
                Show(_lesson);
                EnterLessonRequested?.Invoke();
            };
            // 폰 없는 노트북(원격 수강생): 폰 연결 · 미리보기를 건너뛰고 레슨 룸으로
            var skip = root.Q<Button>("skip-phones");
            if (skip != null) skip.clicked += () => { Show(_lesson ?? _preview); EnterLessonRequested?.Invoke(); };
            var back = root.Q<Button>("nav-entry-from-lesson");
            if (back != null) back.clicked += () => Show(_preview);

            SetupCharacterRender();
            // 로그인 화면(#48)이 있으면 거기서 시작한다. LoginScreen이 로그인을 확인하면 ShowScreen("connect")로 넘긴다
            Show(_login != null ? _login : _connect);
            OnCodeChanged(connect != null ? connect.ConfirmCode : "----");
            _nextRefresh = 0;
        }

        void OnDisable()
        {
            if (connect != null) connect.CodeChanged -= OnCodeChanged;
            if (_qrTex != null) { Destroy(_qrTex); _qrTex = null; }
            if (myCharacterCamera != null) myCharacterCamera.targetTexture = null;
            if (_rt != null) { _rt.Release(); Destroy(_rt); _rt = null; }
        }

        static CamUi Bind(VisualElement card)
        {
            var ui = new CamUi
            {
                Status = card.Q<Label>("status"),
                Info = card.Q<Label>("info"),
                Hint = card.Q<Label>("hint"),
                LiveDot = card.Q("live-dot"),
                LiveText = card.Q<Label>("live-text"),
                Skeleton = new SkeletonView(),
            };
            ui.Skeleton.AddToClassList("cam-card__skeleton");
            card.Q("viewport").Insert(0, ui.Skeleton);
            ui.Icon = new StickIcon();
            if (ui.Hint != null) ui.Hint.parent.Insert(ui.Hint.parent.IndexOf(ui.Hint), ui.Icon);   // 안내 글씨 바로 위
            return ui;
        }

        /// <summary>화면 바꾸기: "login" · "connect" · "preview" · "lesson" · "chat"</summary>
        public void ShowScreen(string name)
        {
            Show(name == "login" && _login != null ? _login : name == "preview" ? _preview : name == "lesson" && _lesson != null ? _lesson
                : name == "chat" && _chat != null ? _chat : _connect);
        }

        void Show(VisualElement screen)
        {
            _login?.EnableInClassList("screen--hidden", screen != _login);
            _connect.EnableInClassList("screen--hidden", screen != _connect);
            _preview.EnableInClassList("screen--hidden", screen != _preview);
            _lesson?.EnableInClassList("screen--hidden", screen != _lesson);
            _chat?.EnableInClassList("screen--hidden", screen != _chat);
            Current = screen == _login ? "login" : screen == _lesson ? "lesson" : screen == _chat ? "chat" : screen == _preview ? "preview" : "connect";
            ScreenShown?.Invoke(Current);
        }

        // ───────────────────────── 카메라 위치 맞추기 ─────────────────────────

        void OnCalibClicked()
        {
            if (_calib == null) return;
            if (_calib.Busy) { _calib.Cancel(); _calibNote = ""; return; }
            if (!float.TryParse(_calibHeight.value.Trim(), out float h) || h < 100f || h > 220f)
            {
                _calibNote = "키를 100~220cm 사이로 넣어 주세요.";
                return;
            }
            _calibNote = "";
            _calib.Begin(h, CalibSeconds);   // 안 되면 CameraCalibrator가 Failed + 이유(Message)를 남긴다
        }

        void RefreshCalib()
        {
            if (_calibCard == null) return;
            // 엔진 숫자는 매 프레임 바뀌지만 화면은 0.1초마다면 충분하다 (B 안내)
            if (Time.unscaledTime < _calibNextRead) return;
            _calibNextRead = Time.unscaledTime + 0.1f;
            if (_calib == null)
            {
                // PhoneMocap(폰 3D)이 켜질 때 같은 오브젝트에 붙는다 → 그때까지 기다린다
                _calib = FindFirstObjectByType<CameraCalibrator>();
                if (_calib != null)
                {
                    _calib.showOnScreen = false;   // 엔진의 임시 칸(F7) 대신 이 카드를 쓴다
                    _calibHeight.SetValueWithoutNotify(_calib.heightCm.ToString("0"));
                }
            }
            if (_calib == null)
            {
                _calibMsg.text = "폰 3대의 3D가 켜지면 쓸 수 있어요.";
                _calibBtn.SetEnabled(false);
                _calibCard.EnableInClassList("calib--map", false);
                return;
            }
            var st = _calib.State;
            // 기본 = 지난번 위치 그대로 쓰기. 처음 한 번 지금 쓰는 보정 파일을 읽어 그림으로 보여 준다
            // (보정 파일을 PhoneMocap이 늦게 읽을 수 있어서, 못 읽었으면 2초마다 다시 본다)
            if (!_calibHasExisting && st == CameraCalibrator.Step.Idle && Time.unscaledTime >= _calibRetryAt)
            {
                _calibRetryAt = Time.unscaledTime + 2f;
                _calibHasExisting = _calib.ShowExisting();
            }
            // 빌드한 앱에서는 보정 계산(파이썬 도구)이 없어 새로 맞출 수 없다 → 에디터에서 맞춘 .cameras.json을 시연 PC에 옮겨 둔다
            bool canStart = Application.isEditor;
            _calibBtn.SetEnabled(canStart);
            float fill = 0f;
            string text, button = "시작 (30초)";
            switch (st)
            {
                case CameraCalibrator.Step.GetReady:
                    text = $"준비: {Mathf.CeilToInt(Mathf.Max(_calib.Remaining, 0f))}초 뒤에 시작해요. 구역 가운데에 서 주세요.";
                    button = "취소";
                    break;
                case CameraCalibrator.Step.Recording:
                    // 정확도와 이어지는 숫자 = 3대가 같이 본 시간. 막대도 이것으로 채운다 (목표 = 녹화 시간)
                    float goal = Mathf.Max(_calib.seconds, 1f);
                    text = $"3대가 같이 본 시간 {_calib.SeenAllSeconds:0} / {goal:0}초 · 남은 시간 {Mathf.CeilToInt(Mathf.Max(_calib.Remaining, 0f))}초. 화면 칸이 다 차게 구석구석 걸어요.";
                    fill = Mathf.Clamp01(_calib.SeenAllSeconds / goal);
                    button = "취소";
                    break;
                case CameraCalibrator.Step.Computing:
                    text = "카메라 위치 계산 중…";
                    fill = 1f;
                    button = "취소";
                    break;
                case CameraCalibrator.Step.Done:
                    text = _calib.ErrorPx >= 0f ? $"맞춤 완료 · 오차 {_calib.ErrorPx:0.#}px · 3대가 같이 본 시간 {_calib.SeenAllSeconds:0}초" + (_calib.ErrorPx > 20f ? " · 오차가 커요, 다시 하는 걸 권해요" : "") : "맞춤 완료 · " + _calib.Message;
                    fill = 1f;
                    button = "다시 맞추기";
                    break;
                case CameraCalibrator.Step.Failed:
                    text = "안 됐어요: " + _calib.Message;
                    button = "다시 시도";
                    break;
                default:
                    text = _calibHasExisting
                        ? $"지난번 위치를 쓰는 중 ({ShortDate(_calib.LastCreated)} · 오차 {_calib.ErrorPx:0.#}px). 폰을 옮겼으면 다시 맞춰요."
                        : CalibIdleText;
                    break;
            }
            if (!canStart && !_calib.Busy)
                text = _calibHasExisting
                    ? $"빌드한 앱에서는 지난번 위치를 써요 ({ShortDate(_calib.LastCreated)} · 오차 {_calib.ErrorPx:0.#}px)."
                    : "빌드한 앱에서는 지난번 위치를 써요. 보정 파일이 없어요 — 에디터에서 맞춘 .cameras.json을 옮겨 주세요.";
            if (_calibNote.Length > 0 && !_calib.Busy) text = _calibNote;
            _calibMsg.text = text;
            _calibBtn.text = button;
            _calibFill.style.width = Length.Percent(fill * 100f);
            _calibHeight.SetEnabled(canStart && !_calib.Busy);
            _calibCard.EnableInClassList("calib--busy", _calib.Busy);
            _calibCard.EnableInClassList("calib--done", st == CameraCalibrator.Step.Done && _calibNote.Length == 0);
            _calibCard.EnableInClassList("calib--failed", st == CameraCalibrator.Step.Failed || (_calibNote.Length > 0 && !_calib.Busy));

            // 걷는 동안(또는 결과가 없을 때)은 폰 3줄, 끝났거나 지난번 위치가 있으면 위에서 본 그림
            bool showMap = st == CameraCalibrator.Step.Done || (!_calib.Busy && st != CameraCalibrator.Step.Failed && _calibHasExisting);
            _calibCard.EnableInClassList("calib--map", showMap);
            if (showMap) RefreshCalibMap(); else RefreshCalibCams();
        }

        static string ShortDate(string created) =>
            string.IsNullOrEmpty(created) ? "만든 때 모름" : created.Length >= 16 ? created.Substring(5, 11).Replace('T', ' ') : created;

        // 폰 3줄: 이름 + 화면 가로 8칸 + 지금 사람 자리 점 (CamX는 세워 본 미리보기 기준 = 연결 화면 폰 카드와 같은 방향)
        void BuildCalibCams(VisualElement box)
        {
            _calibCams = box;
            if (box == null) return;
            box.Clear();
            for (int i = 0; i < 3; i++)
            {
                var row = new VisualElement();
                row.AddToClassList("calib-cam");
                var name = new Label(CamNames[i]);
                name.AddToClassList("calib-cam__name");
                var strip = new VisualElement();
                strip.AddToClassList("calib-cam__strip");
                for (int k = 0; k < CalibrationView.Bins; k++)
                {
                    var cell = new VisualElement();
                    cell.AddToClassList("calib-cam__cell");
                    strip.Add(cell);
                    _camCells[i, k] = cell;
                }
                var dot = new VisualElement();
                dot.AddToClassList("calib-cam__dot");
                dot.pickingMode = PickingMode.Ignore;
                strip.Add(dot);
                row.Add(name); row.Add(strip);
                box.Add(row);
                _camRows[i] = row; _camDots[i] = dot;
            }
        }

        void RefreshCalibCams()
        {
            if (_calibCams == null) return;
            for (int i = 0; i < 3; i++)
            {
                if (_camRows[i] == null) continue;
                int cam = Cams[i];
                bool sees = _calib.CamSees(cam);
                _camRows[i].EnableInClassList("calib-cam--sees", sees);
                int cov = _calib.CamCoverage(cam);
                for (int k = 0; k < CalibrationView.Bins; k++)
                    _camCells[i, k].EnableInClassList("calib-cam__cell--on", (cov & (1 << k)) != 0);
                float x = _calib.CamX(cam);
                _camDots[i].style.display = x >= 0f ? DisplayStyle.Flex : DisplayStyle.None;
                if (x >= 0f) _camDots[i].style.left = Length.Percent(Mathf.Clamp01(x) * 100f);
            }
        }

        // 위에서 본 그림: 바뀐 때만 다시 그린다 (결과 · 경로가 새로 생겼을 때)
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
            const float pad = 14f;
            float w = Mathf.Max(maxX - minX, 0.5f), h = Mathf.Max(maxY - minY, 0.5f);
            float scale = Mathf.Min((r.width - pad * 2f) / w, (r.height - pad * 2f) / h);
            float ox = r.x + (r.width - w * scale) * 0.5f, oy = r.y + (r.height - h * scale) * 0.5f;
            Vector2 To(Vector2 p) => new Vector2(ox + (p.x - minX) * scale, oy + (p.y - minY) * scale);

            var g = mgc.painter2D;
            if (_mapPath.Count >= 2)
            {
                g.strokeColor = new Color(0.725f, 0.851f, 0.431f, 0.8f);   // 걸은 길 = 라임
                g.lineWidth = 1.5f;
                g.lineJoin = LineJoin.Round;
                g.BeginPath();
                g.MoveTo(To(_mapPath[0]));
                for (int i = 1; i < _mapPath.Count; i++) g.LineTo(To(_mapPath[i]));
                g.Stroke();
            }
            foreach (var c in _mapCams)
            {
                var at = To(c.Pos);
                var f = c.Forward.sqrMagnitude > 1e-6f ? c.Forward.normalized : Vector2.zero;
                var tip = at + f * 14f;   // 바라보는 방향 (그림 좌표도 x · y 같은 방향이라 그대로)
                Color col = c.Cam == 1 ? new Color(0.957f, 0.416f, 0.675f) : new Color(0.96f, 0.96f, 0.97f);   // 정면 폰 = 핑크
                g.strokeColor = col;
                g.lineWidth = 2f;
                g.BeginPath(); g.MoveTo(at); g.LineTo(tip); g.Stroke();
                g.fillColor = col;
                g.BeginPath(); g.Arc(at, 4.5f, 0f, 360f); g.Fill();
            }
        }

        // QR 다시 그리기 (#172): 글자(주소 + 확인 번호)가 바뀐 때만. 그림은 B의 QrTexture가 만든다
        void ShowQr(string text)
        {
            if (_qr == null || text == _qrShown) return;
            _qrShown = text;
            if (_qrTex != null) { Destroy(_qrTex); _qrTex = null; }
            if (text.Length > 0) _qrTex = QrTexture.Make(text);
            bool ok = _qrTex != null;
            _qr.EnableInClassList("qr-box--live", ok);
            _qr.style.backgroundImage = ok ? new StyleBackground(_qrTex) : new StyleBackground(StyleKeyword.None);
            if (_qrTitle != null)
            {
                _qrTitle.text = ok ? "" : "QR을 만들지 못했어요";
                _qrTitle.style.display = ok ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (_qrDesc != null) _qrDesc.text = ok
                ? "폰 앱의 노트북 찾기에서 이 QR을 찍으면 바로 연결돼요."
                : "노트북 주소를 찾지 못했어요. 와이파이를 확인해 주세요.";
        }

        void OnCodeChanged(string code)
        {
            if (_code != null) _code.text = code;
        }

        void Update()
        {
            RefreshCalib();   // 남은 시간 · 진행 막대는 매 프레임

            if (connect == null) return;

            // 막대 인형은 새 프레임이 올 때마다 (부드럽게), 글씨는 1초에 4번
            var receiver = connect.Receiver;
            int live = 0, withPerson = 0;
            for (int i = 0; i < 3; i++)
            {
                var st = connect.GetCamState(Cams[i], out float fps, out int w, out int h);
                bool on = st == PhoneConnectPanel.CamState.Connected || st == PhoneConnectPanel.CamState.NoPerson;
                if (on) live++;
                if (st == PhoneConnectPanel.CamState.Connected) withPerson++;

                // TryPeek = 보기만 (#143): 3D 엔진(PhoneMocap)이 TryTake로 가져갈 프레임을 지우지 않는다
                if (on && receiver != null && receiver.TryPeek(Cams[i], _frame))
                {
                    if (!_hasSeq[i] || _frame.Seq != _lastSeq[i])   // 같은 프레임은 다시 그리지 않는다
                    {
                        _lastSeq[i] = _frame.Seq; _hasSeq[i] = true;
                        _cards[i].Skeleton.Set(_frame);
                        _pvs[i].Skeleton.Set(_frame);
                    }
                }
                else if (!on)
                {
                    _hasSeq[i] = false;
                    _cards[i].Skeleton.ClearPose();
                    _pvs[i].Skeleton.ClearPose();
                }

                if (Time.unscaledTime >= _nextRefresh) Refresh(i, st, fps, h);
            }

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            _address.text = connect.LaptopAddress.Length > 0 ? connect.LaptopAddress : "와이파이 확인";
            ShowQr(connect.QrText);
            if (_connectHint != null)
                _connectHint.text = !connect.RecentlyRejected() ? ConnectHintText
                    : live == 3 ? "다른 폰이 틀린 확인 번호로 붙으려고 했어요. 지금 연결된 카메라는 그대로예요."
                    : "붙지 못한 폰이 있어요. 폰에 입력한 확인 번호와 카메라 번호(1 정면 · 2 왼쪽 뒤 · 3 오른쪽 뒤)를 확인해 주세요.";
            bool allLive = live == 3;
            _next.SetEnabled(allLive || allowWithoutPhones);
            _enter.SetEnabled(allLive || allowWithoutPhones);
            bool ready = withPerson == 3;
            _previewStatus.text = $"카메라 {live}대 연결됨  ·  {(ready ? "동작 인식 준비 완료" : "모든 카메라에 전신이 보이게 서 주세요")}";
            _charHint.text = ready ? "동작 인식 준비 완료" : "동작 인식 준비 중";
            if (_charCount != null) _charCount.text = $"{live} / 3 연결";
        }

        void Refresh(int i, PhoneConnectPanel.CamState st, float fps, int height)
        {
            string label = PhoneConnectPanel.Label(st);
            string chip = st switch
            {
                PhoneConnectPanel.CamState.Connected => "chip--connected",
                PhoneConnectPanel.CamState.NoPerson => "chip--noperson",
                PhoneConnectPanel.CamState.NoJoints => "chip--noperson",
                PhoneConnectPanel.CamState.Lost => "chip--lost",
                _ => "chip--waiting",
            };
            var c = _cards[i];
            c.Status.text = label;
            foreach (var k in new[] { "chip--waiting", "chip--connected", "chip--noperson", "chip--lost" })
                c.Status.EnableInClassList(k, k == chip);
            bool on = st == PhoneConnectPanel.CamState.Connected || st == PhoneConnectPanel.CamState.NoPerson;
            string res = height >= 1080 ? "HD" : height > 0 ? $"{height}p" : "";
            c.Info.text = on ? $"{res} · {fps:F0} fps" : "—";
            c.Hint.style.display = c.Skeleton.HasPose ? DisplayStyle.None : DisplayStyle.Flex;
            c.Icon.style.display = c.Hint.style.display;
            c.Icon.EnableInClassList("stick-icon--dim", st != PhoneConnectPanel.CamState.Connected);
            // Figma 06: 상태마다 지금 할 일을 한 줄로
            c.Hint.text = st switch
            {
                PhoneConnectPanel.CamState.Connected => "관절 받는 중",
                PhoneConnectPanel.CamState.NoPerson => "전신이 보이게 서 주세요",
                PhoneConnectPanel.CamState.NoJoints => "폰 화면에 사람이 보이게 해 주세요",
                PhoneConnectPanel.CamState.Lost => "연결이 끊겼어요. 폰 앱을 확인해 주세요",
                _ => "폰 앱에서 QR을 찍어 주세요",
            };

            var p = _pvs[i];
            p.LiveDot.EnableInClassList("live__dot--off", !on);
            p.LiveText.text = on ? "LIVE" : PhoneConnectPanel.Label(st);
            p.Info.text = on ? $"{(height > 0 ? height + "p" : "")} · {fps:F0}fps" : "—";
            p.Hint.style.display = p.Skeleton.HasPose ? DisplayStyle.None : DisplayStyle.Flex;
            p.Icon.style.display = p.Hint.style.display;
            p.Icon.EnableInClassList("stick-icon--dim", !on);
        }

        void SetupCharacterRender()
        {
            if (myCharacterCamera == null || _charRender == null) return;   // 3D 무대를 쓰면 LessonRoomScreen이 칸을 채운다
            _rt = new RenderTexture(788, 840, 24) { name = "MyCharacterPreview" };   // 칸(394×420)의 2배
            myCharacterCamera.targetTexture = _rt;
            _charRender.style.backgroundImage = Background.FromRenderTexture(_rt);
        }
    }
}
