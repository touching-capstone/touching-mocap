using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using Touching.Phone.Pose;

namespace Touching.Phone.Net
{
    /// <summary>
    /// #102 폰 → 노트북 영상 보내기 (결정 0009 확정 조건을 재는 시험). 제품 기능이 아니다.
    /// Swift(RtmwVideo.swift)가 센터 스테이지 칸을 480p JPEG로 만들어 두면, 이 스레드가 가장 최근 장만 TCP로 보낸다.
    ///
    /// 통로 (#102 B 제안 그대로)
    /// - TCP 9871, 폰이 노트북으로 연결. 관절(UDP 9870)과 다른 통로이고 관절 전송은 그대로
    /// - 한 장 = [길이 4바이트][찍은 시각 8바이트][카메라 번호 1바이트][JPEG], 리틀 엔디언, 길이 = 뒤에 오는 바이트 수
    /// - 찍은 시각 = Frame2D.Time과 같은 값 (시계를 맞췄으면 노트북 시계, 초) → 노트북이 지연을 바로 계산
    /// - 밀리면 버린다: 보내는 중에 새로 만든 장은 다음 장으로 덮인다 (쌓지 않음)
    /// - 영상은 내 노트북으로만, 저장하지 않는다 (결정 0009)
    /// 주소·카메라 번호·시계는 PoseSender 것을 쓴다 → 관절 보내기를 먼저 켜야 시계가 맞는다.
    /// </summary>
    public class VideoSender : MonoBehaviour
    {
        public const int Port = 9871;
        /// <summary>#102 시작값 15fps</summary>
        public float fps = 15f;
        /// <summary>JPEG 품질 (0~1)</summary>
        [Range(0.1f, 1f)] public float quality = 0.6f;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void Rtmw_VideoSet(int on, double fps, float quality);
        [DllImport("__Internal")] static extern int Rtmw_VideoGetLatest(byte[] buf, int cap, double[] info5);
#endif

        PoseSender _pose;
        volatile bool _on;
        Thread _thread;
        readonly byte[] _jpeg = new byte[512 * 1024];
        readonly double[] _info = new double[5];      // 찍은 시각(폰), 장 번호, 압축 ms, 가로, 세로
        readonly byte[] _head = new byte[13];

        // 숫자 표시 (전송 스레드가 쓰고 화면이 읽음, 표시용이라 lock 없음)
        int _sent; long _bytes;
        volatile string _state = "꺼짐";
        double _encMs; int _w, _h;
        int _sentAtSecond; long _bytesAtSecond; float _secondStart, _fpsShown, _kbShown;

        void Start() => _pose = GetComponent<PoseSender>();

        void Begin()
        {
            if (_pose == null) _pose = GetComponent<PoseSender>();
            if (_pose == null || !IPAddress.TryParse(_pose.Host, out var ip)) { _state = "노트북 주소 형식이 틀림"; return; }
            _on = true;
            _sent = 0; _bytes = 0; _sentAtSecond = 0; _bytesAtSecond = 0; _secondStart = Time.unscaledTime;
#if UNITY_IOS && !UNITY_EDITOR
            Rtmw_VideoSet(1, fps, quality);
#endif
            var ep = new IPEndPoint(ip, Port);
            byte cam = (byte)_pose.Cam;
            _thread = new Thread(() => Loop(ep, cam)) { IsBackground = true, Name = "Touching.VideoSender" };
            _thread.Start();
            Debug.Log($"[VideoSender] 시작 → {ep} · 카메라 {cam} · {fps}fps · 품질 {quality}");
        }

        void Stop()
        {
            _on = false;
#if UNITY_IOS && !UNITY_EDITOR
            Rtmw_VideoSet(0, fps, quality);
#endif
            if (_thread != null && _thread.IsAlive) _thread.Join(1500);
            _thread = null;
            _state = "꺼짐";
        }

        void OnDestroy() => Stop();

