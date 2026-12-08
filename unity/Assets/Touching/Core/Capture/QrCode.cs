// QR 만들기 (#172, #119) — 노트북 화면에 띄우면 폰이 읽어 노트북 주소와 확인 번호를 알아낸다.
//
// QR에 담는 글자 (shared/schema 1-2): touching://<노트북 IP>:9870?k=<확인 번호>
//   - QR은 하나. 카메라 번호는 폰에서 고른다. c=<번호>를 붙이면 폰이 그 번호를 쓴다
//   - 주소와 확인 번호를 알아낸 뒤에는 다른 연결 방법과 똑같이 인사(Hello, 결정 0012)를 한다
//
// QR 그림은 직접 만든다 (바깥 라이브러리 없음, 순수 C#).
//   - 글자를 바이트 그대로 담는 방식, 오류 복구 L(7%), 크기 1~5판(21~37칸) → 최대 106바이트. 위 글자는 40바이트 안쪽이라 3판(29칸)이면 된다
//   - 화면에 띄워 가까이서 읽는 용도라 복구 수준은 낮아도 된다 (인쇄해서 구겨질 일이 없다)
using System;
using System.Text;

namespace Touching.Core
{
    /// <summary>노트북 QR에 담는 글자</summary>
    public static class LaptopQr
    {
        public const string Scheme = "touching://";
        public const int Port = 9870;

        /// <summary>QR 글자를 만든다. code = 확인 번호(없으면 빈 글자), cam = 카메라 번호 1~3 (0이면 안 넣는다 = 폰에서 고름)</summary>
        public static string Text(string laptopIp, string code, int cam = 0)
        {
            var sb = new StringBuilder(48);
            sb.Append(Scheme).Append(laptopIp).Append(':').Append(Port);
            char sep = '?';
            if (!string.IsNullOrEmpty(code)) { sb.Append(sep).Append("k=").Append(code); sep = '&'; }
            if (cam >= 1 && cam <= 3) sb.Append(sep).Append("c=").Append(cam);
            return sb.ToString();
        }
    }

    public static class QrCode
    {
        // 1~5판, 오류 복구 L: 데이터 바이트 수 · 오류 복구 바이트 수 (모두 한 덩어리)
        static readonly int[] DataBytes = { 0, 19, 34, 55, 80, 108 };
        static readonly int[] EccBytes = { 0, 7, 10, 15, 20, 26 };

        /// <summary>담을 수 있는 가장 긴 글자 (UTF-8 바이트)</summary>
        public const int MaxBytes = 106;

        /// <summary>글자 → QR 칸 [세로, 가로]. true = 검은 칸. 둘레 흰 여백(4칸)은 포함하지 않는다. 너무 길면 null</summary>
        public static bool[,] Encode(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            int ver = 0;
            for (int v = 1; v <= 5; v++)
                if (bytes.Length <= DataBytes[v] - 2) { ver = v; break; }
            if (ver == 0) return null;

            // 1) 데이터: 방식(0100) + 길이(8비트) + 바이트들 + 끝 표시 + 채움
            int nData = DataBytes[ver], nEcc = EccBytes[ver];
            var data = new byte[nData];
            int bit = 0;
            void Put(int value, int count)
            {
                for (int i = count - 1; i >= 0; i--, bit++)
                    if (((value >> i) & 1) != 0) data[bit >> 3] |= (byte)(0x80 >> (bit & 7));
            }
            Put(4, 4);
            Put(bytes.Length, 8);
            foreach (byte b in bytes) Put(b, 8);
            Put(0, Math.Min(4, nData * 8 - bit));
            bit = (bit + 7) & ~7;
            for (int pad = 0xEC; bit < nData * 8; pad ^= 0xEC ^ 0x11) Put(pad, 8);

            // 2) 오류 복구 바이트 (리드 솔로몬)
            var all = new byte[nData + nEcc];
            Array.Copy(data, all, nData);
            Array.Copy(ReedSolomon(data, nEcc), 0, all, nData, nEcc);

            // 3) 고정 무늬 그리기
            int size = 17 + 4 * ver;
            var m = new bool[size, size];
            var fixedCell = new bool[size, size];
            void Set(int x, int y, bool dark) { m[y, x] = dark; fixedCell[y, x] = true; }
            void Finder(int cx, int cy)
            {
                for (int dy = -4; dy <= 4; dy++)
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x < 0 || x >= size || y < 0 || y >= size) continue;
                        int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        Set(x, y, d != 2 && d != 4);
                    }
            }
            for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            Finder(3, 3); Finder(size - 4, 3); Finder(3, size - 4);
            if (ver >= 2)
            {
                int c = size - 7;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        Set(c + dx, c + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
            DrawFormat(m, fixedCell, size, 0);   // 자리만 먼저 잡는다

            // 4) 데이터 칸 채우기: 오른쪽 아래에서 두 줄씩 지그재그
            int k = 0, total = all.Length * 8;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool up = ((right + 1) & 2) == 0;
                        int y = up ? size - 1 - vert : vert;
                        if (fixedCell[y, x] || k >= total) continue;
                        m[y, x] = ((all[k >> 3] >> (7 - (k & 7))) & 1) != 0;
                        k++;
                    }
            }

