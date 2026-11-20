// 입장 준비 화면 컨트롤러 (#142): ① 휴대폰 카메라 연결 → ② 입장 전 미리보기 → (레슨 룸 입장)
// 디자인: Figma "weiv app" Page 4 (D 민지). 모양은 EntryScreens.uxml + Theme/WeivTheme.uss, 여기는 값 채우기·화면 넘기기만.
//
// 데이터는 모두 기존 코드에서 읽는다
//   - 노트북 주소 · 확인 번호 · 카메라 상태: PhoneConnectPanel (#116, B 수신기 위)
//   - 카메라 칸의 막대 인형: 폰이 보낸 2D 관절 (영상은 결정 0009 확정 뒤)
//   - 내 3D 캐릭터: myCharacterCamera 가 찍는 RenderTexture ("내 캐릭터" = 지금 FakePoseSource, W4 PhoneMocap)

using System;
using Touching.App.Connect;
using Touching.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    [RequireComponent(typeof(UIDocument))]
    public class EntryScreens : MonoBehaviour
    {
        [SerializeField] PhoneConnectPanel connect;
        [Tooltip("내 3D 캐릭터만 찍는 카메라. 비우면 3D 칸은 빈 칸")]
        [SerializeField] Camera myCharacterCamera;
        [Tooltip("개발용: 폰 없이도 '다음'·'레슨 룸 입장'을 누를 수 있게")]
        [SerializeField] bool allowWithoutPhones;

        /// <summary>"레슨 룸 입장"을 눌렀을 때 (레슨 화면이 생기면 거기서 받는다)</summary>
        public event Action EnterLessonRequested;

        static readonly int[] Cams = { 1, 2, 3 };

        VisualElement _connect, _preview;
        Label _address, _code, _previewStatus, _charHint;
        Button _next, _enter;
        readonly CamUi[] _cards = new CamUi[3];
        readonly CamUi[] _pvs = new CamUi[3];
        VisualElement _charRender;
        RenderTexture _rt;
        readonly Frame2D _frame = new Frame2D();
        float _nextRefresh, _nextEngineCheck;
        bool _canTake = true;

        struct CamUi
        {
            public Label Status, Info, Hint, LiveText;
            public VisualElement LiveDot;
            public SkeletonView Skeleton;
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

            _connect = root.Q("screen-connect");
            _preview = root.Q("screen-preview");
            _address = root.Q<Label>("laptop-address");
            _code = root.Q<Label>("confirm-code");
            _previewStatus = root.Q<Label>("preview-status");
            _charHint = root.Q<Label>("char-hint");
            _charRender = root.Q("char-render");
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
                Debug.Log("[입장 준비] 레슨 룸 입장 → 레슨 화면은 다음 단계에서 연결");
                EnterLessonRequested?.Invoke();
            };

            SetupCharacterRender();
            Show(_connect);
            OnCodeChanged(connect != null ? connect.ConfirmCode : "----");
            _nextRefresh = 0;
        }

        void OnDisable()
        {
            if (connect != null) connect.CodeChanged -= OnCodeChanged;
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
            return ui;
        }

        void Show(VisualElement screen)
        {
            _connect.EnableInClassList("screen--hidden", screen != _connect);
            _preview.EnableInClassList("screen--hidden", screen != _preview);
        }

        void OnCodeChanged(string code)
        {
            if (_code != null) _code.text = code;
        }

        void Update()
        {
            if (connect == null) return;

            // 막대 인형은 매 프레임 (부드럽게), 글씨는 1초에 4번
            if (Time.unscaledTime >= _nextEngineCheck) { _canTake = CanReadFrames(); _nextEngineCheck = Time.unscaledTime + 1f; }
            bool canTake = _canTake;
            int live = 0, withPerson = 0;
            for (int i = 0; i < 3; i++)
            {
                var st = connect.GetCamState(Cams[i], out float fps, out int w, out int h);
                bool on = st == PhoneConnectPanel.CamState.Connected || st == PhoneConnectPanel.CamState.NoPerson;
                if (on) live++;
                if (st == PhoneConnectPanel.CamState.Connected) withPerson++;

                if (on && canTake && connect.Receiver != null && connect.Receiver.TryTake(Cams[i], _frame))
                {
                    _cards[i].Skeleton.Set(_frame);
                    _pvs[i].Skeleton.Set(_frame);
                }
                else if (!on)
                {
                    _cards[i].Skeleton.ClearPose();
                    _pvs[i].Skeleton.ClearPose();
                }

                if (Time.unscaledTime >= _nextRefresh) Refresh(i, st, fps, h);
            }

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            _address.text = connect.LaptopAddress.Length > 0 ? connect.LaptopAddress : "와이파이 확인";
            bool allLive = live == 3;
            _next.SetEnabled(allLive || allowWithoutPhones);
            _enter.SetEnabled(allLive || allowWithoutPhones);
            bool ready = withPerson == 3;
            _previewStatus.text = $"카메라 {live}대 연결됨  ·  {(ready ? "동작 인식 준비 완료" : "모든 카메라에 전신이 보이게 서 주세요")}";
            _charHint.text = ready ? "동작 인식 준비 완료" : "동작 인식 준비 중";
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
            c.Hint.text = on ? "관절 기다리는 중" : "카메라 영상 미리보기";

            var p = _pvs[i];
            p.LiveDot.EnableInClassList("live__dot--off", !on);
            p.LiveText.text = on ? "LIVE" : PhoneConnectPanel.Label(st);
            p.Info.text = on ? $"{(height > 0 ? height + "p" : "")} · {fps:F0}fps" : "—";
            p.Hint.style.display = p.Skeleton.HasPose ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>
        /// 수신기는 프레임을 "가져가면 지우는" 방식(TryTake)뿐이라, 3D 엔진(PhoneMocap)이 돌 때 화면이 가져가면 엔진이 프레임을 놓친다.
        /// 엔진이 켜져 있으면 막대 인형을 그리지 않는다 (B에게 지우지 않고 보는 TryPeek 요청).
        /// </summary>
        static bool CanReadFrames()
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (mb.isActiveAndEnabled && mb.GetType().Name == "PhoneMocap") return false;
            return true;
        }

        void SetupCharacterRender()
        {
            if (myCharacterCamera == null || _charRender == null) return;
            _rt = new RenderTexture(788, 840, 24) { name = "MyCharacterPreview" };   // 칸(394×420)의 2배
            myCharacterCamera.targetTexture = _rt;
            _charRender.style.backgroundImage = Background.FromRenderTexture(_rt);
        }
    }
}
