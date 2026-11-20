using UnityEngine;
using UnityEngine.UIElements;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Touching.Phone.UI
{
    /// <summary>
    /// 폰 앱 화면 (Figma weiv-app · Page 1 모바일 세로 / Page 5 모바일 가로, 다크). UI Toolkit.
    /// 화면 하나 = Resources/WeivUI/{이름}.uxml + .uss. 한 번에 하나만 보여 주고 버튼으로 넘긴다.
    ///
    /// - 세로·가로: 화면 루트에 .portrait / .landscape를 붙여 같은 화면을 두 벌 배치로 (폰을 돌리면 스타일만 바뀜)
    /// - 크기: USS 1px = Figma 1pt. 짧은 변(세로면 너비, 가로면 높이)을 Figma 393에 맞춰 키운다
    /// - 개발자 화면: 지금까지의 시험용 버튼·숫자(OnGUI)는 지우지 않고 숨긴다. <b>손가락 세 개로 톡</b>(에디터는 F1)하면 바뀐다.
    ///   관절 계산·전송은 어느 쪽이든 그대로 돈다 (화면만 다름)
    /// RtmwCoreMLRunner가 같은 오브젝트에 자동으로 붙인다.
    /// </summary>
    public class PhoneScreens : MonoBehaviour
    {
        /// <summary>true면 시험용 화면(OnGUI)을 보이고 디자인 화면을 숨긴다</summary>
        public static bool DevHud { get; private set; }

        /// <summary>Figma 01~07 순서. 파일이 아직 없으면 "준비 중" 자리 화면을 보여 준다</summary>
        static readonly string[] Order = { "Splash", "Login", "Profile", "RoleSelect", "Home", "CameraPrep", "DeviceCheck" };
        static readonly string[] Titles = { "01 스플래시", "02 로그인", "03 프로필", "04 역할 선택", "05 홈 · 마이페이지", "06 카메라 · 마이크 준비", "07 장비 확인" };
        const float DesignShortSide = 393f;     // Figma 아이폰 프레임 짧은 변 (pt)
        const string DevPref = "touching.devhud";
        /// <summary>03 프로필에서 입력한 이름·나이 (이 폰에만)</summary>
        public const string NamePref = "weiv.name", AgePref = "weiv.age";
        /// <summary>04 역할 선택: "student" / "teacher", 초대 코드 (이 폰에만)</summary>
        public const string RolePref = "weiv.role", InvitePref = "weiv.invite";

        static void Text(VisualElement tree, string name, string text) { if (tree.Q<Label>(name) is Label l) l.text = text; }

        PanelSettings _panel;
        UIDocument _doc;
        VisualElement _host;
        StyleSheet _theme;
        int _index = -1, _lastW, _lastH;
        bool _touchHeld;
        /// <summary>지금 화면이 폰 방향에 따라 배치를 바꿔야 하면 (05 홈) 여기 등록</summary>
        System.Action<bool> _onLayout;
        /// <summary>지금 화면을 떠날 때 되돌릴 것 (07 센터 스테이지 영상 끄기, 거치 모드 밝기 되돌리기)</summary>
        System.Action _onLeave;
        MountScreen _mount;
        float _kbShift;
        bool _usesCamera;   // 지금 화면이 카메라·관절 계산을 쓰는가 (06·07·거치 모드)     // 키보드 때문에 화면을 올린 만큼 (USS px)

        void Awake()
        {
            DevHud = PlayerPrefs.GetInt(DevPref, 0) == 1;
            // 거치해 두고 아무도 화면을 만지지 않아도 자동 잠금으로 앱이 멈추지 않게 (잠기면 카메라·전송이 멈춤)
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            _panel.sortingOrder = 10;
            _panel.clearColor = false;
            var go = new GameObject("WeivUI");
            go.SetActive(false);                     // 패널을 넣은 뒤 켜야 화면이 붙는다
            go.transform.SetParent(transform, false);
            _doc = go.AddComponent<UIDocument>();
            _doc.panelSettings = _panel;
            go.SetActive(true);
            _theme = Resources.Load<StyleSheet>("WeivUI/Theme");
        }

        void Start()
        {
            _host = _doc.rootVisualElement;
            _host.style.flexGrow = 1;
            ApplyLayout();
            Show(0);
            ApplyDev();
        }

        void Update()
        {
            if (Screen.width != _lastW || Screen.height != _lastH) ApplyLayout();
            if (ToggleRequested()) { DevHud = !DevHud; ApplyDev(); UpdateCamera(); }
            FollowKeyboard();
        }

        /// <summary>
        /// 글자 칸을 눌러 키보드가 올라오면, 그 칸이 키보드 바로 위에 보이게 화면 전체를 올린다 (04 초대 코드처럼 아래쪽 칸).
        /// 칸이 이미 키보드 위에 보이면 그대로. 키보드가 내려가면 부드럽게 제자리로
        /// </summary>
        void FollowKeyboard()
        {
            if (_host == null || _host.childCount == 0) return;
            float target = 0;
#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            if (TouchScreenKeyboard.visible && _panel.scale > 0)
            {
                float kb = TouchScreenKeyboard.area.height / _panel.scale;          // 화면 픽셀 → USS px
                var focused = _host.panel?.focusController?.focusedElement as VisualElement;
                if (kb > 0 && focused != null)
                {
                    float bottom = focused.worldBound.yMax + _kbShift;               // 지금 올린 만큼 되돌린 원래 위치
                    float limit = Screen.height / _panel.scale - kb - 16f;          // 키보드 위 여유 16
                    if (bottom > limit) target = bottom - limit;
                }
            }
#endif
            if (Mathf.Abs(target - _kbShift) < 0.5f && target == 0 && _kbShift == 0) return;
            _kbShift = Mathf.Lerp(_kbShift, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 14f));
            if (Mathf.Abs(_kbShift - target) < 0.5f) _kbShift = target;
            _host[0].style.translate = new Translate(0, -_kbShift);
        }

        /// <summary>세로·가로 스타일과 크기 맞추기</summary>
        void ApplyLayout()
        {
            _lastW = Screen.width; _lastH = Screen.height;
            bool portrait = Screen.height >= Screen.width;
            _panel.scale = Mathf.Min(Screen.width, Screen.height) / DesignShortSide;
            if (_host == null) return;
            _host.EnableInClassList("portrait", portrait);
            _host.EnableInClassList("landscape", !portrait);
            _onLayout?.Invoke(portrait);
        }

        void ApplyDev()
        {
            if (_host != null) _host.style.display = DevHud ? DisplayStyle.None : DisplayStyle.Flex;
            PlayerPrefs.SetInt(DevPref, DevHud ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>손가락 세 개로 톡 (에디터·키보드는 F1). 세 손가락을 다 뗄 때까지 한 번만</summary>
        bool ToggleRequested()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) return true;
            var ts = Touchscreen.current;
            if (ts == null) return false;
            int n = 0;
            foreach (var t in ts.touches) if (t.press.isPressed) n++;
            if (n >= 3 && !_touchHeld) { _touchHeld = true; return true; }
            if (n == 0) _touchHeld = false;
#endif
            return false;
        }

        /// <summary>i번째 화면으로 (0 = 01 스플래시)</summary>
        public void Show(int i)
        {
            if (_host == null || i < 0 || i >= Order.Length) return;
            _index = i;
            _usesCamera = Order[i] == "CameraPrep" || Order[i] == "DeviceCheck";
            UpdateCamera();
            var vta = Resources.Load<VisualTreeAsset>("WeivUI/" + Order[i]);
            VisualElement tree = vta != null ? vta.Instantiate() : Placeholder(Titles[i], i - 1, i + 1 < Order.Length ? i + 1 : -1);
            Mount(tree);
            Wire(i, tree);
            _onLayout?.Invoke(Screen.height >= Screen.width);
        }

        /// <summary>거치 모드 (07 "레슨 룸 입장" 다음): 검은 화면 · 밝기 낮춤 · 두 번 톡하면 07로</summary>
        void ShowMount()
        {
            if (_host == null) return;
            _usesCamera = true; UpdateCamera();
            var m = new MountScreen(_theme, GetComponent<Touching.Phone.Net.PoseSender>(), () => Show(6));
            Mount(m.Root);
            _mount = m;
            m.Enter();
            _onLeave = () => { m.Leave(); _mount = null; };
        }

        /// <summary>
        /// 카메라·관절 계산은 06·07·거치 모드에서만 (또는 개발자 화면을 볼 때). 01~05에서는 꺼서 발열을 줄인다 (11/21)
        /// </summary>
        void UpdateCamera()
        {
            var runner = GetComponent<Touching.Phone.Pose.RtmwCoreMLRunner>();
            if (runner != null) runner.SetCameraNeeded(_usesCamera || DevHud);
        }

        /// <summary>앱이 뒤로 가면 거치 모드 밝기를 되돌리고, 돌아오면 다시 낮춤</summary>
        void OnApplicationPause(bool paused)
        {
            if (_mount == null) return;
            if (paused) _mount.Leave(); else _mount.Enter();
        }

        /// <summary>아직 없는 화면 (Figma 08~ 레슨 룸·설정·채팅 등) → "준비 중" 자리, ← 이전은 back 화면으로</summary>
        void ShowPlaceholder(string title, int back)
        {
            if (_host == null) return;
            _usesCamera = false; UpdateCamera();
            Mount(Placeholder(title + " · 준비 중", back, -1));
        }

        void Mount(VisualElement tree)
        {
            var leave = _onLeave;
            _onLeave = null;
            leave?.Invoke();
            _onLayout = null;
            _host.Clear();
            _kbShift = 0;
            tree.style.position = Position.Absolute;
            tree.StretchToParentSize();
            _host.Add(tree);
        }

        /// <summary>화면별 버튼 연결</summary>
        void Wire(int i, VisualElement tree)
        {
            switch (Order[i])
            {
                case "Splash":
                    Click(tree.Q("start"), () => Show(1));
                    new SplashIntro(tree);   // 로고가 날아와 앉는 등장 움직임
                    break;
                case "Login":
                    // 지금은 화면만: 어느 로그인이든 → 03 프로필 (Figma 연결 그대로). 실제 로그인은 앱 서버·SDK를 C와 정한 뒤
                    foreach (var n in new[] { "kakao", "google", "apple", "naver", "email" }) Click(tree.Q(n), () => Show(2));
                    Click(tree.Q("signin"), () => Show(4));   // 이미 계정이 있나요? 로그인 → 05 홈
                    tree.Q("stage")?.Add(new Stage3DView());   // 3D 무대 (손가락으로 돌려 보기)
                    break;
                case "Profile":
                {
                    // 이름·나이는 이 폰에만 저장 (서버로 보내지 않음. 로그인 연결 때 C와 다시 정함)
                    var name = tree.Q<TextField>("name");
                    var hint = tree.Q("name-hint");
                    var wheel = new AgeWheel(PlayerPrefs.GetInt(AgePref, 21));
                    tree.Q("wheel")?.Add(wheel);
                    if (name != null)
                    {
                        name.value = PlayerPrefs.GetString(NamePref, "");
                        void Hint() { if (hint != null) hint.style.display = string.IsNullOrEmpty(name.value) ? DisplayStyle.Flex : DisplayStyle.None; }
                        name.RegisterValueChangedCallback(_ => Hint());
                        Hint();
                    }
                    Click(tree.Q("back"), () => Show(1));
                    Click(tree.Q("next"), () =>
                    {
                        if (name != null) PlayerPrefs.SetString(NamePref, name.value.Trim());
                        PlayerPrefs.SetInt(AgePref, wheel.Value);
                        PlayerPrefs.Save();
                        Show(3);
                    });
                    break;
                }
                case "RoleSelect":
                {
                    // 역할: 카드를 누르면 고른 쪽이 밝아지고 아래 설명이 바뀐다 (Figma 변형 182:743 / 182:778). 이 폰에만 저장
                    var pick = tree.Q("pick");
                    var invite = tree.Q<TextField>("invite");
                    var inviteHint = tree.Q("invite-hint");
                    string role = PlayerPrefs.GetString(RolePref, "student");
                    void SetRole(string r)
                    {
                        role = r;
                        bool student = r == "student";
                        pick?.EnableInClassList("student", student);
                        pick?.EnableInClassList("teacher", !student);
                        Text(tree, "benefit-title", student ? "수강생으로 시작하면" : "강사로 시작하면");
                        Text(tree, "benefit-1", student ? "강사 시범과 내 동작을 3D로 겹쳐 비교" : "수강생 동작 중 차이 큰 구간 자동 검토");
                        Text(tree, "benefit-2", student ? "교정 포인트만 골라 구간 반복 연습" : "포인트 마크와 코멘트로 바로 교정");
                        Text(tree, "benefit-3", student ? "수업 전 기본 동작 영상 미리 따라하기" : "목표 자세를 원격으로 보내 확인");
                    }
                    SetRole(role);
                    Click(tree.Q("card-student"), () => SetRole("student"));
                    Click(tree.Q("card-teacher"), () => SetRole("teacher"));
                    if (invite != null)
                    {
                        // 초대 코드는 지금은 적어 두기만 (확인은 서버가 생기면 C와. 그래서 Figma의 "확인됨" 칩은 아직 안 보임)
                        invite.value = PlayerPrefs.GetString(InvitePref, "");
                        void Hint() { if (inviteHint != null) inviteHint.style.display = string.IsNullOrEmpty(invite.value) ? DisplayStyle.Flex : DisplayStyle.None; }
                        invite.RegisterValueChangedCallback(e => { var up = e.newValue.ToUpperInvariant(); if (up != e.newValue) invite.SetValueWithoutNotify(up); Hint(); });
                        Hint();
                    }
                    Click(tree.Q("back"), () => Show(2));
                    Click(tree.Q("start"), () =>
                    {
                        PlayerPrefs.SetString(RolePref, role);
                        if (invite != null) PlayerPrefs.SetString(InvitePref, invite.value.Trim());
                        PlayerPrefs.Save();
                        Show(4);
                    });
                    break;
                }
                case "Home":
                {
                    // 이름·역할만 03·04에서 넣은 실제 값, 나머지는 Figma 데모 값
                    string name = PlayerPrefs.GetString(NamePref, "");
                    if (string.IsNullOrWhiteSpace(name)) name = "김지우";
                    var home = new HomeScreen(tree, name.Trim(), PlayerPrefs.GetString(RolePref, "student"), (go, title) =>
                    {
                        if (go == HomeScreen.Go.Prep) Show(5);              // 06 카메라·마이크 준비
                        else ShowPlaceholder(title, 4);                      // 레슨 룸·설정·채팅 등은 08~에서
                    });
                    _onLayout = home.Arrange;
                    break;
                }
                case "DeviceCheck":
                {
                    // 내 카메라 칸에 센터 스테이지 영상을 쓰는 동안만 Swift가 영상을 만든다 (떠날 때 끔)
                    var runner = GetComponent<Touching.Phone.Pose.RtmwCoreMLRunner>();
                    if (runner != null) runner.RequestCenterStageTexture(true);
                    Touching.Phone.Net.PhoneMic.Use(true);       // 입력 레벨 (결정 0014)
                    _onLeave = () => { if (runner != null) runner.RequestCenterStageTexture(false); Touching.Phone.Net.PhoneMic.Use(false); };
                    var check = new DeviceCheckScreen(tree, runner, () => Show(4), () => Show(5), title => ShowPlaceholder(title, 6), ShowMount);
                    _onLayout = check.Arrange;
                    break;
                }
                case "CameraPrep":
                {
                    // 전신 인식 %·뼈대는 이 오브젝트의 RTMW 결과로, 카메라 Off는 관절 전송을 멈춤 (PoseSender.Paused)
                    Touching.Phone.Net.PhoneMic.Use(true);       // 소리 크기 점 (처음이면 iOS가 마이크 권한을 물음)
                    _onLeave = () => Touching.Phone.Net.PhoneMic.Use(false);
                    var prep = new CameraPrepScreen(tree, GetComponent<Touching.Phone.Pose.RtmwCoreMLRunner>(), () => Show(4), () => Show(6));
                    _onLayout = prep.Arrange;
                    break;
                }
            }
        }

        /// <summary>누르기 (UiKit.Tap: 터치를 붙잡지 않아 스크롤을 막지 않음)</summary>
        static void Click(VisualElement e, System.Action a) => UiKit.Click(e, a);

        /// <summary>아직 만들지 않은 화면 자리 (이전·다음으로 흐름만 확인)</summary>
        VisualElement Placeholder(string titleText, int prev, int next)
        {
            var root = new VisualElement();
            if (_theme != null) root.styleSheets.Add(_theme);
            var screen = new VisualElement();
            screen.AddToClassList("screen");
            screen.AddToClassList("placeholder");
            var bg = new VisualElement { pickingMode = PickingMode.Ignore };
            bg.AddToClassList("bg");
            screen.Add(bg);
            var title = new Label(titleText);
            title.AddToClassList("placeholder__title");
            var desc = new Label("이 화면은 다음 단계에서 만듭니다\n(Figma weiv-app 세로·가로)");
            desc.AddToClassList("placeholder__desc");
            screen.Add(title);
            screen.Add(desc);
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            if (prev >= 0) row.Add(TextButton("← 이전", () => Show(prev)));
            if (next >= 0) row.Add(TextButton("다음 →", () => Show(next)));
            screen.Add(row);
            root.Add(screen);
            return root;
        }

        static VisualElement TextButton(string text, System.Action a)
        {
            var b = new Label(text)
            {
                style =
                {
                    paddingLeft = 18, paddingRight = 18, paddingTop = 10, paddingBottom = 10,
                    marginLeft = 6, marginRight = 6,
                    borderTopLeftRadius = 20, borderTopRightRadius = 20, borderBottomLeftRadius = 20, borderBottomRightRadius = 20,
                    backgroundColor = new Color(1, 1, 1, 0.08f), fontSize = 14,
                }
            };
            Click(b, a);
            return b;
        }
    }
}
