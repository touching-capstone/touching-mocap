using System;
using System.Collections.Generic;
using Touching.Phone.Net;
using Touching.Phone.Pose;
using UnityEngine;
using UnityEngine.UIElements;
using static Touching.Phone.UI.UiKit;

namespace Touching.Phone.UI
{
    // 시나리오 버전 휴대폰 화면 (Figma weiv-app 903:1534 "모바일", 수강생 시나리오 수정안5 4단계 입장).
    // 로그인 → 카메라 · 복습 영상 고르기 → 카메라 연결 준비(노트북 QR 안내) → QR 스캔 → 후면 카메라(촬영 중)
    // 화면 이름은 PhoneScreens.Go("Login") 등. 좌표·색은 Figma 그대로 (WeivScreen.Put의 붙는 쪽만 정함)

    /// <summary>
    /// 로그인 (Figma 903:1535). 카카오 · 구글 · 애플 = 진짜 로그인 (12/9, Net/SocialLogin) → 성공하면 고르기 화면.
    /// 출입증은 복습 영상(서버의 수업 기록)에 쓴다 → 복습에서 다시 로그인하지 않는다. 수강생/강사는 이 폰에 저장(처음 만드는 계정의 역할).
    /// 실패하면 이유 + "로그인 없이 계속"(카메라는 로그인 없이 됨) · "아이디로 로그인"(노트북 앱 계정, 서버가 소셜 로그인을 받기 전까지)
    /// </summary>
    public class WeivLogin : WeivScreen
    {
        readonly VisualElement _pill, _links;
        readonly Label _student, _teacher, _toast;
        readonly Action<string> _go;

        public WeivLogin(Action<string> go, Action oldFlow)
        {
            _go = go;
            Background();
            var logo = Put(Logo(212), 90.5f, 257.03f, 212, 146.77f, 'C', 'M');
            // 예전 01~07 화면 (11월 Figma)은 로고를 3초 눌러서 (시험용으로 남겨 둠)
            logo.pickingMode = PickingMode.Position;
            float downAt = -1;
            logo.RegisterCallback<PointerDownEvent>(_ => downAt = Time.unscaledTime);
            logo.RegisterCallback<PointerUpEvent>(_ => { if (downAt > 0 && Time.unscaledTime - downAt > 3f) oldFlow?.Invoke(); downAt = -1; });

            // 수강생 / 강사 (Figma "계정 역할" 926:1061)
            var role = Put(Box(C(0xEEF2F7), 20), 112.5f, 635, 168, 40, 'C', 'B');
            role.pickingMode = PickingMode.Position;
            _pill = Box(C(0x1E1F22), 16, 1, C(0x434A54, 0.9f));
            Pos(_pill, 4, 4, 80, 32);
            role.Add(_pill);
            _student = RoleLabel(role, "수강생", 4);
            _teacher = RoleLabel(role, "강사", 84);
            var hitS = new VisualElement(); Pos(hitS, 0, 0, 84, 40); role.Add(hitS);
            var hitT = new VisualElement(); Pos(hitT, 84, 0, 84, 40); role.Add(hitT);
            Click(hitS, () => SetRole("student"));
            Click(hitT, () => SetRole("teacher"));
            SetRole(PlayerPrefs.GetString(PhoneScreens.RolePref, "student"));

            // 간편 로그인 (Figma 910:5935): 카카오 · Google · Apple
            var bar = Put(Box(C(0x282D36), 41.5f, 1, C(0x424A57)), 69.5f, 687, 254, 83, 'C', 'B');
            bar.pickingMode = PickingMode.Position;
            Social(bar, 11.83f, C(0xFFE03C), false, "kakao", 15, () => SignIn(SocialLogin.Provider.Kakao));
            Social(bar, 96.5f, new Color(1, 1, 1, 0.95f), true, "google", 14, () => SignIn(SocialLogin.Provider.Google));
            Social(bar, 181.17f, new Color(1, 1, 1, 0.95f), true, "apple", 14, () => SignIn(SocialLogin.Provider.Apple));

            // 알림 (역할 고르기 위): 로그인 중 · 실패 이유
            _toast = Toast();
            Move((VisualElement)_toast.userData, 29, 524, 336, 64, 'C', 'B');
            // 실패했을 때만: 로그인 없이 계속 · 아이디로 로그인
            _links = Put(new VisualElement { pickingMode = PickingMode.Ignore }, 0, 594, 393, 30, 'C', 'B');
            _links.style.flexDirection = FlexDirection.Row; _links.style.justifyContent = Justify.Center;
            _links.Add(Link("로그인 없이 계속", () => go("Choose")));
            _links.Add(Link("아이디로 로그인", () => LoginSheet.Open(Root, () => go("Choose"))));
            _links.style.display = DisplayStyle.None;
        }

