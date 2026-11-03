// mocap.py 웹소켓(ws://맥:8765) 수신기 — Unity와 무관한 순수 C# (테스트·재사용용)
//
// mocap.py가 보내는 메시지
//   hello: {"type":"hello","joints":[133개 이름],"bones":...,"cams":...}   ← 접속 직후 1번
//   pose : {"type":"pose","t":..,"j":[[x,y,z] 또는 null, ...],"used":[카메라 수,...],"ncams":..,"lat_ms":..}
// 받는 쪽 스레드에서 해석하고, 메인 스레드는 TryTake로 가장 최근 프레임만 가져간다(밀린 프레임은 버림).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Touching.Retarget
{
    public sealed class MocapStream : IDisposable
    {
        public volatile string Status = "대기";
        public MocapJoints.Layout Layout { get; private set; }
        public int Received => received;
        public float LatencyMs => latMs;      // mocap.py가 잰 처리 지연 (촬영→삼각측량)
        public int Cams => ncams;

        readonly object gate = new object();
        float[] latest;
        double latestT;
        bool hasNew;
        int received, ncams;
        volatile float latMs;
        CancellationTokenSource cts;

        public void Start(string url)
        {
            Dispose();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            Task.Run(() => Loop(url, token));
        }

        public void Dispose()
        {
            if (cts == null) return;
            cts.Cancel();
            cts = null;
            Status = "정지";
        }

        /// <summary>새 프레임이 있으면 133점 xyz(없는 관절은 NaN)를 꺼낸다.</summary>
        public bool TryTake(out float[] xyz, out double t)
        {
            lock (gate)
            {
                xyz = latest; t = latestT;
                if (!hasNew) return false;
                hasNew = false;
                return true;
            }
        }

        async Task Loop(string url, CancellationToken ct)
        {
            var buf = new byte[1 << 16];
            var ms = new MemoryStream();
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using (var ws = new ClientWebSocket())
                    {
                        Status = "연결 중 " + url;
                        await ws.ConnectAsync(new Uri(url), ct);
                        Status = "연결됨 (hello 대기)";
                        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                        {
                            ms.SetLength(0);
                            WebSocketReceiveResult r;
                            do
                            {
                                r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                                if (r.MessageType == WebSocketMessageType.Close) break;
                                ms.Write(buf, 0, r.Count);
                            } while (!r.EndOfMessage);
                            if (r.MessageType == WebSocketMessageType.Close) break;
                            Handle(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
                        }
                    }
                    if (!ct.IsCancellationRequested) Status = "연결 끊김 (2초 후 재시도)";
                }
                catch (OperationCanceledException) { break; }
                catch (Exception e)
                {
                    Status = "연결 실패: " + (e.InnerException ?? e).Message + " (2초 후 재시도)";
                }
                try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { break; }
            }
        }

        /// <summary>메시지 하나 처리 (테스트에서도 직접 호출).</summary>
        public void Handle(string text)
        {
            var m = MiniJson.Parse(text) as Dictionary<string, object>;
            if (m == null) return;
            object type;
            m.TryGetValue("type", out type);
            if ((type as string) == "hello")
            {
                var names = new List<string>();
                foreach (var n in (List<object>)m["joints"]) names.Add((string)n);
                Layout = MocapJoints.Layout.FromNames(names);
                Status = "수신 중 (관절 " + names.Count + "개)";
                return;
            }
            if ((type as string) != "pose" || Layout == null) return;

            var j = (List<object>)m["j"];
            var xyz = new float[j.Count * 3];
            for (int i = 0; i < j.Count; i++)
            {
                var p = j[i] as List<object>;
                for (int ax = 0; ax < 3; ax++)
                    xyz[i * 3 + ax] = p != null && p[ax] != null ? (float)(double)p[ax] : float.NaN;
            }
            object v;
            double t = m.TryGetValue("t", out v) && v is double ? (double)v : 0;
            if (m.TryGetValue("lat_ms", out v) && v is double) latMs = (float)(double)v;
            if (m.TryGetValue("ncams", out v) && v is double) ncams = (int)(double)v;
            lock (gate) { latest = xyz; latestT = t; hasNew = true; }
            Interlocked.Increment(ref received);
        }
    }

    /// <summary>작은 JSON 해석기: 객체→Dictionary, 배열→List, 숫자→double, 문자열, true/false, null.</summary>
    public static class MiniJson
    {
        public static object Parse(string s)
        {
            int i = 0;
            try { return Value(s, ref i); }
            catch (Exception) { return null; }
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>();
                i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i);
                    string k = Str(s, ref i);
                    Ws(s, ref i); i++;                 // ':'
                    d[k] = Value(s, ref i);
                    Ws(s, ref i);
                    if (s[i++] == '}') return d;      // 아니면 ','
                }
            }
            if (c == '[')
            {
                var l = new List<object>();
                i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (s[i++] == ']') return l;
                }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 3 && string.CompareOrdinal(s, i, "NaN", 0, 3) == 0) { i += 3; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;                                       // 여는 '"'
            while (s[i] != '"')
            {
                if (s[i] == '\\')
                {
                    i++;
                    char e = s[i];
                    if (e == 'u') { sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
                    else sb.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e == 'r' ? '\r' : e == 'b' ? '\b' : e == 'f' ? '\f' : e);
                }
                else sb.Append(s[i]);
                i++;
            }
            i++;
            return sb.ToString();
        }
    }
}
