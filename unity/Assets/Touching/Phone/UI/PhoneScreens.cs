using System.Runtime.InteropServices;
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
        const float DesignLongSide = 852f;      // Figma 가로 프레임 긴 변 (pt)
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
        /// <summary>시나리오 버전 화면 (Figma 903:1534 모바일). null이면 예전 01~07 흐름</summary>
        WeivScreen _weiv;
        string _weivName = "", _reviewBack = "Choose";
        /// <summary>안전 영역 (위, 아래, 왼쪽, 오른쪽) · 화면 단위(USS px). 시나리오 화면이 다이내믹 아일랜드·홈 막대를 피하는 데 씀</summary>
        public static Vector4 SafeInsets { get; private set; }
        float _kbShift;     // 키보드 때문에 화면을 올린 만큼 (USS px)
        bool _usesCamera;   // 지금 화면이 카메라·관절 계산을 쓰는가 (06·07·거치 모드)

        /// <summary>
        /// true = 라이트 모드. 아이폰 설정(다크/라이트)을 따른다 (11/21 범관 결정). 에디터는 F2로 바꿔 본다.
        /// 화면 루트에 .light / .dark를 붙이고(USS), 코드로 쌓는 화면은 UiKit.Light로 색을 고른 뒤 다시 그린다
        /// </summary>
        public static bool Light { get; private set; }
        System.Action _reshow;      // 모드가 바뀌면 지금 화면을 다시 그리는 방법
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int Rtmw_IsDarkMode();
#endif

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
            // 12/10 폰: iOS 키보드 위 입력 띠가 로그인 칸을 가림 → 띠를 숨기고 글자는 칸 안에서 보이게 (FollowKeyboard가 칸을 키보드 위로 올림)
            TouchScreenKeyboard.hideInput = true;
            _host = _doc.rootVisualElement;
            _host.AddToClassList("weiv-host");             // 가로 배경을 화면 전체에 (Theme.uss .weiv-host)
            if (_theme != null) _host.styleSheets.Add(_theme);
            _host.style.flexGrow = 1;
            ApplyLayout();
            Light = ReadLight();
            ApplyTheme();
            Go(StartScreen());    // 12/9 시나리오 버전부터 (예전 01~07은 로그인 화면 로고를 3초 눌러서)
            ApplyDev();
        }

        void Update()
        {
            if (Screen.width != _lastW || Screen.height != _lastH || Screen.safeArea != _lastSafe || Screen.orientation != _lastOrient) ApplyLayout();
            if (ToggleRequested()) { DevHud = !DevHud; ApplyDev(); UpdateCamera(); }
            FollowKeyboard();
            CheckTheme();
            if (_mount == null) _weiv?.Tick();
        }

        // ───────────── 다크 / 라이트 ─────────────

#if !(UNITY_IOS && !UNITY_EDITOR)
        static bool _editorLight;   // 에디터·안드로이드: F2로 바꿔 보기
