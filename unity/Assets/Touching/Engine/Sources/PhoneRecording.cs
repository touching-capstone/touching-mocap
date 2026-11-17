// 폰 수신 녹화 파일 (.tmr) 쓰기·읽기 (#117) — Unity와 무관한 순수 C#
//
// 받은 UDP 패킷(Frame2D 709바이트, 시계 Ping 12바이트)을 "받은 그대로" 받은 시각과 함께 차례로 적는다.
// → 다시 틀면 수신기가 진짜 폰에게서 받을 때와 똑같은 길로 처리한다 (형식이 바뀌어도 녹화 코드는 그대로).
// 영상은 없다. 관절 좌표와 시각뿐이다 (결정 0009).
//
// 형식 (리틀 엔디언) — shared/schema/README.md "1-3. 녹화 파일"과 같다. 바꾸면 tools/recording.py도 같이 고친다.
//   파일 머리 16바이트: 'T''M''R''1' · ushort 판(=1) · ushort 0 · double 녹화 시작 시각(노트북 시계, 초)
//   기록(패킷마다):     double 받은 시각(노트북 시계, 초) · uint 보낸 폰 IPv4 · ushort 보낸 포트 · ushort 길이 n · 패킷 n바이트
// 옆에 같은 이름 + ".json"으로 사람이 읽는 요약(이름, 날짜, 길이, 카메라별 프레임·빠짐)을 같이 둔다.
using System;
using System.IO;
using System.Net;
using System.Text;
using Touching.Core;

namespace Touching.Sources
{
    /// <summary>리틀 엔디언 읽기·쓰기 (Core의 Bin은 Core 안에서만 쓸 수 있어서 따로 둔다)</summary>
    static class Le
    {
        public static void PutU16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        public static void PutU32(byte[] b, int o, uint v) { for (int k = 0; k < 4; k++) b[o + k] = (byte)(v >> (8 * k)); }
        public static void PutF64(byte[] b, int o, double d)
        {
            ulong v = (ulong)BitConverter.DoubleToInt64Bits(d);
            for (int k = 0; k < 8; k++) b[o + k] = (byte)(v >> (8 * k));
        }
        public static ushort GetU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        public static uint GetU32(byte[] b, int o) { uint v = 0; for (int k = 0; k < 4; k++) v |= (uint)b[o + k] << (8 * k); return v; }
        public static double GetF64(byte[] b, int o)
        {
            ulong v = 0;
            for (int k = 0; k < 8; k++) v |= (ulong)b[o + k] << (8 * k);
            return BitConverter.Int64BitsToDouble((long)v);
        }
    }

    public static class PhoneRecordingFormat
    {
        public const string Extension = ".tmr";
        public const ushort Version = 1;
        public const int FileHeader = 16, RecordHeader = 16, MaxPacket = 2048;
        public static readonly byte[] Magic = { (byte)'T', (byte)'M', (byte)'R', (byte)'1' };
    }

    /// <summary>녹화 한 번의 요약 (StopRecording이 돌려주고, .json에도 적힌다)</summary>
    public sealed class PhoneRecordingSummary
    {
        public string Path = "";
        public string Label = "", Note = "", StartedAt = "";
        public double StartClock, Seconds;
        public long Packets, Bytes;
        public readonly int[] Frames = new int[PhoneReceiver.MaxCams];
        /// <summary>녹화 구간 안에서 번호가 건너뛴 프레임 수 (와이파이에서 빠진 것)</summary>
        public readonly int[] Lost = new int[PhoneReceiver.MaxCams];
        public string Error = "";