        void Loop(IPEndPoint ep, byte cam)
        {
            int lastSeq = -1;
            while (_on)
            {
                // 결정 0012: 영상은 인사(HELLO)가 승인된 노트북에만 보낸다 (#170)
                if (_pose != null && !_pose.Joined) { _state = "노트북 승인 기다리는 중 (관절 보내기 먼저)"; Thread.Sleep(50); continue; }
                Socket s = null;
                try
                {
                    _state = "연결 중…";
                    s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, SendTimeout = 1000 };
                    var ar = s.BeginConnect(ep, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(1000)) throw new SocketException((int)SocketError.TimedOut);
                    s.EndConnect(ar);
                    _state = "연결됨";
                    while (_on && (_pose == null || _pose.Joined))   // 승인이 풀리면(노트북 다시 켜짐) 끊고 다시 기다림
                    {
                        int n = 0;
#if UNITY_IOS && !UNITY_EDITOR
                        n = Rtmw_VideoGetLatest(_jpeg, _jpeg.Length, _info);
#endif
                        int seq = (int)_info[1];
                        if (n <= 0 || seq == lastSeq || PoseSender.Paused) { Thread.Sleep(2); continue; }   // 06 카메라 Off면 영상도 안 보냄
                        lastSeq = seq;
                        double t = _pose != null ? _pose.ToLaptopTime(_info[0]) : _info[0];
                        WriteHeader(n, t, cam);
                        SendAll(s, _head, _head.Length);
                        SendAll(s, _jpeg, n);
                        Interlocked.Increment(ref _sent);
                        Interlocked.Add(ref _bytes, n + _head.Length);
                        _encMs = _info[2]; _w = (int)_info[3]; _h = (int)_info[4];
                    }
                }
                catch (Exception e)
                {
                    _state = "끊김: " + (e is SocketException se ? se.SocketErrorCode.ToString() : e.Message) + " → 다시 연결";
                    Thread.Sleep(500);
                }
                finally
                {
                    try { s?.Close(); } catch { /* 이미 닫힘 */ }
                }
            }
        }

        /// <summary>[길이 4][찍은 시각 8][카메라 1], 리틀 엔디언. 길이 = 시각 8 + 카메라 1 + JPEG</summary>
        void WriteHeader(int jpegLen, double time, byte cam)
        {
            uint len = (uint)(8 + 1 + jpegLen);
            for (int i = 0; i < 4; i++) _head[i] = (byte)(len >> (8 * i));
            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(time);
            for (int i = 0; i < 8; i++) _head[4 + i] = (byte)(bits >> (8 * i));
            _head[12] = cam;
        }

        static void SendAll(Socket s, byte[] b, int n)
        {
            int off = 0;
            while (off < n) off += s.Send(b, off, n - off, SocketFlags.None);
        }

        void Update()
        {
            if (Time.unscaledTime - _secondStart < 1f) return;
            float dt = Time.unscaledTime - _secondStart;
            int sent = _sent; long bytes = _bytes;
            int frames = sent - _sentAtSecond;
            _fpsShown = frames / dt;
            _kbShown = frames > 0 ? (bytes - _bytesAtSecond) / 1024f / frames : 0;
            _sentAtSecond = sent; _bytesAtSecond = bytes; _secondStart = Time.unscaledTime;
        }

        void OnGUI()
        {
            if (!Touching.Phone.UI.PhoneScreens.DevHud) return;   // 디자인 화면일 땐 시험용 화면을 숨김 (세 손가락 톡으로 전환)
            var area = HudLayout.Video;
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 30 };
            btn.normal.textColor = _on ? Color.cyan : Color.white;
            if (GUI.Button(new Rect(area.x, area.y, area.width * 0.38f, area.height), _on ? "■ 영상 멈춤" : "▶ 영상 보내기 (시험)", btn))
            {
                if (_on) Stop(); else Begin();
            }
            var label = new GUIStyle(GUI.skin.label) { fontSize = 26, wordWrap = true };
            label.normal.textColor = Color.white;
            string clock = _pose != null && _pose.ClockSynced ? "" : " · 시계 안 맞음(관절 보내기 먼저)";
            string text = !_on ? $"TCP {Port} · {fps:F0}fps · 센터 스테이지 칸 480p JPEG" :
                $"{_fpsShown:F0}fps · {_kbShown:F0}KB/장 · 압축 {_encMs:F1}ms · {_w}×{_h} · {_state}{clock}";
            GUI.Label(new Rect(area.x + area.width * 0.4f, area.y, area.width * 0.6f, area.height), text, label);
        }
    }
}