        static Label Link(string s, Action a)
        {
            var l = Text(s, 13, C(0x2A3541), "m", TextAnchor.MiddleCenter);
            l.style.position = Position.Relative;
            l.style.marginLeft = 10; l.style.marginRight = 10;
            l.style.paddingLeft = 10; l.style.paddingRight = 10; l.style.paddingTop = 4; l.style.paddingBottom = 4;
            l.style.backgroundColor = new Color(1, 1, 1, 0.7f);
            UiKit.Radius(l, 14);
            l.pickingMode = PickingMode.Position;
            Click(l, a);
            return l;
        }

        void SignIn(SocialLogin.Provider p)
        {
            if (SocialLogin.Busy) return;
            _links.style.display = DisplayStyle.None;
            SetToast(_toast, SocialLogin.Name(p) + "로 로그인하는 중…");
            string role = PlayerPrefs.GetString(PhoneScreens.RolePref, "student") == "teacher" ? "instructor" : "student";
            SocialLogin.Start(p, role, err =>
            {
                if (err == null) { SetToast(_toast, ""); ReviewStore.Reset(); _go("Choose"); return; }
                if (err.Length == 0) { SetToast(_toast, ""); return; }          // 사용자가 창을 닫음
                SetToast(_toast, err);
                _links.style.display = DisplayStyle.Flex;
            });
        }

        public override void Tick() => SocialLogin.Poll();

        static Label RoleLabel(VisualElement p, string s, float x)
        {
            var l = Text(s, 14, C(0x2A3541), "m", TextAnchor.MiddleCenter);
            Pos(l, x, 4, 80, 32);
            p.Add(l);
            return l;
        }

        void SetRole(string r)
        {
            bool student = r != "teacher";
            _pill.style.left = student ? 4 : 84;
            _student.style.color = student ? Color.white : C(0x2A3541);
            _teacher.style.color = student ? C(0x2A3541) : Color.white;
            PlayerPrefs.SetString(PhoneScreens.RolePref, student ? "student" : "teacher");
            PlayerPrefs.Save();
        }

        static void Social(VisualElement bar, float x, Color bg, bool line, string icon, float io, Action a)
        {
            var b = Button(bg, 29.5f, a, line ? 1 : 0, LineC);
            Pos(b, x, 11, 59, 59);
            PicIn(b, icon, io - (line ? 1 : 0), io - (line ? 1 : 0), 29, 29);
            bar.Add(b);
        }
    }

    /// <summary>카메라 · 복습 영상 고르기 (Figma 1039:1287)</summary>
    public class WeivChoose : WeivScreen
    {
        public WeivChoose(Action<string> go)
        {
            Background();
            Put(Logo(85), 154, 153, 85, 58.85f, 'C', 'M');
            Put(RoundIcon(44, "arrow_left", 19, () => go("Login"), 0.8f, false), 18, 18, 44, 44);
            Card(280, C(0xF4F9F1, 0.94f), "video", "카메라", () => go("QrGuide"));
            Card(400, C(0xF9F6FC, 0.94f), "list_video_white", "복습 영상", () => go("ReviewList"));
        }

        void Card(float y, Color bg, string icon, string title, Action a)
        {
            var card = Put(Button(bg, 24, a, 1, new Color(1, 1, 1, 0.91f)), 32, y, 329, 104, 'C', 'M');
            var ic = Box(C(0x1E1F22), 23); Pos(ic, 19 - 1, 28 - 1, 46, 46); card.Add(ic);
            PicIn(ic, icon, 12, 12, 22, 22);
            var t = Text(title, 20, Text1); Pos(t, 81 - 1, 39 - 1 - 3); card.Add(t);
            PicIn(card, "chev_right", 287 - 1, 42 - 1, 18, 18);
        }
    }

    /// <summary>카메라 연결 준비 · 노트북의 방 QR 확인 (Figma 1048:1331)</summary>
    public class WeivQrGuide : WeivScreen
    {
        readonly PoseSender _sender;
        readonly Label _cam;

