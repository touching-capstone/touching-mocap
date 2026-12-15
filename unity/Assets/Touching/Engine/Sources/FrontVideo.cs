// 정면 카메라 영상 → 화면 텍스처 (영상통화 · 미리보기용, 결정 0009 · 0019)
//
// 정면(카메라 1번)이 폰이면 폰 VideoSender가, 웹캠이면 tools/webcam_send.py가 같은 형식으로 TCP 9871에 JPEG를 보낸다.
// 여기서는 PhoneVideoReceiver로 받아 가장 최근 한 장만 Texture2D에 풀어 둔다 → 영상통화(LiveKit)가 이 텍스처를 그대로 올린다.
// 웹캠을 Unity가 또 열지 않는 이유: 같은 웹캠을 두 프로그램이 열면 인식이 60 → 30fps로 떨어지고 닫아도 안 돌아온다 (12/9 측정).
//
// 지키는 것
//   - 저장하지 않는다. 새 장이 오면 덮는다 (밀리면 버림)
//   - 인사(HELLO)로 승인된 주소만 받는다 (PhoneReceiverView의 카메라 상태에서 주소를 읽는다)
//   - 받기는 처음 Ensure()를 부를 때 시작한다 (실험 화면처럼 9871을 따로 여는 씬과 겹치지 않게)
using System.Collections.Generic;
using System.Net;
using UnityEngine;

namespace Touching.Sources
{
    public sealed class FrontVideo : MonoBehaviour
    {
        public const int FrontCam = 1;

        static FrontVideo _instance;

        /// <summary>없으면 만든다 (씬이 바뀌어도 남는다)</summary>
        public static FrontVideo Ensure()
        {
            if (_instance != null) return _instance;
            var go = new GameObject("FrontVideo (정면 영상)");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<FrontVideo>();
            return _instance;
        }

        public static FrontVideo Instance => _instance;

        /// <summary>정면 영상 (새 장이 오면 같은 텍스처에 덮어 쓴다). 아직 한 장도 없으면 null</summary>
        public Texture2D Texture => _hasFrame ? _tex : null;
        /// <summary>최근 1초 안에 새 장이 왔는가</summary>
        public bool Live => _hasFrame && Time.unscaledTime - _lastFrameAt < 1f;
        public float Fps { get; private set; }
        /// <summary>찍은 순간 → 화면에 풀 때까지 (ms, 노트북 시계 기준)</summary>
        public float DelayMs { get; private set; }
        public string Status => _rx != null ? _rx.Status : "꺼짐";

        PhoneVideoReceiver _rx;
        PhoneReceiverView _view;
        PhoneCamStatus _st;
        Texture2D _tex;
        bool _hasFrame;
        float _lastFrameAt, _allowAt, _fpsAt;
        int _seq = -1, _framesAt;
        volatile string[] _allowed = new string[0];

        void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _instance = this;
            _tex = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "정면 영상", wrapMode = TextureWrapMode.Clamp };
            _rx = new PhoneVideoReceiver { Allow = IsAllowed };
            if (!_rx.Start()) Debug.LogWarning("[정면 영상] " + _rx.Status);
        }

        // 받는 스레드에서 불린다: 인사로 승인된 주소만 (같은 컴퓨터의 웹캠 프로그램은 127.0.0.1)
        bool IsAllowed(IPAddress a)
        {
            string ip = a.IsIPv4MappedToIPv6 ? a.MapToIPv4().ToString() : a.ToString();
            foreach (var s in _allowed) if (s == ip || s.StartsWith(ip + ":")) return true;
            return false;
        }

        void Update()
        {
            if (_rx == null) return;
            float now = Time.unscaledTime;
            if (now >= _allowAt)
            {
                _allowAt = now + 0.5f;
                if (_view == null) _view = FindAnyObjectByType<PhoneReceiverView>();
                var rx = _view != null ? _view.Receiver : null;
                var list = new List<string>();
                if (rx != null)
                    for (int c = 1; c < PhoneReceiver.MaxCams; c++)
                    {
                        rx.GetStatus(c, ref _st);
                        if (_st.Seen && (_st.HelloOk || !rx.HelloRequired) && !string.IsNullOrEmpty(_st.Address)) list.Add(_st.Address);
                    }
                _allowed = list.ToArray();
            }

            // 한 프레임에 한 장만 푼다 (640×360 JPEG 약 2ms). 밀린 장은 TryTake가 이미 버렸다
            if (_rx.TryTake(FrontCam, ref _seq, out var jpg, out double shot) && _tex.LoadImage(jpg, false))
            {
                _hasFrame = true;
                _lastFrameAt = now;
                DelayMs = (float)((LaptopClock.Now - shot) * 1000.0);
            }
            if (now - _fpsAt >= 1f)
            {
                int f = _rx.Frames(FrontCam);
                Fps = (f - _framesAt) / (now - _fpsAt);
                _framesAt = f;
                _fpsAt = now;
            }
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
            _rx?.Dispose();
            _rx = null;
            if (_tex != null) Destroy(_tex);
        }
    }
}
