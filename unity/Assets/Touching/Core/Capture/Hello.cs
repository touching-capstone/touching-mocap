// 폰 연결 인사 (HELLO) — 결정 0012, #116. 폰 → 노트북 같은 UDP 포트(9870)로 주고받는다.
//
// 순서: 폰이 인사 → 노트북이 답장(승인/거절 + 세션 번호) → 시계 맞추기(ClockSync) → 관절 전송(Frame2D, Session 칸 = 받은 세션 번호)
// 연결 방법(IP 입력 · QR · 방 코드 · 같은 계정)이 달라도 마지막은 모두 이 인사 하나다.
//
// 패킷 (리틀 엔디언)
//   인사  폰 → 노트북  16바이트: [0]'H'(0x48) [1]Version [2]Kind=0 [3]Cam(희망 번호 1~3)
//                               [4..7] Room uint (방 번호 6자리, 없으면 0) [8..11] Code uint (확인 번호) [12..15] Nonce uint (폰이 고른 난수)
//   답장  노트북 → 폰  12바이트: [0]'H' [1]Version [2]Kind=1 [3]Cam(확정된 번호)
//                               [4] Result (HelloResult) [5] 0 [6..7] Session ushort [8..11] Nonce (인사의 것 그대로)
// 폰 규칙
//   - 답장이 올 때까지 0.5초마다 같은 Nonce로 다시 보낸다. 3초 동안 답이 없으면 "노트북을 찾지 못함"
//   - Nonce가 다른 답장은 버린다 (예전 인사의 늦은 답장)
//   - 전송 중에 Result = SessionEnded 답장(Nonce 0)이 오면 노트북이 다시 켜진 것 → 같은 값으로 인사를 다시 보낸다
namespace Touching.Core
{
    public enum HelloResult : byte
    {
        /// <summary>승인. 답장의 Session을 Frame2D에 넣어 보낸다</summary>
        Ok = 0,
        /// <summary>확인 번호가 다름</summary>
        WrongCode = 1,
        /// <summary>그 카메라 번호를 다른 폰이 쓰는 중</summary>
        CamInUse = 2,
        /// <summary>방 번호가 다름 (방 코드 단계, #120)</summary>
        WrongRoom = 3,
        /// <summary>카메라 번호가 범위 밖</summary>
        BadCam = 4,
        /// <summary>인사를 안 했거나 노트북이 다시 켜짐 → 인사를 다시 보낸다</summary>
        SessionEnded = 5,
        /// <summary>폰 앱과 노트북 앱의 인사 형식 판이 다름</summary>
        VersionMismatch = 6,
    }

    public static class Hello
    {
        public const byte Magic = 0x48;
        public const byte Version = 1;
        public const int HelloSize = 16, AckSize = 12;
        const byte KindHello = 0, KindAck = 1;

        /// <summary>폰이 답장을 기다리다 다시 보내는 간격 · 포기하는 시간 (초)</summary>
        public const double RetrySec = 0.5, GiveUpSec = 3.0;

        // ---- 폰 쪽 ----

        public static void WriteHello(byte[] b, byte cam, uint room, uint code, uint nonce)
        {
            if (b.Length < HelloSize) throw new System.ArgumentException("버퍼가 작습니다");
            b[0] = Magic; b[1] = Version; b[2] = KindHello; b[3] = cam;
            Bin.PutU32(b, 4, room);
            Bin.PutU32(b, 8, code);
            Bin.PutU32(b, 12, nonce);
        }

        /// <summary>답장이면 true. Nonce가 내가 보낸 것과 같은지는 부르는 쪽이 확인한다</summary>
        public static bool TryReadAck(byte[] b, int length, out byte cam, out HelloResult result, out ushort session, out uint nonce)
        {
            cam = 0; result = HelloResult.Ok; session = 0; nonce = 0;
            if (b == null || length < AckSize || b[0] != Magic || b[2] != KindAck) return false;
            cam = b[3];
            result = (HelloResult)b[4];
            session = Bin.GetU16(b, 6);
            nonce = Bin.GetU32(b, 8);
            return true;
        }

        /// <summary>폰 화면에 보여 줄 문구 (폰 앱과 가짜 폰이 같은 말을 쓰게 여기에 둔다)</summary>
        public static string Message(HelloResult r)
        {
            switch (r)
            {
                case HelloResult.Ok: return "연결됐어요";
                case HelloResult.WrongCode: return "확인 번호가 달라요. 노트북 화면의 번호를 다시 확인해 주세요";
                case HelloResult.CamInUse: return "이 카메라 번호는 다른 폰이 쓰고 있어요. 다른 번호를 골라 주세요";
                case HelloResult.WrongRoom: return "방 번호가 달라요";
                case HelloResult.BadCam: return "카메라 번호는 1, 2, 3 중에서 골라 주세요";
                case HelloResult.SessionEnded: return "노트북과 다시 연결하는 중이에요";
                case HelloResult.VersionMismatch: return "폰 앱과 노트북 앱의 버전이 달라요. 둘 다 최신으로 맞춰 주세요";
                default: return "연결하지 못했어요 (" + (int)r + ")";
            }
        }

        /// <summary>화면에 입력한 확인 번호("0042") → 패킷에 넣을 수. 숫자 1~9자리가 아니면 false</summary>
        public static bool TryParseCode(string text, out uint code)
        {
            code = 0;
            if (text == null) return false;
            text = text.Trim();
            if (text.Length == 0 || text.Length > 9) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch < '0' || ch > '9') return false;
                code = code * 10 + (uint)(ch - '0');
            }
            return true;
        }

        // ---- 노트북 쪽 ----

        /// <summary>인사 패킷인가 (판은 보지 않는다 → 판이 다르면 VersionMismatch로 답할 수 있게)</summary>
        public static bool IsHello(byte[] b, int length) =>
            b != null && length >= 4 && b[0] == Magic && b[2] == KindHello;

        /// <summary>판이 같고 길이가 맞으면 true</summary>
        public static bool TryReadHello(byte[] b, int length, out byte cam, out uint room, out uint code, out uint nonce)
        {
            cam = 0; room = 0; code = 0; nonce = 0;
            if (!IsHello(b, length) || b[1] != Version || length < HelloSize) return false;
            cam = b[3];
            room = Bin.GetU32(b, 4);
            code = Bin.GetU32(b, 8);
            nonce = Bin.GetU32(b, 12);
            return true;
        }

        public static void WriteAck(byte[] b, byte cam, HelloResult result, ushort session, uint nonce)
        {
            if (b.Length < AckSize) throw new System.ArgumentException("버퍼가 작습니다");
            b[0] = Magic; b[1] = Version; b[2] = KindAck; b[3] = cam;
            b[4] = (byte)result; b[5] = 0;
            Bin.PutU16(b, 6, session);
            Bin.PutU32(b, 8, nonce);
        }
    }
}