        public WeivQrGuide(Action<string> go, PoseSender sender)
        {
            _sender = sender;
            Background();
            Put(Logo(52), 170.5f, 22, 52, 36, 'C', 'T');
            Put(RoundIcon(44, "arrow_left", 19, () => go("Choose"), 0.8f, false), 18, 18, 44, 44);

            var card = Put(Box(C(0xFBFBF7, 0.9f), 28, 1, new Color(1, 1, 1, 0.9f)), 32, 189, 329, 304, 'C', 'M');
            PicIn(card, "laptop", 73.5f - 1, 31 - 1, 180, 120);
            PicIn(card, "qr_code", 142.5f - 1, 67 - 1, 42, 42);
            var t = Text("노트북에서 방 QR을 열어주세요", 20, C(0x1F2022), "m", TextAnchor.UpperCenter);
            Pos(t, 0, 181 - 1 - 3, 327, 30); card.Add(t);
            var d = Text("휴대폰으로 스캔하면 카메라가 연결돼요.", 14, Text2, "r", TextAnchor.UpperCenter);
            Pos(d, 0, 223 - 1 - 2, 327, 22); card.Add(d);
            // 이 폰의 카메라 자리 (QR에 번호가 없을 때 쓰는 번호, 결정 0025: 폰 = 1번 정면). 누르면 바꾸기
            _cam = Text("", 13, Text2, "m", TextAnchor.MiddleCenter);
            var camBox = Button(new Color(1, 1, 1, 0.7f), 16, () => CamSheet.Open(Root, _sender, UpdateCam), 1, LineC);
            camBox.Add(_cam);
            _cam.style.flexGrow = 1;
            _cam.style.whiteSpace = WhiteSpace.NoWrap;      // 12/9 폰: 180 폭에서 "바꾸 / 기"로 줄바꿈됨
            Put(camBox, 66.5f, 512, 260, 34, 'C', 'M');
            UpdateCam();

            var btn = Put(Button(Ink, 28, () => go("QrScan")), 32, 685, 329, 56, 'C', 'B');
            var bt = Text("QR 스캔 시작", 17, Color.white, "m", TextAnchor.MiddleCenter);
            bt.style.flexGrow = 1;
            btn.Add(bt);
        }

        void UpdateCam()
        {
            int c = _sender != null ? _sender.Cam : 1;
            _cam.text = $"이 폰 · 카메라 {c}번 {PoseSender.CamName(c)} · 바꾸기";
        }
    }

    /// <summary>
    /// QR 스캔 (Figma 903:1538, 12/9 새 디자인): 가운데 네모 칸만 카메라가 그대로 보이고 바깥은 밝게 가린다(Figma "차광").
    /// 위 = 닫기(×) · "QR코드 스캔" · 안내, 아래 = 방 코드 직접 입력(키보드) · 손전등. QR을 읽으면 바로 후면 카메라 화면으로.
    /// 실제 카메라는 어두워서 Figma의 5% 차광으로는 글자가 안 읽힌다 → 바깥을 Figma 대기 화면 색으로 82% 덮는다
    /// </summary>
    public class WeivQrScan : WeivScreen
    {
        readonly PoseSender _sender;
        readonly Action<string> _go;
        readonly VisualElement _wait, _scan, _keyboard, _torch, _torchIcon, _torchIconOn;
        readonly VisualElement[] _veil = new VisualElement[4];
        readonly Label _title, _desc, _status;
        int _connects;
        bool _torchOn;

        public override bool SeeThrough => !Application.isEditor;
        public override bool UsesCamera => true;
        public override bool Rotates => true;

        // Figma 좌표 (393×808 안)
        const float BoxX = 48, BoxY = 233, BoxS = 297;
        static readonly Color Veil = C(0xEDF0E2, 0.82f);

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int Rtmw_SetTorch(int on);
#else
        static int Rtmw_SetTorch(int on) => 0;
#endif