        public string ToJson()
        {
            var sb = new StringBuilder(512);
            sb.Append("{\n");
            sb.Append("  \"format\": \"TMR1\",\n");
            sb.Append("  \"file\": ").Append(Quote(System.IO.Path.GetFileName(Path))).Append(",\n");
            sb.Append("  \"label\": ").Append(Quote(Label)).Append(",\n");
            sb.Append("  \"note\": ").Append(Quote(Note)).Append(",\n");
            sb.Append("  \"started_at\": ").Append(Quote(StartedAt)).Append(",\n");
            sb.Append("  \"laptop_clock_start\": ").Append(StartClock.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"seconds\": ").Append(Seconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"packets\": ").Append(Packets).Append(",\n");
            sb.Append("  \"bytes\": ").Append(Bytes).Append(",\n");
            sb.Append("  \"cameras\": {");
            bool first = true;
            for (int i = 0; i < Frames.Length; i++)
            {
                if (Frames[i] == 0) continue;
                if (!first) sb.Append(',');
                first = false;
                double fps = Seconds > 0 ? Frames[i] / Seconds : 0;
                sb.Append("\n    \"").Append(i).Append("\": {\"frames\": ").Append(Frames[i])
                  .Append(", \"lost\": ").Append(Lost[i])
                  .Append(", \"fps\": ").Append(fps.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
            }
            sb.Append(first ? "}\n" : "\n  }\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c < ' ') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }

    /// <summary>받는 스레드가 Write를, 메인 스레드가 Close를 부른다 (안에서 잠근다)</summary>
    public sealed class PhoneRecordingWriter : IDisposable
    {
        readonly object gate = new object();
        readonly byte[] head = new byte[PhoneRecordingFormat.RecordHeader];
        readonly uint[] firstSeq = new uint[PhoneReceiver.MaxCams], lastSeq = new uint[PhoneReceiver.MaxCams];
        Stream stream;
        double lastTime, lastFlush;
        public readonly PhoneRecordingSummary Summary = new PhoneRecordingSummary();

        public bool IsOpen { get { lock (gate) return stream != null; } }
        public long Packets { get { lock (gate) return Summary.Packets; } }
        public double Seconds { get { lock (gate) return Math.Max(0, lastTime - Summary.StartClock); } }
        public int Frames(int cam) { lock (gate) return (uint)cam < PhoneReceiver.MaxCams ? Summary.Frames[cam] : 0; }

        public PhoneRecordingWriter(string path, double startClock, string label, string note)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            stream = new BufferedStream(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), 1 << 16);
            Summary.Path = path; Summary.Label = label ?? ""; Summary.Note = note ?? "";
            Summary.StartedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            Summary.StartClock = startClock;
            lastTime = lastFlush = startClock;
            var h = new byte[PhoneRecordingFormat.FileHeader];
            Array.Copy(PhoneRecordingFormat.Magic, h, 4);
            Le.PutU16(h, 4, PhoneRecordingFormat.Version);
            Le.PutF64(h, 8, startClock);
            stream.Write(h, 0, h.Length);
        }

        /// <summary>패킷 하나를 적는다. 디스크 오류가 나면 녹화를 닫고 Summary.Error에 이유를 남긴다</summary>
        public void Write(double time, IPEndPoint from, byte[] packet, int n)
        {
            if (n <= 0 || n > PhoneRecordingFormat.MaxPacket) return;
            lock (gate)
            {
                if (stream == null) return;
                try
                {
                    Le.PutF64(head, 0, time);
                    uint ip = 0; int port = 0;
                    if (from != null)
                    {
                        var a = from.Address.GetAddressBytes();
                        if (a.Length == 4) ip = (uint)(a[0] | a[1] << 8 | a[2] << 16 | a[3] << 24);
                        port = from.Port;
                    }
                    Le.PutU32(head, 8, ip);
                    Le.PutU16(head, 12, port);
                    Le.PutU16(head, 14, n);
                    stream.Write(head, 0, head.Length);
                    stream.Write(packet, 0, n);
                    // 1초마다 디스크로 내보낸다 → Unity가 중간에 꺼져도 잃는 것은 마지막 1초뿐 (읽는 쪽은 잘린 끝을 그냥 끝으로 본다)
                    if (time - lastFlush >= 1.0) { stream.Flush(); lastFlush = time; }
                }
                catch (IOException e)
                {
                    Summary.Error = "디스크에 쓰지 못함: " + e.Message;
                    CloseLocked();
                    return;
                }
                lastTime = time;
                Summary.Packets++;
                Summary.Bytes += PhoneRecordingFormat.RecordHeader + n;
                if (n >= Frame2DCodec.Size && packet[0] == Frame2DCodec.Magic && packet[2] < PhoneReceiver.MaxCams)
                {
                    int cam = packet[2];
                    uint seq = Le.GetU32(packet, 6);
                    if (Summary.Frames[cam] == 0) firstSeq[cam] = seq;
                    lastSeq[cam] = seq;
                    Summary.Frames[cam]++;
                }
            }
        }

        public PhoneRecordingSummary Close()
        {
            lock (gate) { CloseLocked(); return Summary; }
        }

        void CloseLocked()
        {
            if (stream == null) return;
            try { stream.Flush(); stream.Dispose(); }
            catch (IOException e) { if (Summary.Error.Length == 0) Summary.Error = "파일을 닫지 못함: " + e.Message; }
            stream = null;
            Summary.Seconds = Math.Max(0, lastTime - Summary.StartClock);
            for (int i = 0; i < Summary.Frames.Length; i++)
            {
                // 번호가 처음부터 끝까지 이어졌다면 있어야 할 수 − 실제로 온 수. 폰이 중간에 다시 시작했으면 음수가 될 수 있어 0으로 자른다
                long span = Summary.Frames[i] > 0 ? (long)(lastSeq[i] - firstSeq[i]) + 1 : 0;
                Summary.Lost[i] = (int)Math.Max(0, Math.Min(int.MaxValue, span - Summary.Frames[i]));
            }
            try { File.WriteAllText(Summary.Path + ".json", Summary.ToJson(), new UTF8Encoding(false)); }
            catch (IOException e) { if (Summary.Error.Length == 0) Summary.Error = "요약(.json)을 쓰지 못함: " + e.Message; }
        }

        public void Dispose() => Close();
    }

    /// <summary>녹화 파일을 처음부터 차례로 읽는다</summary>
    public sealed class PhoneRecordingReader : IDisposable
    {
        readonly byte[] head = new byte[PhoneRecordingFormat.RecordHeader];
        Stream stream;
        public double StartClock { get; private set; }
        public string Path { get; private set; }

        public PhoneRecordingReader(string path)
        {
            Path = path;
            stream = new BufferedStream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), 1 << 16);
            var h = new byte[PhoneRecordingFormat.FileHeader];
            if (!Fill(h, h.Length) || h[0] != 'T' || h[1] != 'M' || h[2] != 'R' || h[3] != '1')
                throw new InvalidDataException("녹화 파일(.tmr)이 아닙니다: " + path);
            if (Le.GetU16(h, 4) != PhoneRecordingFormat.Version)
                throw new InvalidDataException("녹화 파일 판이 다릅니다: " + Le.GetU16(h, 4));
            StartClock = Le.GetF64(h, 8);
        }

        /// <summary>다음 패킷을 packet에 읽는다 (크기 MaxPacket 이상). 끝이면 false. 끝이 잘린 파일은 잘린 곳에서 끝난 것으로 본다</summary>
        public bool Next(out double time, out uint ip, out int port, byte[] packet, out int n)
        {
            time = 0; ip = 0; port = 0; n = 0;
            if (stream == null || !Fill(head, head.Length)) return false;
            time = Le.GetF64(head, 0);
            ip = Le.GetU32(head, 8);
            port = Le.GetU16(head, 12);
            n = Le.GetU16(head, 14);
            if (n <= 0 || n > packet.Length) { n = 0; return false; }
            return Fill(packet, n);
        }

        bool Fill(byte[] b, int count)
        {
            int got = 0;
            while (got < count)
            {
                int r = stream.Read(b, got, count - got);
                if (r <= 0) return false;
                got += r;
            }
            return true;
        }

        public void Dispose()
        {
            if (stream != null) stream.Dispose();
            stream = null;
        }
    }
}
