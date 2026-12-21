// 정면 카메라 영상 → 화면 텍스처 (영상통화 · 미리보기용, 결정 0009 · 0019)
//
// 정면(카메라 1번)이 폰이면 폰 VideoSender가, 웹캠이면 웹캠 보내기 프로그램(tools/webcam_video.py)이 같은 형식으로 TCP 9871에 JPEG를 보낸다.
// 12/17: 옆 웹캠(2 · 3번) 영상도 받는다 → TextureOf(번호). 화면이 달라고 할 때만 푼다. 폰은 여전히 정면만 보낸다 (0019)
// 9871을 다른 앱이 잡고 있으면 2초마다 다시 연다 (12/14: 같은 맥에서 WEIV 2개를 켜서 한 번 실패하고 끝까지 영상이 안 떴다)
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

        sealed class Slot { public Texture2D Tex; public bool Has; public float LastAt, AskedAt = -10f; public int Seq = -1; }
        readonly Slot[] _slots = new Slot[PhoneReceiver.MaxCams];

        /// <summary>정면 영상 (새 장이 오면 같은 텍스처에 덮어 쓴다). 아직 한 장도 없으면 null</summary>
        public Texture2D Texture => _slots[FrontCam].Has ? _slots[FrontCam].Tex : null;
        /// <summary>최근 1초 안에 새 장이 왔는가</summary>
        public bool Live => IsLive(FrontCam);
        bool IsLive(int cam) => _slots[cam].Has && Time.unscaledTime - _slots[cam].LastAt < 1f;

        /// <summary>그 카메라의 지금 영상. 1초 안에 새 장이 없으면 null. 보여 주는 동안 매 프레임 부른다 (옆 카메라는 부를 때만 푼다)</summary>
        public Texture2D TextureOf(int cam)
        {
            if (cam <= 0 || cam >= _slots.Length) return null;
            _slots[cam].AskedAt = Time.unscaledTime;
            return IsLive(cam) ? _slots[cam].Tex : null;
        }

        public float Fps { get; private set; }
        /// <summary>찍은 순간 → 화면에 풀 때까지 (ms, 노트북 시계 기준)</summary>
        public float DelayMs { get; private set; }
        public string Status => _rx != null ? _rx.Status : "꺼짐";
        /// <summary>영상을 받을 통로(9871)를 못 열었다 = 다른 WEIV가 켜져 있다</summary>
        public bool PortBusy => _rx != null && !_rx.Running;

        PhoneVideoReceiver _rx;
        PhoneReceiverView _view;
        PhoneCamStatus _st;
        float _allowAt, _fpsAt, _openAt;
        int _framesAt, _turn;
        volatile string[] _allowed = new string[0];

        void Awake()
        {
            for (int i = 0; i < _slots.Length; i++) _slots[i] = new Slot();
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _instance = this;
            _rx = new PhoneVideoReceiver { Allow = IsAllowed };
            _openAt = Time.unscaledTime + 2f;
            if (!_rx.Start()) Debug.LogWarning("[정면 영상] " + _rx.Status + " · WEIV가 하나 더 켜져 있으면 꺼 주세요 (2초마다 다시 열어요)");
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
            if (!_rx.Running && now >= _openAt)
            {
                _openAt = now + 2f;
                if (_rx.Start()) Debug.Log("[정면 영상] 영상 포트를 열었어요");
            }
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

            // 한 프레임에 한 장만 푼다 (640×360 JPEG 약 2ms). 밀린 장은 TryTake가 이미 버렸다. 카메라는 돌아가며
            for (int k = 0; k < _slots.Length; k++)
            {
                int cam = (_turn + k) % _slots.Length;
                var s = _slots[cam];
                if (cam == 0 || (cam != FrontCam && now - s.AskedAt > 0.5f)) continue;
                if (!_rx.TryTake(cam, ref s.Seq, out var jpg, out double shot)) continue;
                if (s.Tex == null) s.Tex = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "카메라 영상 " + cam, wrapMode = TextureWrapMode.Clamp };
                if (s.Tex.LoadImage(jpg, false))
                {
                    s.Has = true;
                    s.LastAt = now;
                    if (cam == FrontCam) DelayMs = (float)((LaptopClock.Now - shot) * 1000.0);
                }
                _turn = cam + 1;
                break;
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
            foreach (var s in _slots) if (s != null && s.Tex != null) Destroy(s.Tex);
        }
    }
}