        public WeivQrScan(Action<string> go, PoseSender sender)
        {
            _go = go; _sender = sender;
            // 에디터(카메라 없음)에서는 Figma "카메라 영상 · 대기" 색
            _wait = Box(C(0xE6EDD9, 1f));
            Root.Add(_wait);
            for (int k = 0; k < 4; k++) { _veil[k] = Box(Veil); _veil[k].pickingMode = PickingMode.Ignore; Root.Add(_veil[k]); }

            // 스캔 칸: 흰 4px 테두리. 눌러도 다시 찾기
            _scan = Put(Button(new Color(1, 1, 1, 0.01f), 0, () => _sender?.ScanQr(true), 4, new Color(254 / 255f, 1, 253 / 255f, 0.95f)), BoxX, BoxY, BoxS, BoxS, 'C', 'M');

            var close = Put(Button(new Color(1, 1, 1, 0.01f), 22, () => go("QrGuide")), 16, 27, 44, 44, 'L', 'T');
            PicIn(close, "close", 11, 11, 22, 22);

            _title = Put(Text("QR코드 스캔", 25, Ink, "b", TextAnchor.UpperCenter), 0, 120, 393, 36, 'C', 'M');
            _desc = Put(Text("노트북 화면의 방 QR을 사각형에 맞춰주세요", 13, C(0x4C514C), "r", TextAnchor.UpperCenter), 0, 162, 393, 20, 'C', 'M');

            _keyboard = Put(Button(new Color(1, 1, 1, 0.94f), 41, () => go("RoomCode"), 1, new Color(1, 1, 1, 0.92f)), 96.5f, 554, 82, 82, 'C', 'M');
            PicIn(_keyboard, "keyboard", 24, 24, 30, 30);
            _torch = Put(Button(new Color(1, 1, 1, 0.94f), 41, ToggleTorch, 1, new Color(1, 1, 1, 0.92f)), 214.5f, 554, 82, 82, 'C', 'M');
            _torchIcon = PicIn(_torch, "torch", 24.5f, 24.5f, 29, 29);
            _torchIconOn = PicIn(_torch, "torch_white", 24.5f, 24.5f, 29, 29);
            _torchIconOn.style.display = DisplayStyle.None;

            // 지금 상태 한 줄 (Figma에는 없음: 찾는 중인지·다른 QR인지 알려 준다)
            _status = Put(Text("", 13, C(0x4C514C), "m", TextAnchor.UpperCenter), 0, 652, 393, 40, 'C', 'M');
        }

        void ToggleTorch()
        {
            bool want = !_torchOn;
            if (Rtmw_SetTorch(want ? 1 : 0) == 0 && want) { _status.text = "이 폰은 손전등을 켤 수 없어요"; return; }
            SetTorch(want);
        }

        void SetTorch(bool on)
        {
            _torchOn = on;
            _torch.style.backgroundColor = on ? Ink : new Color(1, 1, 1, 0.94f);
            _torchIcon.style.display = on ? DisplayStyle.None : DisplayStyle.Flex;
            _torchIconOn.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        protected override void Arrange()
        {
            Pos(_wait, 0, 0, W, H);
            float x, y, s;
            if (W > H)
            {
                // 가로: 왼쪽 = 스캔 칸, 오른쪽 = 글자 · 단추 (세로 배치를 그대로 두면 칸이 너무 작아짐, 12/9 폰)
                float l = SafeL, r = W - SafeR;
                s = Mathf.Min(BoxS, H - 56f);
                float lc = l + (r - l) * 0.36f, rc = l + (r - l) * 0.74f;
                x = lc - s / 2f; y = (H - s) / 2f;
                float mid = H / 2f;
                Pos(_title, rc - 196.5f, mid - 122, 393, 36);
                Pos(_desc, rc - 196.5f, mid - 80, 393, 20);
                Pos(_keyboard, rc - 59 - 41, mid - 41, 82, 82);
                Pos(_torch, rc + 59 - 41, mid - 41, 82, 82);
                Pos(_status, rc - 196.5f, mid + 56, 393, 40);
                Pos(_scan, x, y, s, s);
            }
            else
            {
                var p = At(BoxX, BoxY, BoxS, BoxS, 'C', 'M');
                x = p.x; y = p.y; s = BoxS;
            }
            // 칸 바깥 4장 (위 · 아래 · 왼쪽 · 오른쪽)
            Pos(_veil[0], 0, 0, W, y);
            Pos(_veil[1], 0, y + s, W, Mathf.Max(0, H - y - s));
            Pos(_veil[2], 0, y, x, s);
            Pos(_veil[3], x + s, y, Mathf.Max(0, W - x - s), s);
        }

        public override void Enter()
        {
            _connects = _sender != null ? _sender.QrConnects : 0;
            _wait.style.display = Application.isEditor ? DisplayStyle.Flex : DisplayStyle.None;
            SetTorch(false);
            _sender?.ScanQr(true);
        }

        public override void Leave()
        {
            if (_torchOn) { Rtmw_SetTorch(0); SetTorch(false); }
            if (_sender != null && _sender.Scanning) _sender.ScanQr(false);
        }

        public override void Tick()
        {
            string msg;
            if (_sender == null) msg = "카메라 연결 기능을 찾지 못했어요";
            else if (RtmwCoreMLRunner.CameraOff) msg = "카메라가 꺼져 있어요";
            else if (_sender.QrConnects != _connects) { _go("Camera"); return; }      // QR을 읽음 → 촬영 화면
            else if (!_sender.Scanning) msg = "네모 칸을 누르면 다시 찾아요";
            else
            {
                // 기본 안내는 위 설명과 같은 말이라 겹치지 않게 "찾는 중"만 (12/9 폰). 다른 QR이 보일 때 등만 그대로 보여 준다
                var q = _sender.QrMessage;
                msg = string.IsNullOrEmpty(q) || q.StartsWith("노트북 화면의 QR을") ? "QR을 찾고 있어요…" : q;
            }
            if (_status.text != msg) _status.text = msg;
        }
    }

