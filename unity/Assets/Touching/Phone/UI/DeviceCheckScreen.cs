using System;
using UnityEngine;
using UnityEngine.UIElements;
using Touching.Phone.Net;
using Touching.Phone.Pose;
using static Touching.Phone.UI.UiKit;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 07 장비 확인 (Figma 세로 29:54 · 가로 500:938). 거치하기 전, 폰을 손에 들고 마지막으로 보는 화면.
    ///
    /// - 내 카메라: 센터 스테이지 영상(사람만 잘라 낸 480p, #145)에 내 뼈대를 겹쳐 실시간으로. 영상이 없으면(에디터) 옅은 예시 자세
    /// - 카메라·마이크 스위치: 06과 같음 (카메라 Off = 카메라·인식·전송 모두 멈춤). 마이크·입력 레벨은 실제 폰 마이크 (표시만, 보내지 않음 · 결정 0015 보류)
    /// - 레슨 녹화 동의: 이 폰에만 저장, 기본 Off (서버·강사 쪽 연결은 C와 정함)
    /// - 노트북 연결 (Figma "호스트 승인" 자리): 실제 전송 상태. 결정 0012 hello가 들어오면 "승인"이 실제 값이 된다
    /// - 레슨 룸 입장 → 거치 모드 (화면 끔. 거치하면 폰 화면은 아무도 안 봄)
    /// 세로는 한 줄 스크롤 + 아래 고정 버튼·메뉴, 가로는 Figma 두 칸 배치 (Figma 가로엔 입장 버튼이 없어 오른쪽 칸 맨 아래에 둠)
    /// </summary>
    public class DeviceCheckScreen
    {
        public const string ConsentPref = "weiv.recConsent";

        // 내 카메라 칸: 세로 화면은 영상(센터 스테이지 3:4)이 꽉 차게 세로로 길게 (11/21 범관 결정, Figma 267 → 474),
        // 가로 화면은 영상도 가로(16:9)라 Figma 크기 그대로
        const float StageW = 356.35f, StageHLand = 267.26f, StageHPort = 354.31f * 4f / 3f + 2.04f;
        // 가로: 위 메뉴·내 카메라·노트북 연결 세 칸을 같은 너비(왼쪽 칸 396)로 맞추고, 카메라 칸은 영상과 같은 16:9 (11/21 범관)
        // 왼쪽 칸 너비 396 (오른쪽 칸 앞까지 다 씀, 11/21 "내 카메라가 너무 작아" → 312.7에서 넓힘) = 356.35 × 1.1113
        const float LandScale = 396f / 356.35f, StageHWide = 354.31f * 9f / 16f + 2.04f;
        const float PortGrow = StageHPort - StageHLand;     // 세로에서 아래 칸들이 내려가는 만큼 (약 207)
        VisualElement _stageBg;

        readonly RtmwCoreMLRunner _runner;
        readonly PoseSender _sender;
        readonly ScrollView _main, _right;
        readonly VisualElement _mainPage, _rightPage, _screen, _footer, _status;
        readonly VisualElement _nav, _header, _stage, _settings, _consent, _host, _cta;

        // 내 카메라
        readonly VisualElement _stageInner, _videoBox;
        readonly Image _video;
        readonly VideoSkeleton _overlay, _demo;
        readonly Label _stageChip, _offNote;
        readonly int[] _info = new int[5];
        Texture2D _tex;
        IntPtr _ptr;
        int _lastCount = -1;
        float _lastVideoTime = -10f;

        // 마이크 (입력 레벨 표시만 · 결정 0015 보류)
        readonly VisualElement[] _mic = new VisualElement[20];
        readonly Label _db;

        // 노트북 연결
        readonly Label _hostSub, _hostChip;
        readonly VisualElement _hostDot;

        // #119 QR 찾는 중 안내 (내 카메라 칸 아래쪽 띠)
        readonly VisualElement _qrBar;
        readonly Label _qrText;

        public DeviceCheckScreen(VisualElement tree, RtmwCoreMLRunner runner, Action home, Action prep, Action<string> placeholder, Action enterRoom)
        {
            _runner = runner;
            _sender = runner != null ? runner.GetComponent<PoseSender>() : null;
            _screen = tree.Q("screen");
            _status = tree.Q("statusbar");
            _footer = tree.Q("footer");
            _main = tree.Q<ScrollView>("scroll-main");
            _right = tree.Q<ScrollView>("scroll-right");
            Scroll(_main); Scroll(_right);
            _mainPage = Page(_main, 393, 1092 + PortGrow);
            _rightPage = Page(_right, 396, 380);

            // ── 위 메뉴 (세로 18,70 · 356×48): 입장 준비가 켜짐 ──
            _nav = Section(null, 356.35f, 48);
            var bar = Box(_nav, 0, 0, 356.35f, 48, "glass"); Radius(bar, 23.8f); bar.style.backgroundColor = GlassBg; Border(bar, 1, GlassLine);
            var pill = Box(_nav, 92, 5, 85.01f, 37.42f); Radius(pill, 18.7f); pill.style.backgroundColor = Ink2;
            T(_nav, 42, 15.5f, "홈", "r", 11.84f, Dim, -0.14f);
            T(_nav, 112.5f, 15.5f, "입장 준비", "r", 11.84f, IsLight ? C(0xF6ECF2) : C(0x050505), -0.14f);
            T(_nav, 203.5f, 15.5f, "레슨 룸", "r", 11.84f, Dim, -0.14f);
            T(_nav, 297, 15.5f, "설정", "r", 11.84f, Dim, -0.14f);
            Hot(_nav, 4, 4, 87, 40, home);
            Hot(_nav, 91, 4, 87, 40, prep);
            Hot(_nav, 179, 4, 87, 40, () => placeholder("레슨 룸"));
            Hot(_nav, 266, 4, 87, 40, () => placeholder("설정"));

            // ── 제목 줄 (세로 18,134) ──
            _header = CameraPrepScreen.Header(_mainPage, "Device check", "장비 점검 · 호스트 승인", 10, prep);

            // ── 내 카메라 (세로 18,197 · 356×267) ──
            _stage = Section(null, StageW, StageHLand);
            _stageBg = Img(_stage, 0, 0, StageW, StageHLand, "stage_bg");
            _stageInner = Box(_stage, 1, 1, StageW - 2.04f, StageHLand - 2.04f); Radius(_stageInner, 29.53f);
            _stageInner.style.overflow = Overflow.Hidden;
            _demo = new VideoSkeleton(new Color(0.85f, 0.85f, 0.85f, 0.82f), 0.03f);   // Figma 무대(354×265) 비율 그대로, 칸 가운데
            Pos(_demo, 0, 0, 354.31f, 265.22f); _stageInner.Add(_demo);
            _demo.SetDemoTPose();
            _videoBox = Box(_stageInner, 0, 0, 10, 10);
            _video = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore }; Fill(_video); _videoBox.Add(_video);
            // Swift(Core Image)가 위 줄부터 쓴 Metal 그림을 Unity는 아래부터 읽어서 위아래가 뒤집혀 보인다 → 영상만 위아래로 다시 뒤집음 (11/21 폰 확인)
            _video.style.scale = new Scale(new Vector3(1, -1, 1));
            _overlay = new VideoSkeleton(new Color(0.85f, 0.85f, 0.85f, 0.9f), 0.016f); Fill(_overlay); _videoBox.Add(_overlay);
            _videoBox.style.display = DisplayStyle.None;
            // 카메라가 꺼졌을 때 칸 가운데 안내 (11/21 범관 요청)
            _offNote = Lbl("카메라가 꺼져 있습니다", "m", 15, Dim, -0.15f);
            _offNote.style.position = Position.Absolute;
            _offNote.style.left = 0; _offNote.style.right = 0; _offNote.style.top = 0; _offNote.style.bottom = 0;
            _offNote.style.unityTextAlign = TextAnchor.MiddleCenter;
            _offNote.style.display = DisplayStyle.None;
            _stage.Add(_offNote);
            var chip = Box(_stage, 16, 16, 132.61f, 27.74f); Radius(chip, 13.87f); chip.style.backgroundColor = new Color(0, 0, 0, 0.45f);
            chip.style.paddingLeft = 15; chip.style.paddingRight = 15; chip.style.width = StyleKeyword.Auto;
            chip.style.justifyContent = Justify.Center;
            _stageChip = Lbl("내 카메라 · 시뮬레이션", "r", 10.89f, Color.white, -0.13f); chip.Add(_stageChip);

            // #119 QR 찾는 중: 카메라 칸 아래쪽 띠 (안내 + 취소). 칸 높이가 세로·가로에서 달라 bottom으로 붙임
            _qrBar = new VisualElement { pickingMode = PickingMode.Position };
            _qrBar.style.position = Position.Absolute;
            _qrBar.style.left = 12; _qrBar.style.right = 12; _qrBar.style.bottom = 12; _qrBar.style.height = 54;
            _qrBar.style.backgroundColor = new Color(0, 0, 0, 0.62f); Radius(_qrBar, 18);
            _qrBar.style.display = DisplayStyle.None;
            _stage.Add(_qrBar);
            _qrText = T(_qrBar, 16, 10, "", "r", 11.5f, Color.white, -0.13f);
            _qrText.style.width = 240; _qrText.style.whiteSpace = WhiteSpace.Normal;
            var qrCancel = Box(_qrBar, 0, 11, 64, 32); qrCancel.style.right = 11; qrCancel.style.left = StyleKeyword.Auto;
            qrCancel.pickingMode = PickingMode.Position; Radius(qrCancel, 16); qrCancel.style.backgroundColor = White(0.18f);
            CT(qrCancel, 0, 0, 64, 32, "취소", "m", 11.5f, Color.white, -0.12f);
            Click(qrCancel, () => _sender?.ScanQr(false));

            // ── 카메라·마이크 (세로 18,479 · 356×234) ──
            _settings = Section(null, 356.35f, 234.17f);
            var card = Box(_settings, 0, 0, 356.35f, 234.17f, "glass"); Radius(card, 26.47f); card.style.backgroundColor = GlassBg; Border(card, 1, GlassLine);
            T(_settings, 20, 31.5f, "카메라", "r", 14.2f, Ink2, -0.17f);
            T(_settings, 20, 55, "3D 자세 추정", "r", 11.36f, Dim, -0.136f);
            new PrepSwitch(_settings, 260, 29, !RtmwCoreMLRunner.CameraOff, on => { _runner?.SetCameraOn(on); PoseSender.Paused = !on; });
            Line(_settings, 20, 82, 317.66f, IsLight ? C(0x0E0F12, 0.1f) : White(0.1f));
            T(_settings, 20, 106.5f, "마이크", "r", 14.2f, Ink2, -0.17f);
            T(_settings, 20, 130, "통화 · 카운트", "r", 11.36f, Dim, -0.136f);
            for (int i = 0; i < 20; i++) _mic[i] = Circle(_settings, 99 + 8.105f * i, 202, 5.05f, Green);
            new PrepSwitch(_settings, 260, 103, PhoneMic.Enabled, PhoneMic.SetEnabled);
            Line(_settings, 20, 157, 317.66f, IsLight ? C(0x0E0F12, 0.1f) : White(0.1f));
            T(_settings, 20, 171, "입력 레벨", "r", 11.36f, Dim, -0.136f);
            _db = T(_settings, 180, 171, "", "r", 12.22f, Ink2, 0, outfit: true);
            _db.style.width = 152; _db.style.unityTextAlign = TextAnchor.UpperRight;

            // ── 레슨 녹화 동의 (세로 18,727 · 356×100, 빨간 카드) ──
            _consent = Section(null, 356, 100);
            Img(_consent, 0, 0, 356, 100, "card_consent");
            T(_consent, 21, 33.5f, "레슨 녹화 동의", "r", 14.2f, Color.white, -0.17f);
            T(_consent, 21, 57, "기본 OFF · 동의해도 강사가 시작해야 녹화", "r", 11.36f, White(0.75f), -0.136f);
            new PrepSwitch(_consent, 259, 30, PlayerPrefs.GetInt(ConsentPref, 0) == 1, on =>
            {
                PlayerPrefs.SetInt(ConsentPref, on ? 1 : 0);
                PlayerPrefs.Save();
            }, onTrack: new Color(1, 1, 1, 0.92f), offTrack: new Color(0, 0, 0, 0.22f), onKnob: C(0xE9067F), offText: IsLight ? C(0x0E0F12) : Color.white);

            // ── 노트북 연결 (세로 18,842 · 356×73, Figma "호스트 승인") ──
            _host = Section(null, 356.35f, 73);
            var hc = Box(_host, 0, 0, 356.35f, 73, "glass"); Radius(hc, 26.47f); hc.style.backgroundColor = GlassBg; Border(hc, 1, GlassLine);
            T(_host, 20, 19.5f, "노트북 연결", "r", 12.31f, Ink2Alpha(0.95f), -0.148f);
            T(_host, 96, 21, "눌러서 자리 바꾸기 · QR", "r", 9.5f, Dim, -0.11f);   // #178 · #119 Figma에 없음 (11/23 촬영용)
            hc.pickingMode = PickingMode.Position;
            Click(hc, ShowCamPicker);
            _hostSub = T(_host, 20, 41, "", "r", 11.36f, Dim, -0.136f);
            // 오른쪽 상태 칩(약 x 247~) 밑으로 들어가지 않게 폭을 정하고, 넘치면 "…" (#178, 11/23 에디터)
            _hostSub.style.width = 222; _hostSub.style.overflow = Overflow.Hidden;
            _hostSub.style.whiteSpace = WhiteSpace.NoWrap; _hostSub.style.textOverflow = TextOverflow.Ellipsis;
            var hchip = Box(_host, 0, 21, -1, 30.54f); hchip.style.right = 18.85f; hchip.style.left = StyleKeyword.Auto;
            Radius(hchip, 15.27f); hchip.style.backgroundColor = GlassBg; Border(hchip, 1, GlassLine);
            hchip.style.flexDirection = FlexDirection.Row; hchip.style.alignItems = Align.Center;
            hchip.style.paddingLeft = 12; hchip.style.paddingRight = 13;
            _hostDot = new VisualElement { pickingMode = PickingMode.Ignore };
            _hostDot.style.width = 6.11f; _hostDot.style.height = 6.11f; Radius(_hostDot, 3.06f); _hostDot.style.marginRight = 7;
            hchip.Add(_hostDot);
            _hostChip = Lbl("", "r", 11.36f, Dim, -0.136f); hchip.Add(_hostChip);

            // ── 레슨 룸 입장 (세로는 아래 고정 줄 16,8 · 360×59) ──
            _cta = Section(null, 360, 59);
            Img(_cta, -33, -33, 360 + 66, 59 + 66, "btn_primary_shadow");
            var btn = Img(_cta, 0, 0, 360, 59, "btn_primary");
            btn.pickingMode = PickingMode.Position; btn.AddToClassList("hot");
            Click(btn, enterRoom);
            T(_cta, 78.5f, 18.5f, "레슨 룸 입장", "r", 14.68f, Ink, -0.18f);
            var step = Box(_cta, 162.5f, 13.6f, 119.03f, 31.82f); Radius(step, 15.91f); step.style.backgroundColor = White(0.3f);
            CT(step, 0, 0, 119.03f, 31.82f, "5 / 6 · 레슨 룸 입장", "m", 10.89f, Ink, 0.2f);

            BuildFooter(home, prep, placeholder);
            _screen.schedule.Execute(Tick).Every(16);
            Tick();
        }

        void BuildFooter(Action home, Action prep, Action<string> placeholder)
        {
            var f = _footer;
            Img(f, 0, 0, 393, 157, Pick("prep_fade", "prep_fade_light"));
            var nav = Box(f, 16, 78, 360, 65, "glass"); Radius(nav, 32.58f); nav.style.backgroundColor = GlassBg; Border(nav, 1, GlassLine);
            Img(f, 42.2f, 103.2f, 14.1f, 14.1f, Pick("nav_home_light", "nav_home_ink45"));
            var pill = Box(f, 90, 86, 83, 49); Radius(pill, 24.44f); pill.style.backgroundColor = IsLight ? C(0x0E0F12) : C(0xBBD47D);
            Img(f, 108.2f, 103.2f, 13.7f, 14.1f, Pick("nav_prep_dark", "nav_prep_white"));
            T(f, 132, 101, "입장", "r", 12.31f, IsLight ? Color.white : Ink, -0.15f);
            Img(f, 206.2f, 103.2f, 14.1f, 14.1f, Pick("nav_chat", "nav_chat_ink55"));
            Img(f, 216f, 91f, 16.29f, 16.29f, "nav_badge");
            CT(f, 216f, 91f, 16.29f, 16.29f, "2", "r", 10.18f, Color.white, 0, outfit: true);
            Img(f, 271.2f, 104.2f, 16f, 12.3f, Pick("nav_lesson", "nav_lesson_ink55"));
            Img(f, 336f, 102f, 14.7f, 14.7f, Pick("nav_settings", "nav_settings_ink55"));
            Hot(f, 23, 85, 69, 51, home);
            Hot(f, 93, 85, 69, 51, prep);
            Hot(f, 162, 85, 69, 51, () => placeholder("채팅"));
            Hot(f, 231, 85, 69, 51, () => placeholder("레슨"));
            Hot(f, 300, 85, 69, 51, () => placeholder("설정"));
        }

        // ───────────── 배치 ─────────────

        public void Arrange(bool portrait)
        {
            float sh = portrait ? StageHPort : StageHWide;
            _stage.style.height = sh;
            _stageBg.style.height = sh;
            _stageBg.EnableInClassList("i-stage-bg", false);               // 둥근 모서리가 늘어나지 않게 세로(3:4)·가로(16:9) 그림을 따로 씀
            _stageBg.EnableInClassList("i-stage-bg-tall", portrait);
            _stageBg.EnableInClassList("i-stage-bg-wide", !portrait);
            _stageInner.style.height = sh - 2.04f;
            _demo.style.top = (sh - 2.04f - 265.22f) / 2;
            Show(_status, portrait); Show(_footer, portrait); Show(_main, portrait); Show(_right, !portrait);
            if (portrait)
            {
                Put(_nav, 18, 70, 1, _mainPage);
                Put(_header, 18, 134, 1, _mainPage);
                Put(_stage, 18, 197, 1, _mainPage);
                // #178 노트북 연결 칸을 카메라·마이크 칸 위로 (11/23 범관: 연결·자리 고르기가 먼저). 전체 높이는 그대로 (끝 915)
                Put(_host, 18, 479 + PortGrow, 1, _mainPage);
                Put(_settings, 18, 567 + PortGrow, 1, _mainPage);
                Put(_consent, 18, 815 + PortGrow, 1, _mainPage);
                Put(_cta, 16, 8, 1, _footer);
                _cta.BringToFront();   // 흐림 위 (아래 메뉴와 겹치지 않음)
            }
            else
            {
                // Figma 가로: 제목 (440,12) ×0.8125 · 오른쪽 칸 ×0.8531
                // 왼쪽 칸은 Figma(무대 ×0.7553 · 연결 ×1.1113) 대신 메뉴와 같은 너비로 (11/21 범관)
                Put(_nav, 20, 12, LandScale, _screen);
                Put(_header, 440, 12, 0.8125f, _screen);
                Put(_stage, 20, 72, LandScale, _screen);                                  // 메뉴(12~65) 아래
                Put(_host, 20, 72 + StageHWide * LandScale + 8, LandScale, _screen);      // 카메라 아래 8 → 바닥 약 385
                Put(_settings, 44.1f, 0, 0.8531f, _rightPage);
                Put(_consent, 46f, 207.45f, 0.8531f, _rightPage);
                Put(_cta, 44.1f, 305f, 0.8531f, _rightPage);
            }
        }

        static void Show(VisualElement e, bool on) { if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        static void Scroll(ScrollView sv)
        {
            sv.mode = ScrollViewMode.Vertical;
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.touchScrollBehavior = ScrollView.TouchScrollBehavior.Elastic;
            // 넘치는 부분 자르기: 코드로 만든 PanelSettings에 Unity 기본 테마가 없어 ScrollView 기본 스타일이 빠져 있음
            // (Console "No Theme Style Sheet" 경고, 11/21 가로 05에서 칸 아래가 안 잘림)
            sv.style.overflow = Overflow.Hidden;
            sv.contentViewport.style.overflow = Overflow.Hidden;
        }

        static VisualElement Page(ScrollView sv, float w, float h)
        {
            // 터치를 받아야 한다: ScrollView는 내용판(contentContainer) 안에서 시작한 터치로만 스크롤한다 (11/21 폰: Ignore면 안 내려감)
            var p = new VisualElement();
            p.style.width = w; p.style.height = h;
            p.style.flexShrink = 0;   // 안 그러면 화면 높이에 맞춰 줄어들어 맨 아래 칸이 고정 버튼 뒤에서 스크롤이 멈춤 (11/21 폰 확인)
            sv.Add(p);
            return p;
        }

        static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0; e.style.top = 0; e.style.right = 0; e.style.bottom = 0;
        }

        static void Line(VisualElement p, float x, float y, float w, Color c)
        {
            var l = Box(p, x, y, w, 1); l.style.backgroundColor = c;
        }

        static void Hot(VisualElement p, float x, float y, float w, float h, Action a)
        {
            var e = new VisualElement();
            Pos(e, x, y, w, h);
            e.AddToClassList("hot");
            p.Add(e);
            Click(e, a);
        }

        // ───────────── 실시간: 내 카메라 · 노트북 연결 ─────────────

        void Tick()
        {
            float now = Time.unscaledTime;
            IntPtr p = RtmwCoreMLRunner.CenterStageTexture(_info);
            if (p != IntPtr.Zero && _info[0] > 0 && _info[1] > 0)
            {
                int w = _info[0], h = _info[1];
                if (_tex == null || _tex.width != w || _tex.height != h)
                {
                    _tex = Texture2D.CreateExternalTexture(w, h, TextureFormat.BGRA32, false, false, p);   // sRGB (Linear 프로젝트)
                    _video.image = _tex;
                }
                else if (p != _ptr) _tex.UpdateExternalTexture(p);
                _ptr = p;
                if (_info[4] != _lastCount) { _lastCount = _info[4]; _lastVideoTime = now; }
            }
            bool off = RtmwCoreMLRunner.CameraOff;
            bool live = !off && _tex != null && now - _lastVideoTime < 1f;
            _videoBox.style.display = live ? DisplayStyle.Flex : DisplayStyle.None;
            _demo.style.display = live || off ? DisplayStyle.None : DisplayStyle.Flex;   // 꺼지면 아무것도 안 보임
            _stageChip.text = off ? "내 카메라 · 꺼짐" : live ? "내 카메라 · 실시간" : "내 카메라 · 시뮬레이션";
            _offNote.style.display = off ? DisplayStyle.Flex : DisplayStyle.None;
            if (live) LayoutVideo();

            Host();
            QrBar();
            Mic();
        }

        /// <summary>#119 QR 찾는 중이면 카메라 칸 아래에 안내 띠</summary>
        void QrBar()
        {
            bool on = _sender != null && _sender.Scanning;
            _qrBar.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) return;
            _qrText.text = RtmwCoreMLRunner.CameraOff ? "카메라가 꺼져 있어요 · 아래 카메라 스위치를 켜 주세요" : _sender.QrMessage;
        }

        /// <summary>#119 QR로 노트북 찾기 시작 (카메라 자리 창의 버튼)</summary>
        void StartQr()
        {
            ClosePicker();
            if (_sender == null) return;
            if (RtmwCoreMLRunner.CameraOff) { _runner?.SetCameraOn(true); PoseSender.Paused = false; }   // QR은 같은 카메라 화면에서 찾는다
            _sender.ScanQr(true);
            Host();
        }

        /// <summary>입력 레벨: 점 20개 + dB (실제 폰 마이크)</summary>
        void Mic()
        {
            PhoneMic.Poll();
            int lit = PhoneMic.LitDots(_mic.Length);
            for (int i = 0; i < _mic.Length; i++) _mic[i].style.opacity = i < lit ? 1f : 0.22f;
            bool kr;
            string t;
            switch (PhoneMic.State)
            {
                case 2: t = $"{Mathf.Max(-99f, PhoneMic.LevelDb):F0} dB"; kr = false; break;
                case 1: t = "권한 묻는 중"; kr = true; break;
                case -1: t = "권한 없음 · 설정에서 허용"; kr = true; break;
                case -2: t = "켜지 못함"; kr = true; break;
                default: t = PhoneMic.Enabled ? "-- dB" : "꺼짐"; kr = !PhoneMic.Enabled; break;
            }
            _db.text = t;
            _db.EnableInClassList("f-outfit-r", !kr);       // 한글은 Noto (Outfit에는 한글이 없음)
            _db.EnableInClassList("f-noto-r", kr);
        }

        /// <summary>센터 스테이지 영상은 중력 기준으로 똑바로 → 화면 방향과 다르면 돌리고, 칸 안에 다 보이게 맞춤</summary>
        void LayoutVideo()
        {
            float W = _stageInner.resolvedStyle.width, H = _stageInner.resolvedStyle.height;
            if (float.IsNaN(W) || W <= 0) return;
            int turns = (PoseOverlay.ScreenRotation() - _info[2]) & 3;
            bool side = (turns & 1) == 1;
            float w = _tex.width, h = _tex.height;
            float iw = side ? h : w, ih = side ? w : h;
            float s = Mathf.Min(W / iw, H / ih);
            float dw = w * s, dh = h * s;
            _videoBox.style.left = (W - dw) / 2; _videoBox.style.top = (H - dh) / 2;
            _videoBox.style.width = dw; _videoBox.style.height = dh;
            _videoBox.style.rotate = new Rotate(Angle.Degrees(turns * 90f));

            // 뼈대: 센서 좌표 → 영상과 같은 방향으로 돌리고 → 센터 스테이지 칸 안의 비율로
            if (_runner == null || _runner.Seq == 0) { _overlay.Hide(); return; }
            var c = _runner.CenterStage;
            Vector2 a = PoseOverlay.SensorToUpright(c[0], c[1], _info[2]), b = PoseOverlay.SensorToUpright(c[2], c[3], _info[2]);
            var min = Vector2.Min(a, b); var size = Vector2.Max(a, b) - min;
            if (size.x < 1 || size.y < 1) { _overlay.Hide(); return; }
            _overlay.SetFromSensor(_runner.Points, _info[2], min, size, CameraPrepScreen.VisibleScore);
        }

        // ───────────── #178 카메라 자리 고르기 (노트북 연결 칸을 누르면) ─────────────
        VisualElement _picker;

        void ShowCamPicker()
        {
            if (_sender == null || _screen == null) return;
            ClosePicker();
            _picker = new VisualElement();
            Fill(_picker);
            _screen.Add(_picker);
            _picker.BringToFront();

            var dim = new VisualElement { pickingMode = PickingMode.Position };   // 바깥을 누르면 닫기
            Fill(dim);
            dim.style.backgroundColor = Black(0.55f);
            _picker.Add(dim);
            Click(dim, ClosePicker);

            // 줄 수 = PoseSender.MaxCam (#189: 4번은 카메라 수 실험의 오른앞 45°). 4줄이면 높이 330 → 가로 화면 393에도 들어감
            const float w = 330, rowH = 54, gap = 8, top = 72;
            const int n = PoseSender.MaxCam;
            const float qrH = 46;   // #119 맨 아래 "QR로 노트북 찾기"
            float h = top + n * rowH + (n - 1) * gap + 12 + qrH + 14;
            var sheet = new VisualElement { pickingMode = PickingMode.Position };  // 창 안을 눌러도 닫히지 않게 (dim과 형제)
            sheet.style.position = Position.Absolute;
            sheet.style.width = w; sheet.style.height = h;
            sheet.style.left = Length.Percent(50); sheet.style.marginLeft = -w / 2;
            sheet.style.top = Length.Percent(50); sheet.style.marginTop = -h / 2;
            sheet.style.backgroundColor = IsLight ? C(0xF6F3F4, 0.98f) : C(0x151515, 0.98f);
            Radius(sheet, 26); Border(sheet, 1, GlassLine);
            _picker.Add(sheet);

            T(sheet, 22, 20, "내 카메라 자리", "m", 15.5f, Ink2, -0.18f);
            T(sheet, 22, 44, "이 폰이 노트북에서 몇 번 카메라인지 골라 주세요", "r", 10.5f, Dim, -0.12f);
            int cur = _sender.Cam;
            for (int c = 1; c <= n; c++)
            {
                int cam = c;
                bool on = cam == cur;
                var row = Box(sheet, 14, top + (cam - 1) * (rowH + gap), w - 28, rowH);
                row.pickingMode = PickingMode.Position;
                Radius(row, 18);
                row.style.backgroundColor = on ? Green : ChipBg;
                Border(row, 1, on ? Green : ChipLine);
                var fg = on ? Ink : Ink2;
                T(row, 20, 15, cam.ToString(), "m", 17, fg, -0.2f);
                T(row, 48, 17, PoseSender.CamName(cam), "r", 14.5f, fg, -0.17f);
                if (on) T(row, w - 28 - 58, 19, "지금 자리", "r", 10.5f, Ink, -0.12f);
                Click(row, () => { ClosePicker(); _sender.ChooseCam(cam); Host(); });
            }

            // #119 QR: 노트북 화면의 QR을 비추면 주소·확인 번호를 채우고 지금 고른 번호로 바로 연결
            var qr = Box(sheet, 14, top + n * rowH + (n - 1) * gap + 12, w - 28, qrH);
            qr.pickingMode = PickingMode.Position;
            Radius(qr, 18); qr.style.backgroundColor = IsLight ? C(0x0E0F12) : C(0xF6ECF2);
            CT(qr, 0, 0, w - 28, qrH, "QR로 노트북 찾기", "m", 13.5f, IsLight ? Color.white : Ink, -0.15f);
            Click(qr, StartQr);
        }

        /// <summary>07 칸에 들어갈 짧은 거절 이유 (긴 문구는 개발자 화면의 Hello.Message)</summary>
        static string ShortReject(Touching.Core.HelloResult r)
        {
            switch (r)
            {
                case Touching.Core.HelloResult.WrongCode: return "확인 번호가 달라요";
                case Touching.Core.HelloResult.CamInUse: return "다른 폰이 쓰는 번호예요";
                case Touching.Core.HelloResult.VersionMismatch: return "앱 버전이 달라요";
                default: return "노트북이 거절함";
            }
        }

        void ClosePicker()
        {
            _picker?.RemoveFromHierarchy();
            _picker = null;
        }

        void Host()
        {
            bool running = _sender != null && _sender.Running;
            var link = _sender != null ? _sender.Link : PoseSender.LinkState.Off;
            bool synced = link == PoseSender.LinkState.Joined && _sender.ClockSynced;
            string cam = _sender != null ? $"카메라 {_sender.Cam}번 {PoseSender.CamName(_sender.Cam)}" : "";
            string paused = RtmwCoreMLRunner.CameraOff ? " · 카메라 꺼짐" : "";
            if (_sender != null && _sender.Scanning)
            {
                _hostChip.text = "QR"; _hostChip.style.color = Ink2; _hostDot.style.backgroundColor = C(0x4AC8FF);
                _hostSub.text = $"QR 찾는 중 · {cam}";
            }
            else if (!running)
            {
                _hostChip.text = "대기"; _hostChip.style.color = Dim; _hostDot.style.backgroundColor = Dim;
                _hostSub.text = _sender != null && _sender.LastError.StartsWith("노트북 주소")
                    ? "노트북 주소 없음 · 눌러서 QR로 찾기"
                    : $"{cam} · 아직 연결 안 함";
            }
            else if (link == PoseSender.LinkState.Rejected)
            {
                // 결정 0012 인사 거절 (확인 번호·카메라 번호). 번호를 고쳐서 다시 시작해야 함
                _hostChip.text = "거절"; _hostChip.style.color = C(0xFF4D6D); _hostDot.style.backgroundColor = C(0xFF4D6D);
                _hostSub.text = ShortReject(_sender.RejectResult) + " · " + cam;
            }
            else if (link == PoseSender.LinkState.NotFound)
            {
                _hostChip.text = "못 찾음"; _hostChip.style.color = Ink2; _hostDot.style.backgroundColor = C(0xFF9F43);
                _hostSub.text = "노트북 못 찾음 · 와이파이·노트북 앱 확인";
            }
            else if (!synced)
            {
                _hostChip.text = "연결 중"; _hostChip.style.color = Ink2; _hostDot.style.backgroundColor = C(0xFFE14A);
                _hostSub.text = (link == PoseSender.LinkState.Hello ? "노트북에 인사하는 중 · " : "시계 맞추는 중 · ") + cam + paused;
            }
            else
            {
                _hostChip.text = "승인"; _hostChip.style.color = C(0x5D42C8); _hostDot.style.backgroundColor = C(0x5D42C8);   // Figma 색
                _hostSub.text = $"노트북 연결됨 · {cam}{paused}";
            }
        }
    }

    /// <summary>영상 위에 겹치는 뼈대 (몸 17점, COCO 순서). 좌표는 이 상자 안 비율(0~1)</summary>
    public class VideoSkeleton : VisualElement
    {
        static readonly int[] Bones = { 5, 7, 7, 9, 6, 8, 8, 10, 5, 6, 5, 11, 6, 12, 11, 12, 11, 13, 13, 15, 12, 14, 14, 16 };
        readonly Vector2[] _n = new Vector2[17];
        readonly bool[] _on = new bool[17];
        readonly Color _color;
        readonly float _width;     // 선 굵기 = 상자 높이 × 이 값
        bool _any;

        public VideoSkeleton(Color color, float widthRatio)
        {
            _color = color; _width = widthRatio;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Hide() { if (_any) { _any = false; MarkDirtyRepaint(); } }

        /// <summary>Figma 07 "내 카메라" 그림의 T자 자세 (무대 354×265 안의 비율)</summary>
        public void SetDemoTPose()
        {
            Vector2[] p =
            {
                new Vector2(.5f, .25f), default, default, default, default,
                new Vector2(.44f, .355f), new Vector2(.56f, .355f),
                new Vector2(.37f, .36f), new Vector2(.63f, .36f),
                new Vector2(.31f, .35f), new Vector2(.69f, .35f),
                new Vector2(.465f, .55f), new Vector2(.535f, .55f),
                new Vector2(.465f, .72f), new Vector2(.535f, .72f),
                new Vector2(.465f, .88f), new Vector2(.535f, .88f),
            };
            for (int i = 0; i < 17; i++) { _n[i] = p[i]; _on[i] = i == 0 || i >= 5; }
            _any = true;
            MarkDirtyRepaint();
        }

        /// <summary>센서 좌표 → 똑바로(rot) 돌린 좌표 → 칸(min, size) 안 비율</summary>
        public void SetFromSensor(float[] pts, int rot, Vector2 min, Vector2 size, float minScore)
        {
            int n = 0;
            for (int i = 0; i < 17; i++)
            {
                _on[i] = pts[i * 3 + 2] >= minScore;
                var u = PoseOverlay.SensorToUpright(pts[i * 3], pts[i * 3 + 1], rot);
                _n[i] = new Vector2((u.x - min.x) / size.x, (u.y - min.y) / size.y);
                if (_on[i]) n++;
            }
            _any = n >= 2;
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext mgc)
        {
            if (!_any) return;
            var r = contentRect;
            var p = mgc.painter2D;
            float w = r.height * _width;
            Vector2 At(int i) => new Vector2(_n[i].x * r.width, _n[i].y * r.height);
            p.strokeColor = _color; p.fillColor = _color;
            p.lineWidth = w; p.lineCap = LineCap.Round;
            p.BeginPath();
            for (int b = 0; b < Bones.Length; b += 2)
            {
                int i = Bones[b], j = Bones[b + 1];
                if (!_on[i] || !_on[j]) continue;
                p.MoveTo(At(i)); p.LineTo(At(j));
            }
            if (_on[0] && _on[5] && _on[6]) { p.MoveTo(At(0)); p.LineTo((At(5) + At(6)) * 0.5f); }
            p.Stroke();
            for (int i = 0; i < 17; i++)
            {
                if (!_on[i] || i >= 1 && i <= 4) continue;
                p.BeginPath();
                p.Arc(At(i), w * (i == 0 ? 1.06f : 0.7f), Angle.Degrees(0), Angle.Degrees(360));
                p.Fill();
            }
        }
    }
}
