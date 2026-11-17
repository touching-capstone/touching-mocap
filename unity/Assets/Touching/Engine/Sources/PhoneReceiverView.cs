// 폰 수신기를 켜고 상태를 화면에 보여 주는 컴포넌트 (#32)
//
// 사용법
//   1) 빈 오브젝트에 이 컴포넌트 추가 → Play
//   2) 화면 왼쪽 위에 나오는 "이 노트북 주소"를 폰 앱에 입력 → 폰에서 보내기 시작
//   3) 카메라별로 fps · 빠짐 · 시계 오차 · 왕복 · 지연이 나오면 정상
// 폰 없이 시험: python3 tools/fake_phone.py (같은 컴퓨터에서 가짜 폰 실행)
// 받기와 Pong 응답은 별도 스레드라 Unity 창이 뒤에 있어도 시계 맞추기는 계속된다.
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Touching.Core;
using UnityEngine;

namespace Touching.Sources
{
    public class PhoneReceiverView : MonoBehaviour
    {
        [Tooltip("폰이 보내는 포트 (결정 0004). 폰 앱과 같아야 한다")]
        public int port = PhoneReceiver.DefaultPort;
        [Tooltip("0이면 모든 세션을 받는다. QR 단계에서 세션 코드를 넣는다")]
        public int session;
        [Tooltip("화면에 상태 글씨를 그린다")]
        public bool showOnScreen = true;
        [Tooltip("켜면 화면 왼쪽 아래에 그린다 (다른 시험 화면과 같이 띄울 때)")]
        public bool anchorBottom;
        [Tooltip("상태 글씨 크기")]
        public int fontSize = 16;

        [Header("상태 (보기용)")]
        public string status = "대기";
        [TextArea(4, 10)] public string detail = "";

        /// <summary>다른 엔진 코드가 프레임을 꺼내 갈 때 쓴다 (TryTake)</summary>
        public PhoneReceiver Receiver { get; private set; }

        readonly StringBuilder sb = new StringBuilder(512);
        string myAddresses = "";
        float nextRefresh;
        PhoneCamStatus s;
        GUIStyle style;

        void OnEnable()
        {
            Receiver = new PhoneReceiver { Session = (ushort)Mathf.Clamp(session, 0, 65535) };
            Receiver.Start(port);
            myAddresses = LocalAddresses();
            nextRefresh = 0;
        }

        void OnDisable()
        {
            if (Receiver != null) Receiver.Dispose();
            Receiver = null;
        }

        void Update()
        {
            if (Receiver == null || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.25f;   // 글씨는 1초에 4번만 다시 만든다
            status = Receiver.Status;

            sb.Length = 0;
            sb.Append("폰 수신 · ").Append(status).Append('\n');
            sb.Append("이 노트북 주소: ").Append(myAddresses.Length > 0 ? myAddresses : "(못 찾음 — 와이파이 확인)").Append('\n');
            int shown = 0;
            for (int cam = 0; cam < PhoneReceiver.MaxCams; cam++)
            {
                Receiver.GetStatus(cam, ref s);
                if (!s.Seen) continue;
                shown++;
                sb.Append("카메라 ").Append(cam).Append(" (").Append(s.Address).Append(") · ");
                if (s.SilentSec > 1f)
                {
                    sb.Append("연결 끊김 ").Append(s.SilentSec.ToString("F0")).Append("초\n");
                    continue;
                }
                if (s.Width == 0)
                {
                    sb.Append("시계 신호만 옴 (관절 없음 — 폰에서 RTMW가 도는지 확인)\n");
                    continue;
                }
                sb.Append(s.Fps.ToString("F0")).Append("fps · 빠짐 최근 1초 ").Append(s.LostLastSec).Append(" (누적 ").Append(s.Lost).Append(')');
                if (s.Late > 0) sb.Append(" · 늦음 ").Append(s.Late);
                if (s.ClockSynced)
                {
                    sb.Append(" · 시계 ±").Append(s.ClockErrMs.ToString("F1")).Append("ms · 왕복 ").Append(s.RttMs.ToString("F0")).Append("ms");
                    if (s.LatencyAvgMs >= 0)
                        sb.Append(" · 지연 평균 ").Append(s.LatencyAvgMs.ToString("F0")).Append("ms (최소 ").Append(s.LatencyMinMs.ToString("F0")).Append(")");
                }
                else sb.Append(" · 시계 맞추는 중");
                sb.Append(" · 폰 처리 ").Append(s.ProcessMs.ToString("F0")).Append("ms · 사람 ").Append(s.PersonFound ? "O" : "X");
                sb.Append('\n');
                sb.Append("    시계 차이 ").Append(s.ClockOffsetSec.ToString("F3")).Append("초 · ")
                  .Append(s.Width).Append('×').Append(s.Height).Append(" · fx ").Append(s.Fx.ToString("F0")).Append('\n');
            }
            if (shown == 0 && Receiver.Running) sb.Append("아직 아무 폰도 안 옴 (같은 와이파이인지, 방화벽 '허용'인지 확인)\n");
            if (Receiver.Unknown > 0) sb.Append("형식이 다른 패킷 ").Append(Receiver.Unknown).Append("개 (폰 앱 버전 확인)\n");
            if (Receiver.WrongSession > 0) sb.Append("다른 세션 패킷 ").Append(Receiver.WrongSession).Append("개 버림\n");
            detail = sb.ToString();
        }

        void OnGUI()
        {
            if (!showOnScreen || detail.Length == 0) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = fontSize, richText = false, wordWrap = false };
                style.normal.textColor = Color.white;
            }
            var size = style.CalcSize(new GUIContent(detail));
            var box = new Rect(10, anchorBottom ? Screen.height - size.y - 22 : 10, size.x + 20, size.y + 12);
            GUI.color = new Color(0, 0, 0, 0.6f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 10, box.y + 6, size.x, size.y), detail, style);
        }

        /// <summary>이 컴퓨터의 와이파이·유선 주소 (폰 앱에 입력할 값). 와이파이 주소를 앞에, VPN 주소(100.x)는 뒤에 둔다</summary>
        static string LocalAddresses()
        {
            var b = new StringBuilder();
            var other = new StringBuilder();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string a = ua.Address.ToString();
                        if (a.StartsWith("127.") || a.StartsWith("169.254.")) continue;
                        var to = a.StartsWith("100.") ? other : b;   // 100.x는 VPN(Tailscale 등) 주소라 폰이 못 쓴다 → 뒤로
                        if (to.Length > 0) to.Append(", ");
                        to.Append(a);
                    }
                }
            }
            catch (System.Exception) { }
            if (other.Length > 0) { if (b.Length > 0) b.Append(", "); b.Append(other); }
            return b.ToString();
        }
    }
}
