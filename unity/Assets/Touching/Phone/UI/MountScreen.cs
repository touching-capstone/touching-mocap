using System;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.XR.ARFoundation;
using Touching.Phone.Net;
using static Touching.Phone.UI.UiKit;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 거치 모드 (07 "레슨 룸 입장" 다음). Figma에 없는 화면 — 거치하면 폰 화면은 사람 반대쪽을 보므로 아무도 안 본다.
    /// 레슨 동안 폰이 덜 데워지고 배터리를 덜 쓰게:
    /// - 화면을 검게, 밝기를 거의 0으로 (들어올 때 밝기를 기억했다가 나갈 때 되돌림)
    /// - Unity 화면 그리기를 1초 10번으로, AR 카메라 배경 그리기 끔
    /// - 관절 계산·전송은 Swift가 화면과 따로 돌리므로 그대로 60fps (#36). 노트북 영상(#102)도 그대로
    /// 두 번 톡하면 07로 돌아간다. 화면 꺼짐(자동 잠금)은 앱 전체에서 막는다 (PhoneScreens)
    /// </summary>
    public class MountScreen
    {
        const float DimBrightness = 0.02f;
        const int MountFps = 10;

        readonly PoseSender _sender;
        readonly Action _back;
        readonly Label _state;
        float _prevBrightness = -1f;
        int _prevFps;
        ARCameraBackground _arBg;
        bool _arBgWas;
        float _lastTap = -10f;
        bool _active;

        public VisualElement Root { get; }

        public MountScreen(StyleSheet theme, PoseSender sender, Action back)
        {
            _sender = sender;
            _back = back;
            Root = new VisualElement();
            if (theme != null) Root.styleSheets.Add(theme);
            var screen = new VisualElement();
            screen.AddToClassList("screen");
            screen.style.backgroundColor = Color.black;
            screen.style.alignItems = Align.Center;
            screen.style.justifyContent = Justify.Center;
            Root.Add(screen);

            var title = Lbl("레슨 중 · 화면을 꺼 둡니다", "m", 15, White(0.3f), -0.15f);
            title.style.marginBottom = 8;
            screen.Add(title);
            _state = Lbl("", "r", 12, White(0.22f), -0.12f);
            screen.Add(_state);
            var hint = Lbl("두 번 톡하면 돌아가기", "r", 11, White(0.16f), -0.11f);
            hint.style.position = Position.Absolute; hint.style.bottom = 48;
            screen.Add(hint);

            screen.RegisterCallback<PointerDownEvent>(_ =>
            {
                float now = Time.unscaledTime;
                if (now - _lastTap < 0.4f) { _lastTap = -10f; _back?.Invoke(); }
                else _lastTap = now;
            });
            screen.schedule.Execute(UpdateState).Every(1000);
            UpdateState();
        }

        void UpdateState()
        {
            bool running = _sender != null && _sender.Running;
            string cam = _sender != null ? $"카메라 {_sender.Cam}번" : "";
            var link = _sender != null ? _sender.Link : PoseSender.LinkState.Off;
            _state.text = !running ? "노트북에 연결하지 않음" :
                link == PoseSender.LinkState.Rejected ? "노트북이 거절함 · " + _sender.RejectMessage :
                link == PoseSender.LinkState.NotFound ? "노트북을 찾지 못함 · 계속 찾는 중" :
                link == PoseSender.LinkState.Hello ? $"노트북에 인사하는 중 · {cam}" :
                !_sender.ClockSynced ? $"노트북 연결 중 · {cam}" :
                PoseSender.Paused ? $"노트북 연결됨 · {cam} · 카메라 Off" :
                $"노트북으로 보내는 중 · {cam}";
        }

        /// <summary>들어올 때: 밝기·그리기 줄이기</summary>
        public void Enter()
        {
            if (_active) return;
            _active = true;
            _prevBrightness = Screen.brightness;
#if !UNITY_EDITOR
            Screen.brightness = DimBrightness;        // 에디터에서는 밝기를 안 건드림
#endif
            _prevFps = Application.targetFrameRate;
            Application.targetFrameRate = MountFps;
            _arBg = UnityEngine.Object.FindAnyObjectByType<ARCameraBackground>();
            if (_arBg != null) { _arBgWas = _arBg.enabled; _arBg.enabled = false; }
            // 마이크는 켜지 않는다: 12/4까지 레슨 음성은 노트북 마이크 (결정 0015 보류, #156 리뷰)
        }

        /// <summary>나갈 때: 되돌리기 (다른 화면으로 가면 PhoneScreens가 부름)</summary>
        public void Leave()
        {
            if (!_active) return;
            _active = false;
#if !UNITY_EDITOR
            if (_prevBrightness >= 0) Screen.brightness = _prevBrightness;
#endif
            Application.targetFrameRate = _prevFps;
            if (_arBg != null) _arBg.enabled = _arBgWas;
        }
    }
}