    /// <summary>
    /// 방 코드 직접 입력 (Figma 1060:1359, 12/9): QR이 안 읽힐 때 노트북 화면의 방 코드 6자리를 넣는다.
    /// 어두운 카드의 6칸 + 숫자 패드(1~9 · 지우기 · 0 · 연결). 코드 칸을 누르면 패드가 아래에서 부드럽게 올라오고(0.3초), 6자리를 다 넣으면 바로 연결.
    /// 연결 = 같은 와이파이의 노트북을 방 번호로 찾기 (PoseSender.ConnectFromRoom)
    /// </summary>
    public class WeivRoomCode : WeivScreen
    {
        readonly PoseSender _sender;
        readonly Action<string> _go;
        readonly Label[] _digits = new Label[6];
        readonly VisualElement[] _cells = new VisualElement[6];
        readonly VisualElement _pad, _card;
        VisualElement _connectKey;
        readonly Label _hint;
        string _code = "";
        int _connects;
        bool _padOpen;

        static readonly Color CellLine = C(0xCBD5E2, 0.86f);

        public WeivRoomCode(Action<string> go, PoseSender sender)
        {
            _go = go; _sender = sender;
            Background();
            Put(Logo(52f), 170.5f, 22, 52, 36, 'C', 'T');
            Put(RoundIcon(44, "arrow_left", 19, () => go("QrScan"), 0.8f, false), 18, 18, 44, 44, 'L', 'T');

            // 어두운 카드 (354 × 136, 위 → 아래 #303641 → #21262E)
            _card = Put(Button(C(0x2A2F38), 24, OpenPad, 0.63f, C(0x424A57)), 19.5f, 170, 354, 136, 'C', 'T');
            var cap = Text("방 코드 입력", 13.9f, Color.white, "b", TextAnchor.UpperCenter);
            UiKit.Pos(cap, 0, 16.4f, 354, 20);
            _card.Add(cap);
            for (int k = 0; k < 6; k++)
            {
                var c = Box(new Color(1, 1, 1, 0.95f), 11.4f, 0.63f, CellLine);
                UiKit.Pos(c, 24.65f + k * 51.84f, 51.84f, 44.25f, 44.25f);
                c.pickingMode = PickingMode.Ignore;
                var d = Text("", 19.6f, Ink, "b", TextAnchor.MiddleCenter);
                UiKit.Pos(d, 0, 0, 44.25f, 44.25f);
                c.Add(d);
                _card.Add(c);
                _cells[k] = c; _digits[k] = d;
            }

            // 카드 아래 안내 (Figma에는 없음: 어디서 코드를 보는지 · 찾는 중 · 실패 이유)
            _hint = Put(Text("노트북 레슨 화면에 보이는 6자리 숫자예요", 13, Text2, "r", TextAnchor.UpperCenter), 0, 322, 393, 40, 'C', 'T');

            // 숫자 패드 (393 × 302, 아래에서 올라옴)
            _pad = Box(C(0xE7E6EA), 0);
            _pad.style.borderTopLeftRadius = 20; _pad.style.borderTopRightRadius = 20;
            _pad.style.position = Position.Absolute;
            _pad.style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("translate") };
            _pad.style.transitionDuration = new List<TimeValue> { new TimeValue(0.3f, TimeUnit.Second) };
            _pad.style.transitionTimingFunction = new List<EasingFunction> { new EasingFunction(EasingMode.EaseOutCubic) };
            _pad.style.translate = new Translate(0, 400);       // 처음엔 화면 밖
            Root.Add(_pad);
            var down = Button(new Color(0, 0, 0, 0.01f), 0, ClosePad);
            UiKit.Pos(down, 334, 0, 48, 36);
            PicIn(down, "keypad_down", 15, 12, 18, 12);
            _pad.Add(down);
            for (int k = 0; k < 12; k++)
            {
                int row = k / 3, col = k % 3;
                string label = k < 9 ? (k + 1).ToString() : k == 10 ? "0" : k == 9 ? "" : "연결";
                Color bg = k == 9 ? new Color(0, 0, 0, 0.01f) : k == 11 ? Ink : Color.white;
                int key = k;
                var b = Button(bg, 8, () => Key(key));
                UiKit.Pos(b, 8 + col * 128, 38 + row * 56, 121, 50);
                if (k == 11) _connectKey = b;
                if (k == 9) PicIn(b, "arrow_left", 49, 14, 22, 22);          // 한 자리 지우기 (⌫ 글꼴이 없어 화살표 그림)
                else
                {
                    var t = Text(label, k == 11 ? 16 : 21, k == 11 ? Color.white : Ink, "m", TextAnchor.MiddleCenter);
                    UiKit.Pos(t, 0, 0, 121, 50);
                    b.Add(t);
                }
                _pad.Add(b);
            }
        }

