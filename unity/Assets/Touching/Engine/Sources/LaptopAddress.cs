// 폰이 찾아올 노트북 주소 고르기 (#172). 순수 C#.
//
// 왜 따로 있나: 11/23 촬영 날 화면이 못 쓰는 주소를 보여 줬다 — 192.0.0.2(아이폰 테더링이 주는 가짜 주소),
// 100.x(VPN), 학교 와이파이 주소. 진짜 주소(맥 인터넷 공유 192.168.2.1)는 "공유기가 없는 어댑터"라고 빠져 있었다.
// QR에 틀린 주소가 들어가면 폰이 영영 못 찾으므로, 고르는 규칙을 한곳에 둔다.
//
// 규칙
//   1) 폰이 이미 하나라도 붙었으면 그 폰 쪽으로 나가는 주소가 정답이다 → Toward(폰 IP)
//   2) 아직 없으면 후보 중에서: 집·공유기 주소(192.168.x · 10.x · 172.16~31.x)를 먼저, 그 밖의 주소는 뒤에
//   3) 뺀다: 127.x(자기 자신) · 169.254.x(자동 주소) · 100.64~127.x(VPN) · 192.0.0.x(IPv6 전용 망의 가짜 IPv4) · 터널
// 후보가 여럿이면 화면에서 바꿀 수 있게 Candidates()를 다 준다.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Touching.Sources
{
    public static class LaptopAddress
    {
        /// <summary>가장 그럴듯한 주소 하나. 없으면 빈 글자</summary>
        public static string Best()
        {
            var c = Candidates();
            return c.Count > 0 ? c[0] : "";
        }

        /// <summary>폰이 찾아올 수 있을 만한 주소들, 그럴듯한 것부터</summary>
        public static List<string> Candidates()
        {
            var home = new List<string>();
            var other = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] b = ua.Address.GetAddressBytes();
                        if (!Usable(b)) continue;
                        string a = ua.Address.ToString();
                        var list = IsHome(b) ? home : other;
                        if (!list.Contains(a)) list.Add(a);
                    }
                }
            }
            catch (Exception) { }
            home.AddRange(other);
            return home;
        }

        /// <summary>이 폰(상대 주소)에게 패킷을 보낼 때 노트북이 쓰는 주소. 폰이 붙은 뒤에는 이것이 정답이다. 모르면 빈 글자</summary>
        public static string Toward(IPAddress phone)
        {
            if (phone == null || phone.AddressFamily != AddressFamily.InterNetwork) return "";
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect(phone, 9);   // UDP라 실제로 보내는 것은 없다. 어느 길로 나갈지만 정해진다
                    var local = s.LocalEndPoint as IPEndPoint;
                    return local != null && Usable(local.Address.GetAddressBytes()) ? local.Address.ToString() : "";
                }
            }
            catch (Exception) { return ""; }
        }

        /// <summary>폰이 찾아올 수 있는 주소인가 (자기 자신 · 자동 주소 · VPN · 가짜 IPv4가 아닌가)</summary>
        public static bool Usable(byte[] b)
        {
            if (b == null || b.Length != 4) return false;
            if (b[0] == 127 || b[0] == 0) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;
            if (b[0] == 192 && b[1] == 0 && b[2] == 0) return false;
            return true;
        }

        static bool IsHome(byte[] b) =>
            (b[0] == 192 && b[1] == 168) || b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
    }
}
