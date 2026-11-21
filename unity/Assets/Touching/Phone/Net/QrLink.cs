using System;
using System.Net;

namespace Touching.Phone.Net
{
    /// <summary>
    /// #119 노트북 QR 글자 풀기. 형식(제안, B·C와 확정 전): <c>touching://&lt;노트북 IP&gt;:9870?k=&lt;확인 번호&gt;</c>
    /// - k = 확인 번호 (결정 0012 인사에 쓰는 노트북 화면의 4자리). code=도 받는다
    /// - c = 카메라 번호(1~3)는 있으면 쓰고, 없으면 폰에서 고른 번호 그대로 (11/22 범관: QR 하나 + 폰에서 번호 고르기)
    /// - s = 예전 형식(결정 0004)의 세션 번호는 무시한다. 세션은 인사 승인 때 노트북이 준다
    /// - 포트는 지금 9870만 쓰므로 읽기만 한다
    /// Unity 없이 테스트할 수 있게 UnityEngine을 쓰지 않는다
    /// </summary>
    public static class QrLink
    {
        public const string Scheme = "touching://";

        /// <summary>QR 글자 → 노트북 주소·확인 번호·카메라 번호(없으면 0). 형식이 틀리면 false + 이유</summary>
        public static bool TryParse(string text, out string host, out string code, out int cam, out string error)
        {
            host = ""; code = ""; cam = 0; error = "";
            if (string.IsNullOrWhiteSpace(text)) { error = "QR이 비어 있어요"; return false; }
            text = text.Trim();
            if (!text.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) { error = "WEIV 노트북 QR이 아니에요"; return false; }
            string rest = text.Substring(Scheme.Length);

            string query = "";
            int q = rest.IndexOf('?');
            if (q >= 0) { query = rest.Substring(q + 1); rest = rest.Substring(0, q); }
            rest = rest.TrimEnd('/');
            int colon = rest.LastIndexOf(':');
            string hostPart = colon >= 0 ? rest.Substring(0, colon) : rest;
            if (!IPAddress.TryParse(hostPart, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            { error = "QR의 노트북 주소가 이상해요: " + hostPart; return false; }
            host = hostPart;

            foreach (var pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string key = pair.Substring(0, eq).Trim().ToLowerInvariant();
                string val = Uri.UnescapeDataString(pair.Substring(eq + 1).Trim());
                if (key == "k" || key == "code") code = val;
                else if (key == "c" && int.TryParse(val, out int c) && c >= 1 && c <= 3) cam = c;
            }
            if (code.Length > 0 && !Touching.Core.Hello.TryParseCode(code, out _)) { error = "QR의 확인 번호가 숫자가 아니에요"; code = ""; return false; }
            return true;
        }
    }
}