#endif

        bool ReadLight()
        {
#if UNITY_IOS && !UNITY_EDITOR
            return Rtmw_IsDarkMode() == 0;
#else
            return _editorLight;
#endif
        }

        /// <summary>매 프레임 아이폰 설정을 확인 (값 하나 읽기라 가벼움 · 11/21 "1초 딜레이" → 0.5초 간격을 없앰). 에디터는 F2</summary>
        void CheckTheme()
        {
#if ENABLE_INPUT_SYSTEM && UNITY_EDITOR
            if (Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame) _editorLight = !_editorLight;
#endif
            bool light = ReadLight();
            if (light == Light) return;
            Light = light;
            ApplyTheme();
            _reshow?.Invoke();       // 코드로 쌓은 화면(05~07)만 색을 새로 골라 다시 그림. 01~04는 .light 클래스만으로 바로 바뀜
        }

        void ApplyTheme()
        {
            UiKit.IsLight = Light;
            if (_host == null) return;
            _host.EnableInClassList("light", Light);
            _host.EnableInClassList("dark", !Light);
            ApplyHostColor();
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
        Rect _lastSafe;
        ScreenOrientation _lastOrient;
        VisualElement _tree;    // 지금 화면
        bool _ignoreIsland;     // 가로에서 카메라 쪽을 비우지 않는 화면 (지금은 없음: 화면마다 다르면 넘어갈 때 크기가 튐)

        void ApplyLayout()
        {
            _lastW = Screen.width; _lastH = Screen.height; _lastSafe = Screen.safeArea; _lastOrient = Screen.orientation;
            bool portrait = Screen.height >= Screen.width;
            if (portrait) _panel.scale = Screen.width / DesignShortSide;
            else if (_ignoreIsland) _panel.scale = Screen.height / DesignShortSide;   // 예전처럼 화면 폭 전체, 줄이지 않음
            else
            {
                // 가로: 카메라(다이내믹 아일랜드)가 있는 쪽만 안전 영역 폭만큼 비우고, 나머지에 Figma 852pt가 들어가게 (11/21 폰: 노치 쪽이 잘림)
                float inset = IslandInsetPx();
                _panel.scale = Mathf.Min((Screen.width - inset) / DesignLongSide, Screen.height / DesignShortSide);
            }
            {
                var sa = Screen.safeArea;
                float k = _panel.scale > 0 ? _panel.scale : 1f;
                SafeInsets = new Vector4((Screen.height - sa.yMax) / k, sa.yMin / k, sa.xMin / k, (Screen.width - sa.xMax) / k);
            }
            if (_host == null) return;
            _host.EnableInClassList("portrait", portrait);
            _host.EnableInClassList("landscape", !portrait);
            PlaceTree();
            ApplyHostColor();
            _onLayout?.Invoke(portrait);
        }

        /// <summary>가로에서 카메라 쪽 안전 영역 폭 (화면 픽셀). iOS는 양쪽을 똑같이 주므로 큰 쪽 하나만 쓴다</summary>
        static float IslandInsetPx()
        {
            var sa = Screen.safeArea;
            return Mathf.Max(0f, Mathf.Max(sa.xMin, Screen.width - sa.xMax));
        }

        /// <summary>세로는 화면 가득, 가로는 852×393 디자인 칸을 카메라 반대쪽으로 비켜 가운데에</summary>
        void PlaceTree()
        {
            if (_tree == null) return;
            bool portrait = Screen.height >= Screen.width;
            if (portrait)
            {
                _tree.style.left = 0; _tree.style.top = 0; _tree.style.right = 0; _tree.style.bottom = 0;
                _tree.style.width = StyleKeyword.Auto; _tree.style.height = StyleKeyword.Auto;
                return;
            }
            float s = _panel.scale;
            if (_ignoreIsland || _mount != null || _weiv != null)   // 거치 모드: 화면 전체가 검정이라 아일랜드를 피할 것이 없음 → 글자가 화면 정중앙에
            {
                _tree.style.left = 0; _tree.style.top = 0; _tree.style.right = 0; _tree.style.bottom = 0;
                _tree.style.width = StyleKeyword.Auto; _tree.style.height = StyleKeyword.Auto;
                return;
            }
            float W = Screen.width / s, H = Screen.height / s, inset = IslandInsetPx() / s;
            // Unity LandscapeLeft = 세로에서 반시계로 돌림 → 폰 윗부분(카메라)이 왼쪽
            bool islandLeft = Screen.orientation != ScreenOrientation.LandscapeRight;
            float left = (islandLeft ? inset : 0f) + (W - inset - DesignLongSide) / 2f;
            _tree.style.left = left; _tree.style.top = (H - DesignShortSide) / 2f;
            _tree.style.right = StyleKeyword.Auto; _tree.style.bottom = StyleKeyword.Auto;
            _tree.style.width = DesignLongSide; _tree.style.height = DesignShortSide;
        }

        /// <summary>디자인 칸 밖(가로의 카메라 쪽 띠)은 화면 바탕색으로 (안 그러면 뒤의 AR 카메라 화면이 보임)</summary>
        void ApplyHostColor()
        {
            if (_host == null) return;
            _host.EnableInClassList("mount", _mount != null);
            // 거치 모드는 화면 전체 검정: 가로 배경 그림(.weiv-host.landscape.light 등)이 USS 우선순위로 이기므로 코드에서 직접 지움 (11/21 폰: 띠에 밝은 배경이 보임)
            _host.style.backgroundImage = _mount != null ? new StyleBackground(StyleKeyword.None) : new StyleBackground(StyleKeyword.Null);
            bool portrait = Screen.height >= Screen.width;
            if (_mount == null && _weiv != null)
            {
                // 시나리오 화면은 스스로 바탕을 그린다. QR 스캔 · 후면 카메라는 비워서 뒤의 AR 카메라 화면이 보이게
                _host.style.backgroundImage = new StyleBackground(StyleKeyword.None);
                _host.style.backgroundColor = _weiv.SeeThrough ? new Color(0, 0, 0, 0) : (Color)WeivScreen.Paper;
                return;
            }
            Color32 c = _mount != null ? new Color32(0, 0, 0, 255)
                : Light ? (portrait ? new Color32(0xEC, 0xEE, 0xE8, 255) : new Color32(0xF8, 0xF5, 0xF8, 255))
                : (portrait ? new Color32(0x05, 0x05, 0x05, 255) : new Color32(0x06, 0x08, 0x0E, 255));
            _host.style.backgroundColor = (Color)c;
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
            _weiv = null; _weivName = "";
            SetRotates(true);
            // 모든 화면이 같은 크기·위치 (06만 빼면 05 → 06에서 화면이 커지며 튀었음, 11/21). 예외가 필요하면 여기 화면 이름을 넣는다
            bool ignore = false;
            if (ignore != _ignoreIsland) { _ignoreIsland = ignore; ApplyLayout(); }
            // 모드가 바뀌면 다시 그릴 화면: 색을 코드로 정하는 05~07만 (01~04는 USS라 클래스만 바꾸면 됨, 01 등장 움직임도 다시 안 나옴)
            _reshow = Order[i] == "Home" || Order[i] == "CameraPrep" || Order[i] == "DeviceCheck" ? () => Show(i) : (System.Action)null;
            _usesCamera = Order[i] == "CameraPrep" || Order[i] == "DeviceCheck";
            UpdateCamera();
            var vta = Resources.Load<VisualTreeAsset>("WeivUI/" + Order[i]);
            VisualElement tree = vta != null ? vta.Instantiate() : Placeholder(Titles[i], i - 1, i + 1 < Order.Length ? i + 1 : -1);
            Mount(tree);
            Wire(i, tree);
            _onLayout?.Invoke(Screen.height >= Screen.width);
        }

        Touching.Phone.Net.PoseSender Sender => GetComponent<Touching.Phone.Net.PoseSender>();

        /// <summary>
        /// 시나리오 버전 화면으로 (Figma weiv-app 903:1534 모바일, 수강생 시나리오 수정안5):
        /// Login → Choose → QrGuide → QrScan → Camera(촬영 중 · 30초 뒤 거치 모드) / ReviewList → ReviewPlay(arg = 파트 번호 순서)
        /// </summary>
        public void Go(string name, int arg = 0)
        {
            if (_host == null) return;
            WeivScreen s;
            switch (name)
            {
                case "Start": s = new WeivSplash(() => Go(Touching.Phone.Net.LessonClient.LoggedIn ? "Choose" : "Login")); break;
                case "Login": s = new WeivLogin(n => Go(n), () => Show(0)); break;
                case "Choose": s = new WeivChoose(n => Go(n)); break;
                case "QrGuide": s = new WeivQrGuide(n => Go(n), Sender); break;
                case "QrScan": s = new WeivQrScan(n => Go(n), Sender); break;
                case "ConnectCode": s = new WeivConnectCode(n => Go(n), Sender); break;
                case "Camera": s = new WeivCamera(n => Go(n), Sender, () => ShowMount(() => Go("Camera"))); break;
                case "ReviewList":
                    if (_weivName != "ReviewPlay" && _weivName != "ReviewList" && _weivName.Length > 0) _reviewBack = _weivName;
                    s = new WeivReviewList(Go, _reviewBack); break;
                case "ReviewPlay": s = new WeivReviewPlay(Go, arg); break;
                default: Debug.LogWarning("[PhoneScreens] 없는 화면: " + name); return;
            }
            _index = -1;
            _reshow = null;                      // 이 시안은 밝은 색 한 벌
            _weivName = name;
            _ignoreIsland = true;
            SetRotates(s.Rotates);
            _usesCamera = s.UsesCamera;
            UpdateCamera();
            _weiv = s;
            ApplyLayout();
            Mount(s.Root);
            _onLeave = s.Leave;
            s.Enter();
            ApplyHostColor();
        }

        /// <summary>
        /// 처음 화면. 보통 Login. 화면 확인용으로 환경 변수 WEIV_SCREEN(아이폰) 또는 실행 인자 <c>-weivScreen 이름</c>(에디터·Mac)을 주면 그 화면부터
        /// (Mac에서 <c>xcrun devicectl device process launch --environment-variables '{"WEIV_SCREEN":"ReviewList"}' … com.touching.weiv</c>.
        /// Unity iOS는 실행 인자를 넘겨주지 않아서 환경 변수로)
        /// </summary>
        static string StartScreen()
        {
            var env = System.Environment.GetEnvironmentVariable("WEIV_SCREEN");
            if (!string.IsNullOrEmpty(env)) return env;
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "-weivScreen") return args[i + 1];
            // 12/10 Figma: 시작 화면(터치해 시작) → 로그인. 출입증이 있으면 터치 뒤 고르기 화면으로. 로그아웃은 복습 목록 아래 "계정 · 로그아웃"
            // 로그인 화면의 "로그인 상태 유지"를 안 켰으면 앱을 새로 켤 때 출입증을 지운다 (전시 폰을 여러 사람이 씀)
            if (PlayerPrefs.GetInt(WeivLogin.KeepPref, 0) == 0) Touching.Phone.Net.LessonClient.Logout();
            return "Start";
        }

        /// <summary>카메라를 안 쓰는 시나리오 화면은 세로로 고정, 촬영 화면은 폰을 따라 돌아감 (관절 계산은 화면 방향과 상관없이 ARKit 중력으로)</summary>
        static void SetRotates(bool rotates)
        {
            if (rotates)
            {
                Screen.autorotateToPortrait = true;
                Screen.autorotateToLandscapeLeft = true;
                Screen.autorotateToLandscapeRight = true;
                if (Screen.orientation != ScreenOrientation.AutoRotation) Screen.orientation = ScreenOrientation.AutoRotation;
            }
            else if (Screen.orientation != ScreenOrientation.Portrait) Screen.orientation = ScreenOrientation.Portrait;
        }

        /// <summary>거치 모드 (07 "레슨 룸 입장" 다음): 검은 화면 · 밝기 낮춤 · 두 번 톡하면 07로</summary>
        void ShowMount() => ShowMount(() => Show(6));

        void ShowMount(System.Action back)
        {
            if (_host == null) return;
            if (_ignoreIsland && _weiv == null) { _ignoreIsland = false; ApplyLayout(); }
            _usesCamera = true; UpdateCamera();
            _reshow = null;          // 거치 모드는 늘 검은 화면
            var m = new MountScreen(_theme, GetComponent<Touching.Phone.Net.PoseSender>(), back);
            Mount(m.Root);
            _mount = m;
            PlaceTree();
            ApplyHostColor();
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
            if (_ignoreIsland) { _ignoreIsland = false; ApplyLayout(); }
            _usesCamera = false; UpdateCamera();
            _reshow = null;          // 준비 중 화면은 USS만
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
            _tree = tree;
            _host.Add(tree);
            PlaceTree();
            ApplyHostColor();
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
                    Touching.Phone.Net.PhoneMic.Use(true);       // 입력 레벨 표시만 (결정 0015 보류)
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