        void OpenPad() { _padOpen = true; Arrange(); }
        void ClosePad() { _padOpen = false; Arrange(); }

        void Key(int k)
        {
            if (k == 9) { if (_code.Length > 0) _code = _code.Substring(0, _code.Length - 1); }
            else if (k == 11) { Connect(); return; }
            else if (_code.Length < 6) _code += k == 10 ? "0" : (k + 1).ToString();
            ShowCode();
            if (_code.Length == 6) Connect();
        }

        void ShowCode()
        {
            // 6자리를 다 넣기 전에는 "연결"을 흐리게 (누르면 안내만)
            if (_connectKey != null) _connectKey.style.opacity = _code.Length == 6 ? 1f : 0.35f;
            for (int k = 0; k < 6; k++)
            {
                _digits[k].text = k < _code.Length ? _code[k].ToString() : "";
                // 다음에 넣을 칸 = 초록 테두리
                var line = k == _code.Length && _padOpen ? Live : CellLine;
                float w = k == _code.Length && _padOpen ? 2f : 0.63f;
                _cells[k].style.borderTopColor = _cells[k].style.borderBottomColor = _cells[k].style.borderLeftColor = _cells[k].style.borderRightColor = line;
                _cells[k].style.borderTopWidth = _cells[k].style.borderBottomWidth = _cells[k].style.borderLeftWidth = _cells[k].style.borderRightWidth = w;
            }
        }

        void Connect()
        {
            if (_code.Length != 6) { _hint.text = "방 코드 6자리를 다 넣어 주세요"; _hint.style.color = Wrong; return; }
            if (_sender == null) { _hint.text = "카메라 연결 기능을 찾지 못했어요"; _hint.style.color = Wrong; return; }
            if (!_sender.ConnectFromRoom(_code)) { _hint.text = _sender.LastError; _hint.style.color = Wrong; return; }
            PlayerPrefs.SetString("weiv.roomcode", _code);
            // QrConnects가 늘었으니 바로 후면 카메라 화면으로 (거기 칩이 "찾는 중 → 연결됨"을 보여 준다)
            _go("Camera");
        }

        protected override void Arrange()
        {
            // 패드는 늘 화면 아래에 두고, 닫혔을 때는 자기 높이만큼 아래로 내려 둔다 → translate 바뀜이 0.3초 동안 부드럽게 (민지 코멘트 12/9)
            float h = 302f + Mathf.Max(0, SafeB - 34f);
            Pos(_pad, 0, H - h, W, h);
            _pad.style.translate = new Translate(0, _padOpen ? 0 : h + 8);
            _pad.pickingMode = _padOpen ? PickingMode.Position : PickingMode.Ignore;
            ShowCode();
        }

        public override void Enter()
        {
            _connects = _sender != null ? _sender.QrConnects : 0;
            _code = "";
            _hint.text = "노트북 레슨 화면에 보이는 6자리 숫자예요"; _hint.style.color = Text2;
            _padOpen = false;     // 민지 코멘트(12/9): 코드 칸을 누르면 그때 패드가 아래에서 올라온다
            Arrange();
        }
    }

    /// <summary>
    /// 후면 카메라 (Figma 903:1591): 촬영 중. 뒤의 AR 카메라 화면이 그대로 보이고, 오른쪽 위 칩 = 노트북 연결 상태(누르면 카메라 자리 바꾸기),
    /// 가운데 아래 = 연결 끊기(연결돼 있으면 두 번 눌러야 끊김). 복습 버튼은 없음(촬영 중이라). 30초 동안 안 만지면 거치 모드(화면 어둡게, 계산·전송은 그대로)
    /// </summary>
    public class WeivCamera : WeivScreen
    {
        const float IdleToMount = 30f;
        readonly PoseSender _sender;
        readonly Action<string> _go;
        readonly Action _mount;
        readonly VisualElement _frame, _wait, _dot;
        readonly Label _toast;
        float _lastTouch, _stopArmed = -10f, _joinedAt = -1f;

        public override bool SeeThrough => !Application.isEditor;
        public override bool UsesCamera => true;
        public override bool Rotates => true;