            // 5) 가림 무늬 8가지 중 벌점이 가장 낮은 것을 고른다
            int best = 0, bestScore = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(m, fixedCell, size, mask);
                DrawFormat(m, fixedCell, size, mask);
                int score = Penalty(m, size);
                if (score < bestScore) { bestScore = score; best = mask; }
                ApplyMask(m, fixedCell, size, mask);   // 같은 무늬를 한 번 더 = 되돌리기
            }
            ApplyMask(m, fixedCell, size, best);
            DrawFormat(m, fixedCell, size, best);
            return m;
        }

        static void ApplyMask(bool[,] m, bool[,] fixedCell, int size, int mask)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (fixedCell[y, x]) continue;
                    bool flip;
                    switch (mask)
                    {
                        case 0: flip = (x + y) % 2 == 0; break;
                        case 1: flip = y % 2 == 0; break;
                        case 2: flip = x % 3 == 0; break;
                        case 3: flip = (x + y) % 3 == 0; break;
                        case 4: flip = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: flip = x * y % 2 + x * y % 3 == 0; break;
                        case 6: flip = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: flip = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (flip) m[y, x] = !m[y, x];
                }
        }

        // 형식 정보 15비트 (오류 복구 수준 L + 가림 무늬 번호)를 두 군데에 그린다
        static void DrawFormat(bool[,] m, bool[,] fixedCell, int size, int mask)
        {
            int d = (1 << 3) | mask;                 // L = 01
            int rem = d;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((d << 10) | rem) ^ 0x5412;
            void Set(int x, int y, int i) { m[y, x] = ((bits >> i) & 1) != 0; fixedCell[y, x] = true; }
            for (int i = 0; i <= 5; i++) Set(8, i, i);
            Set(8, 7, 6); Set(8, 8, 7); Set(7, 8, 8);
            for (int i = 9; i < 15; i++) Set(14 - i, 8, i);
            for (int i = 0; i < 8; i++) Set(size - 1 - i, 8, i);
            for (int i = 8; i < 15; i++) Set(8, size - 15 + i, i);
            m[size - 8, 8] = true; fixedCell[size - 8, 8] = true;   // 늘 검은 칸
        }

        static int Penalty(bool[,] m, int size)
        {
            int score = 0, dark = 0;
            for (int pass = 0; pass < 2; pass++)          // 0 = 가로줄, 1 = 세로줄
                for (int a = 0; a < size; a++)
                {
                    int run = 0; bool last = false; int window = 0;
                    for (int b = 0; b < size; b++)
                    {
                        bool c = pass == 0 ? m[a, b] : m[b, a];
                        if (b > 0 && c == last) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                        else run = 1;
                        last = c;
                        window = ((window << 1) | (c ? 1 : 0)) & 0x7FF;   // 눈 무늬처럼 보이는 줄 (1011101 + 흰 칸 4개)
                        if (b >= 10 && (window == 0x5D0 || window == 0x05D)) score += 40;
                    }
                }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (m[y, x]) dark++;
                    if (x < size - 1 && y < size - 1 && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;
                }
            int percent = dark * 100 / (size * size);
            score += Math.Abs(percent - 50) / 5 * 10;
            return score;
        }

        static byte[] ReedSolomon(byte[] data, int degree)
        {
            // 생성 다항식 (x - 2^0)(x - 2^1)...(x - 2^(degree-1))
            var gen = new byte[degree];
            gen[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    gen[j] = Mul(gen[j], root);
                    if (j + 1 < degree) gen[j] ^= gen[j + 1];
                }
                root = Mul(root, 2);
            }
            var res = new byte[degree];
            foreach (byte b in data)
            {
                byte factor = (byte)(b ^ res[0]);
                Array.Copy(res, 1, res, 0, degree - 1);
                res[degree - 1] = 0;
                for (int i = 0; i < degree; i++) res[i] ^= Mul(gen[i], factor);
            }
            return res;
        }

        static byte Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }
    }
}
