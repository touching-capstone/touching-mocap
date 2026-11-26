// 폰 영상 받기 (결정 0009, #102) — 폰 VideoSender(TCP 9871)가 보내는 JPEG를 카메라별로 "가장 최근 한 장"만 들고 있는다. 순수 C#
//
// 통로 (폰 Phone/Net/VideoSender.cs와 같은 약속)
//   TCP 9871, 폰이 노트북으로 연결. 한 장 = [길이 4][찍은 시각 8][카메라 번호 1][JPEG], 리틀 엔디언, 길이 = 시각 8 + 카메라 1 + JPEG
//   찍은 시각 = Frame2D.Time과 같은 노트북 시계(초) → LaptopClock.Now와 빼면 지연
// 지키는 것
//   - 영상은 저장하지 않는다. 카메라마다 마지막 한 장만 메모리에 두고 새 장이 오면 덮는다 (밀리면 버림)
//   - Allow가 false인 주소(인사로 승인되지 않은 폰)는 바로 끊는다 (결정 0009: 연결 확인이 끝난 폰만)
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Touching.Sources
{
    public sealed class PhoneVideoReceiver : IDisposable
    {
        public const int DefaultPort = 9871;
        const int MaxCams = PhoneReceiver.MaxCams;
        const int MaxFrameBytes = 2 * 1024 * 1024;

        /// <summary>이 주소의 폰을 받아도 되는가 (받는 스레드에서 불린다 → 빨리 끝나고 스레드에 안전해야 한다). null이면 모두 받음</summary>
        public Func<IPAddress, bool> Allow;

        readonly object gate = new object();
        readonly byte[][] jpeg = new byte[MaxCams][];
        readonly double[] shotTime = new double[MaxCams];
        readonly int[] seq = new int[MaxCams];
        readonly int[] frames = new int[MaxCams];
        readonly string[] addr = new string[MaxCams];
        readonly List<TcpClient> clients = new List<TcpClient>();
        TcpListener listener;
        Thread acceptThread;
        volatile bool running;

        public volatile string Status = "꺼짐";
        public int Rejected { get; private set; }
        public bool Running => running;

        public bool Start(int port = DefaultPort)
        {
            if (running) return true;
            try
            {
                listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
            }
            catch (SocketException e)
            {
                Status = "영상 포트 " + port + "를 못 엶: " + e.SocketErrorCode;
                listener = null;
                return false;
            }
            running = true;
            acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "Touching.PhoneVideoReceiver" };
            acceptThread.Start();
            Status = "영상 기다리는 중 (TCP " + port + ")";
            return true;
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { if (!running) return; Thread.Sleep(100); continue; }
                var ep = c.Client.RemoteEndPoint as IPEndPoint;
                var allow = Allow;
                if (ep == null || (allow != null && !allow(ep.Address)))
                {
                    Rejected++;
                    try { c.Close(); } catch { /* 이미 닫힘 */ }
                    continue;
                }
                c.NoDelay = true;
                c.ReceiveTimeout = 3000;
                lock (gate) clients.Add(c);
                var t = new Thread(() => ReadLoop(c, ep.Address.ToString())) { IsBackground = true, Name = "Touching.PhoneVideo " + ep.Address };
                t.Start();
            }
        }

        void ReadLoop(TcpClient c, string from)
        {
            var head = new byte[13];
            try
            {
                var s = c.GetStream();
                while (running)
                {
                    if (!ReadFull(s, head, 13)) break;
                    uint len = BitConverter.ToUInt32(head, 0);
                    if (!BitConverter.IsLittleEndian) len = (uint)IPAddress.NetworkToHostOrder((int)len);
                    if (len < 9 || len > MaxFrameBytes) break;                      // 약속과 다른 자료 → 끊는다
                    double t = BitConverter.Int64BitsToDouble(BitConverter.ToInt64(head, 4));
                    int cam = head[12];
                    var buf = new byte[len - 9];
                    if (!ReadFull(s, buf, buf.Length)) break;
                    if (cam <= 0 || cam >= MaxCams) continue;
                    lock (gate)
                    {
                        jpeg[cam] = buf;                                                // 덮어쓴다 (쌓지 않음)
                        shotTime[cam] = t;
                        seq[cam]++;
                        frames[cam]++;
                        addr[cam] = from;
                    }
                }
            }
            catch (Exception) { /* 끊김 → 폰이 다시 연결한다 */ }
            finally
            {
                lock (gate) clients.Remove(c);
                try { c.Close(); } catch { /* 이미 닫힘 */ }
            }
        }

        static bool ReadFull(NetworkStream s, byte[] b, int n)
        {
            int off = 0;
            while (off < n)
            {
                int r = s.Read(b, off, n - off);
                if (r <= 0) return false;
                off += r;
            }
            return true;
        }

        /// <summary>lastSeq 뒤로 새 장이 왔으면 꺼낸다 (JPEG 바이트, 찍은 시각). 꺼낸 배열은 다시 쓰이지 않는다</summary>
        public bool TryTake(int cam, ref int lastSeq, out byte[] data, out double time)
        {
            data = null; time = 0;
            if ((uint)cam >= MaxCams) return false;
            lock (gate)
            {
                if (jpeg[cam] == null || seq[cam] == lastSeq) return false;
                lastSeq = seq[cam];
                data = jpeg[cam];
                time = shotTime[cam];
                return true;
            }
        }

        /// <summary>지금까지 받은 장 수 (fps 계산용)</summary>
        public int Frames(int cam) { lock (gate) return (uint)cam < MaxCams ? frames[cam] : 0; }

        public string Address(int cam) { lock (gate) return (uint)cam < MaxCams ? addr[cam] ?? "" : ""; }

        public void Dispose()
        {
            running = false;
            try { listener?.Stop(); } catch { /* 이미 멈춤 */ }
            lock (gate)
            {
                foreach (var c in clients) { try { c.Close(); } catch { /* 이미 닫힘 */ } }
                clients.Clear();
                for (int i = 0; i < MaxCams; i++) jpeg[i] = null;
            }
            Status = "꺼짐";
        }
    }
}