        public WeivCamera(Action<string> go, PoseSender sender, Action mount)
        {
            _go = go; _sender = sender; _mount = mount;
            _wait = Box(C(0xEEF1E3, 0.95f), 26);
            Root.Add(_wait);
            PicIn(_wait, "profile_green", 0, 0, 123.6f, 123.6f).name = "profile";
            _frame = Box(null, 26, 1, new Color(1, 1, 1, 0.95f));
            Root.Add(_frame);
            Brand(onCamera: true);

            // 연결 상태 칩 (Figma 910:10054): 폰 그림 + 점. 점 색 = 초록 보내는 중 · 노랑 연결 중 · 빨강 못 찾음
            var chip = Put(new VisualElement { pickingMode = PickingMode.Position }, 277, 22, 94, 43, 'R', 'T');
            PicIn(chip, "link_chip_nodot", -8, -6, 110, 59);
            _dot = Box(Live, 6); Pos(_dot, 61, 15, 12, 12); chip.Add(_dot);
            Click(chip, () => CamSheet.Open(Root, _sender, null));

            var stop = Put(Button(Ink, 34, Stop, 1, new Color(1, 1, 1, 0.85f)), 162.5f, 686, 68, 68, 'C', 'B');
            PicIn(stop, "circle_stop", 18.5f - 1, 18.5f - 1, 29, 29);
            // Figma의 오른쪽 아래 기록 버튼(복습)은 뺐다 (12/9 범관: 촬영 중에는 복습으로 빠지지 않게. 복습은 끝난 뒤 처음 화면에서)
            _toast = Toast();
            Root.RegisterCallback<PointerDownEvent>(_ => _lastTouch = Time.unscaledTime, TrickleDown.TrickleDown);
        }

        protected override void Arrange()
        {
            Pos(_frame, 8, 8, W - 16, H - 16);
            Pos(_wait, 8, 8, W - 16, H - 16);
            var p = _wait.Q("profile");
            if (p != null) Pos(p, (W - 16 - 123.6f) / 2f, (H - 16 - 123.6f) / 2f, 123.6f, 123.6f);
        }

        public override void Enter()
        {
            _lastTouch = Time.unscaledTime;
            _wait.style.display = Application.isEditor ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void Stop()
        {
            float now = Time.unscaledTime;
            bool linked = _sender != null && _sender.Running;
            if (linked && now - _stopArmed > 3f) { _stopArmed = now; return; }     // 연결돼 있으면 한 번 더 눌러야 끊음 (레슨 중 실수 방지). 연결 전이면 바로 QR 안내로
            _sender?.Disconnect();
            _go("QrGuide");
        }

        public override void Tick()
        {
            float now = Time.unscaledTime;
            if (_sender == null) { SetToast(_toast, "카메라 연결 기능을 찾지 못했어요"); return; }
            var link = _sender.Link;
            string cam = $"카메라 {_sender.Cam}번 {PoseSender.CamName(_sender.Cam)}";
            bool sending = link == PoseSender.LinkState.Joined && _sender.ClockSynced;
            _dot.style.backgroundColor = sending ? Live
                : link == PoseSender.LinkState.Hello || link == PoseSender.LinkState.Joined ? C(0xE0A030)
                : C(0xD9534F);
            if (sending && _joinedAt < 0) _joinedAt = now;
            if (!sending) _joinedAt = -1f;

            string msg;
            if (now - _stopArmed < 3f) msg = "한 번 더 누르면 노트북 연결을 끊어요";
            else if (RtmwCoreMLRunner.CameraOff) msg = "카메라가 꺼져 있어요";
            else if (!_sender.Running) msg = "노트북에 연결하지 않았어요\n가운데 버튼을 눌러 QR부터 다시 해 주세요";
            else if (link == PoseSender.LinkState.Rejected) msg = "노트북이 거절했어요\n" + _sender.RejectMessage;
            else if (_sender.RoomSearching && link == PoseSender.LinkState.NotFound) msg = $"방 코드 {_sender.RoomCode}의 노트북을 못 찾았어요\n같은 와이파이인지, 코드가 맞는지 봐 주세요";
            else if (_sender.RoomSearching) msg = $"방 코드 {_sender.RoomCode}의 노트북을 찾는 중\n{cam}";
            else if (link == PoseSender.LinkState.NotFound) msg = "노트북을 찾는 중이에요\n같은 와이파이인지 확인해 주세요";
            else if (link == PoseSender.LinkState.Hello) msg = $"노트북에 인사하는 중 · {cam}";
            else if (!_sender.ClockSynced) msg = $"노트북과 시계를 맞추는 중 · {cam}";
            else if (now - _joinedAt < 4f) msg = $"연결됐어요 · {cam}";
            else msg = "";
            SetToast(_toast, msg);

            // 30초 동안 안 만지면 거치 모드 (보내는 중일 때만: 연결 문제는 화면에 보여야 함)
            if (sending && now - _lastTouch > IdleToMount) { _lastTouch = now; _mount?.Invoke(); }
        }
    }

