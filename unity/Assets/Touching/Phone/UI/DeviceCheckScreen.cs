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
    /// - 카메라·마이크 스위치: 06과 같음 (카메라 Off = 관절 전송 멈춤, 마이크는 표시만). 입력 레벨도 표시만
    /// - 레슨 녹화 동의: 이 폰에만 저장, 기본 Off (서버·강사 쪽 연결은 C와 정함)
    /// - 노트북 연결 (Figma "호스트 승인" 자리): 실제 전송 상태. 결정 0012 hello가 들어오면 "승인"이 실제 값이 된다
    /// - 레슨 룸 입장 → 거치 모드 (화면 끔. 거치하면 폰 화면은 아무도 안 봄)
    /// 세로는 한 줄 스크롤 + 아래 고정 버튼·메뉴, 가로는 Figma 두 칸 배치 (Figma 가로엔 입장 버튼이 없어 오른쪽 칸 맨 아래에 둠)
    /// </summary>
    public class DeviceCheckScreen
    {
        public const string ConsentPref = "weiv.recConsent";

        readonly RtmwCoreMLRunner _runner;
        readonly PoseSender _sender;
        readonly ScrollView _main, _right;
        readonly VisualElement _mainPage, _rightPage, _screen, _footer, _status;
        readonly VisualElement _nav, _header, _stage, _settings, _consent, _host, _cta;

        // 내 카메라
        readonly VisualElement _stageInner, _videoBox;
        readonly Image _video;
        readonly VideoSkeleton _overlay, _demo;
        readonly Label _stageChip;
        readonly int[] _info = new int[5];
        Texture2D _tex;
        IntPtr _ptr;
        int _lastCount = -1;
        float _lastVideoTime = -10f;

        // 노트북 연결
        readonly Label _hostSub, _hostChip;
        readonly VisualElement _hostDot;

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
            _mainPage = Page(_main, 393, 1092);
            _rightPage = Page(_right, 396, 380);

            // ── 위 메뉴 (세로 18,70 · 356×48): 입장 준비가 켜짐 ──
            _nav = Section(null, 356.35f, 48);
            var bar = Box(_nav, 0, 0, 356.35f, 48, "glass"); Radius(bar, 23.8f); bar.style.backgroundColor = White(0.06f);
            var pill = Box(_nav, 92, 5, 85.01f, 37.42f); Radius(pill, 18.7f); pill.style.backgroundColor = Ink2;
            T(_nav, 42, 15.5f, "홈", "r", 11.84f, Dim, -0.14f);
            T(_nav, 112.5f, 15.5f, "입장 준비", "r", 11.84f, C(0x050505), -0.14f);
            T(_nav, 203.5f, 15.5f, "레슨 룸", "r", 11.84f, Dim, -0.14f);
            T(_nav, 297, 15.5f, "설정", "r", 11.84f, Dim, -0.14f);
            Hot(_nav, 4, 4, 87, 40, home);
            Hot(_nav, 91, 4, 87, 40, prep);
            Hot(_nav, 179, 4, 87, 40, () => placeholder("레슨 룸"));
            Hot(_nav, 266, 4, 87, 40, () => placeholder("설정"));

            // ── 제목 줄 (세로 18,134) ──
            _header = CameraPrepScreen.Header(_mainPage, "Device check", "장비 점검 · 호스트 승인", 10, prep);

            // ── 내 카메라 (세로 18,197 · 356×267) ──
            _stage = Section(null, 356.35f, 267.26f);
            Img(_stage, 0, 0, 356.35f, 267.26f, "stage_bg");
            _stageInner = Box(_stage, 1, 1, 354.31f, 265.22f); Radius(_stageInner, 29.53f);
            _stageInner.style.overflow = Overflow.Hidden;
            _demo = new VideoSkeleton(new Color(0.85f, 0.85f, 0.85f, 0.82f), 0.03f); Fill(_demo); _stageInner.Add(_demo);
            _demo.SetDemoTPose();
            _videoBox = Box(_stageInner, 0, 0, 10, 10);
            _video = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore }; Fill(_video); _videoBox.Add(_video);
            _overlay = new VideoSkeleton(new Color(0.85f, 0.85f, 0.85f, 0.9f), 0.016f); Fill(_overlay); _videoBox.Add(_overlay);
            _videoBox.style.display = DisplayStyle.None;
            var chip = Box(_stage, 16, 16, 132.61f, 27.74f); Radius(chip, 13.87f); chip.style.backgroundColor = new Color(0, 0, 0, 0.45f);
            chip.style.paddingLeft = 15; chip.style.paddingRight = 15; chip.style.width = StyleKeyword.Auto;
            chip.style.justifyContent = Justify.Center;
            _stageChip = Lbl("내 카메라 · 시뮬레이션", "r", 10.89f, Color.white, -0.13f); chip.Add(_stageChip);

            // ── 카메라·마이크 (세로 18,479 · 356×234) ──
            _settings = Section(null, 356.35f, 234.17f);
            var card = Box(_settings, 0, 0, 356.35f, 234.17f, "glass"); Radius(card, 26.47f); card.style.backgroundColor = White(0.06f);
            T(_settings, 20, 31.5f, "카메라", "r", 14.2f, Ink2, -0.17f);
            T(_settings, 20, 55, "3D 자세 추정", "r", 11.36f, Dim, -0.136f);
            new PrepSwitch(_settings, 260, 29, !PoseSender.Paused, on => PoseSender.Paused = !on);
            Line(_settings, 20, 82, 317.66f, White(0.1f));
            T(_settings, 20, 106.5f, "마이크", "r", 14.2f, Ink2, -0.17f);
            T(_settings, 20, 130, "통화 · 카운트", "r", 11.36f, Dim, -0.136f);
            var mic = new VisualElement[20];
            for (int i = 0; i < 20; i++) mic[i] = Circle(_settings, 99 + 8.105f * i, 202, 5.05f, Green);
            void Mic(bool on) { for (int i = 0; i < 20; i++) mic[i].style.opacity = on && i < 12 ? 1f : 0.22f; }
            new PrepSwitch(_settings, 260, 103, true, Mic);   // 마이크는 표시만
            Mic(true);
            Line(_settings, 20, 157, 317.66f, White(0.1f));
            T(_settings, 20, 171, "입력 레벨", "r", 11.36f, Dim, -0.136f);
            var db = T(_settings, 260, 171, "-29 dB", "r", 12.22f, Ink2, 0, outfit: true);
            db.style.width = 72; db.style.unityTextAlign = TextAnchor.UpperRight;

            // ── 레슨 녹화 동의 (세로 18,727 · 356×100, 빨간 카드) ──
            _consent = Section(null, 356, 100);
            Img(_consent, 0, 0, 356, 100, "card_consent");
            T(_consent, 21, 33.5f, "레슨 녹화 동의", "r", 14.2f, Color.white, -0.17f);
            T(_consent, 21, 57, "기본 OFF · 동의해도 강사가 시작해야 녹화", "r", 11.36f, White(0.75f), -0.136f);
            new PrepSwitch(_consent, 259, 30, PlayerPrefs.GetInt(ConsentPref, 0) == 1, on =>
            {
                PlayerPrefs.SetInt(ConsentPref, on ? 1 : 0);
                PlayerPrefs.Save();
            }, onTrack: new Color(1, 1, 1, 0.92f), offTrack: new Color(0, 0, 0, 0.22f), onKnob: C(0xE9067F), offText: Color.white);

            // ── 노트북 연결 (세로 18,842 · 356×73, Figma "호스트 승인") ──
            _host = Section(null, 356.35f, 73);
            var hc = Box(_host, 0, 0, 356.35f, 73, "glass"); Radius(hc, 26.47f); hc.style.backgroundColor = White(0.06f);
            T(_host, 20, 19.5f, "노트북 연결", "r", 12.31f, Ink2Alpha(0.95f), -0.148f);
            _hostSub = T(_host, 20, 41, "", "r", 11.36f, Dim, -0.136f);
            var hchip = Box(_host, 0, 21, -1, 30.54f); hchip.style.right = 18.85f; hchip.style.left = StyleKeyword.Auto;
            Radius(hchip, 15.27f); hchip.style.backgroundColor = White(0.06f); Border(hchip, 1, White(0.12f));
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
            Img(f, 0, 0, 393, 157, "prep_fade");
            var nav = Box(f, 16, 78, 360, 65, "glass"); Radius(nav, 32.58f); nav.style.backgroundColor = White(0.06f);
            Img(f, 42.2f, 103.2f, 14.1f, 14.1f, "nav_home_light");
            var pill = Box(f, 90, 86, 83, 49); Radius(pill, 24.44f); pill.style.backgroundColor = C(0xBBD47D);
            Img(f, 108.2f, 103.2f, 13.7f, 14.1f, "nav_prep_dark");
            T(f, 132, 101, "입장", "r", 12.31f, Ink, -0.15f);
            Img(f, 206.2f, 103.2f, 14.1f, 14.1f, "nav_chat");
            Img(f, 216f, 91f, 16.29f, 16.29f, "nav_badge");
            CT(f, 216f, 91f, 16.29f, 16.29f, "2", "r", 10.18f, Color.white, 0, outfit: true);
            Img(f, 271.2f, 104.2f, 16f, 12.3f, "nav_lesson");
            Img(f, 336f, 102f, 14.7f, 14.7f, "nav_settings");
            Hot(f, 23, 85, 69, 51, home);
            Hot(f, 93, 85, 69, 51, prep);
            Hot(f, 162, 85, 69, 51, () => placeholder("채팅"));
            Hot(f, 231, 85, 69, 51, () => placeholder("레슨"));
            Hot(f, 300, 85, 69, 51, () => placeholder("설정"));
        }

        // ───────────── 배치 ─────────────

        public void Arrange(bool portrait)
        {
            Show(_status, portrait); Show(_footer, portrait); Show(_main, portrait); Show(_right, !portrait);
            if (portrait)
            {
                Put(_nav, 18, 70, 1, _mainPage);
                Put(_header, 18, 134, 1, _mainPage);
                Put(_stage, 18, 197, 1, _mainPage);
                Put(_settings, 18, 479, 1, _mainPage);
                Put(_consent, 18, 727, 1, _mainPage);
                Put(_host, 18, 842, 1, _mainPage);
                Put(_cta, 16, 8, 1, _footer);
                _cta.BringToFront();   // 흐림 위 (아래 메뉴와 겹치지 않음)
            }
            else
            {
                // Figma 가로: 위 메뉴 (20,12) ×0.8775 · 제목 (440,12) ×0.8125 · 왼쪽 칸 무대 ×0.7553, 연결 ×1.1113 · 오른쪽 칸 ×0.8531
                Put(_nav, 20, 12, 0.8775f, _screen);
                Put(_header, 440, 12, 0.8125f, _screen);
                Put(_stage, 83.42f, 76, 0.7553f, _screen);
                Put(_host, 20, 287.88f, 1.1113f, _screen);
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
        }

        static VisualElement Page(ScrollView sv, float w, float h)
        {
            var p = new VisualElement { pickingMode = PickingMode.Ignore };
            p.style.width = w; p.style.height = h;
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
            bool live = _tex != null && now - _lastVideoTime < 1f;
            _videoBox.style.display = live ? DisplayStyle.Flex : DisplayStyle.None;
            _demo.style.display = live ? DisplayStyle.None : DisplayStyle.Flex;
            _stageChip.text = live ? "내 카메라 · 실시간" : "내 카메라 · 시뮬레이션";
            if (live) LayoutVideo();

            Host();
        }

        /// <summary>센터 스테이지 영상은 중력 기준으로 똑바로 → 화면 방향과 다르면 돌리고, 칸 안에 다 보이게 맞춤</summary>
        void LayoutVideo()
        {
            float W = 354.31f, H = 265.22f;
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

        void Host()
        {
            bool running = _sender != null && _sender.Running;
            bool synced = running && _sender.ClockSynced;
            string cam = _sender != null ? $"카메라 {_sender.Cam}번" : "";
            string paused = PoseSender.Paused ? " · 카메라 Off라 안 보냄" : "";
            if (!running)
            {
                _hostChip.text = "대기"; _hostChip.style.color = Dim; _hostDot.style.backgroundColor = Dim;
                _hostSub.text = "노트북에 아직 연결하지 않음";
            }
            else if (!synced)
            {
                _hostChip.text = "연결 중"; _hostChip.style.color = Ink2; _hostDot.style.backgroundColor = C(0xFFE14A);
                _hostSub.text = $"노트북 응답 기다리는 중 · {cam}{paused}";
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