    /// <summary>카메라 자리 고르기 창 (QR 안내 · 촬영 화면 공통). 고르면 PoseSender.ChooseCam (주소가 있으면 바로 다시 인사)</summary>
    public static class CamSheet
    {
        public static void Open(VisualElement root, PoseSender sender, Action changed)
        {
            if (sender == null) return;
            var items = new List<(string, bool, Action)>();
            for (int c = 1; c <= PoseSender.MaxCam; c++)
            {
                int n = c;
                items.Add(($"카메라 {n}번 · {PoseSender.CamName(n)}", sender.Cam == n, () =>
                {
                    if (sender.Running) sender.ChooseCam(n);   // 연결 중이면 새 번호로 다시 인사
                    else sender.SetCam(n);                     // 연결 전이면 번호만 (예전 주소로 인사하지 않게)
                    changed?.Invoke();
                }));
            }
            Sheet.Open(root, "이 폰의 카메라 자리", "QR에 번호가 있으면 그 번호를 써요. 학생 폰은 보통 1번 정면이에요", items);
        }
    }

    /// <summary>아래에서 올라오는 고르기 창 (흰 칸, 줄마다 누르기)</summary>
    public static class Sheet
    {
        public static VisualElement Open(VisualElement root, string title, string desc, List<(string label, bool on, Action a)> items)
        {
            var dim = new VisualElement { pickingMode = PickingMode.Position };
            dim.style.position = Position.Absolute;
            dim.style.left = 0; dim.style.top = 0; dim.style.right = 0; dim.style.bottom = 0;
            dim.style.backgroundColor = new Color(0, 0, 0, 0.35f);
            dim.style.justifyContent = Justify.FlexEnd;
            dim.style.alignItems = Align.Center;
            root.Add(dim);
            Click(dim, () => dim.RemoveFromHierarchy());

            var panel = new VisualElement { pickingMode = PickingMode.Position };
            panel.style.width = Length.Percent(100);
            panel.style.maxWidth = 420;
            panel.style.backgroundColor = new Color(0.98f, 0.98f, 0.97f, 1f);
            panel.style.borderTopLeftRadius = 28; panel.style.borderTopRightRadius = 28;
            panel.style.paddingLeft = 20; panel.style.paddingRight = 20; panel.style.paddingTop = 22; panel.style.paddingBottom = 34;
            panel.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
            panel.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            dim.Add(panel);
            // 손잡이 막대: 바깥을 누르면 닫힌다는 표시
            var grab = new VisualElement { pickingMode = PickingMode.Ignore };
            grab.style.width = 40; grab.style.height = 5; grab.style.alignSelf = Align.Center; grab.style.marginTop = -10; grab.style.marginBottom = 14;
            grab.style.backgroundColor = new Color(0, 0, 0, 0.15f);
            Radius(grab, 2.5f);
            panel.Add(grab);

            var t = Lbl(title, "b", 18, C(0x1F2022), 0); t.style.marginBottom = 6; panel.Add(t);
            if (!string.IsNullOrEmpty(desc)) { var d = Lbl(desc, "r", 13, C(0x575A56), 0); d.style.whiteSpace = WhiteSpace.Normal; d.style.marginBottom = 12; panel.Add(d); }
            var list = new ScrollView(ScrollViewMode.Vertical);
            list.style.maxHeight = 360;
            panel.Add(list);
            foreach (var it in items)
            {
                var row = new VisualElement { pickingMode = PickingMode.Position };
                row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Center;
                row.style.height = 52; row.style.paddingLeft = 16; row.style.paddingRight = 16; row.style.marginTop = 6;
                Radius(row, 16);
                row.style.backgroundColor = it.on ? C(0x1E1F22) : new Color(0, 0, 0, 0.04f);
                var l = Lbl(it.label, "m", 15, it.on ? Color.white : C(0x202124), 0); l.style.flexGrow = 1; row.Add(l);
                if (it.on) row.Add(Lbl("선택됨", "b", 13, Color.white, 0));
                var act = it.a;
                Click(row, () => { dim.RemoveFromHierarchy(); act?.Invoke(); });
                list.Add(row);
            }
            return dim;
        }
    }
}
