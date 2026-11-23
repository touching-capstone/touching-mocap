// 폰 수신기를 켜고 상태를 화면에 보여 주는 컴포넌트 (#32)
//
// 사용법
//   1) 빈 오브젝트에 이 컴포넌트 추가 → Play
//   2) 화면 왼쪽 위에 나오는 "이 노트북 주소"를 폰 앱에 입력 → 폰에서 보내기 시작
//   3) 카메라별로 fps · 빠짐 · 시계 오차 · 왕복 · 지연이 나오면 정상
// 폰 없이 시험: python3 tools/fake_phone.py (같은 컴퓨터에서 가짜 폰 실행)
// 받기와 Pong 응답은 별도 스레드라 Unity 창이 뒤에 있어도 시계 맞추기는 계속된다.
//
// 녹화 (#117): 화면의 "● 녹화 시작" → "■ 녹화 끝". 파일은 저장소의 data/recordings/ (git 제외)에 .tmr + .json으로 남는다
// 다시 틀기:   Inspector의 Replay File에 .tmr 경로를 넣고 Play → 폰 없이 그 녹화가 들어온다 (끝나면 처음부터)
using System.IO;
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

        [Header("폰 연결 (#116)")]
        [Tooltip("비우면 인사 없이 다 받는다 (지금까지처럼). 숫자를 넣으면 이 확인 번호로 인사(HELLO)한 폰만 받는다. 연결 화면(C)은 SetConfirmCode로 넣는다")]
        public string confirmCode = "";

        [Header("녹화 (#117)")]
        [Tooltip("녹화 파일 이름에 붙일 말 (예: 댄스1, 슈트_T자). 화면에서도 고칠 수 있다")]
        public string recordLabel = "";
        [Tooltip("저장 폴더. 비우면 저장소의 data/recordings (git 제외). 빌드한 앱에서는 앱 데이터 폴더")]
        public string recordFolder = "";

        [Header("다시 틀기 (#117)")]
        [Tooltip("녹화 파일(.tmr) 경로를 넣으면 포트를 여는 대신 이 파일을 튼다. 저장소 맨 위 기준 경로도 된다 (예: data/recordings/rec_....tmr)")]
        public string replayFile = "";
        public bool replayLoop = true;
        [Range(0.1f, 4f)] public float replaySpeed = 1f;

        [Header("상태 (보기용)")]
        public string status = "대기";
        [TextArea(4, 10)] public string detail = "";

        /// <summary>다른 엔진 코드가 프레임을 꺼내 갈 때 쓴다 (TryTake)</summary>
        public PhoneReceiver Receiver { get; private set; }

        readonly StringBuilder sb = new StringBuilder(512);
        string myAddresses = "";
        float nextRefresh;
        PhoneCamStatus s;
        GUIStyle style, buttonStyle, fieldStyle;
        int take;
        string lastSaved = "";

        void OnEnable()
        {
            Receiver = new PhoneReceiver { Session = (ushort)Mathf.Clamp(session, 0, 65535) };
            if (!Receiver.SetConfirmCode(confirmCode)) Debug.LogWarning("[PhoneReceiverView] 확인 번호는 숫자만 됩니다: " + confirmCode);
            if (!string.IsNullOrWhiteSpace(replayFile)) Receiver.StartReplay(ResolvePath(replayFile.Trim()), replayLoop, replaySpeed);
            else Receiver.Start(port);
            myAddresses = LocalAddresses();
            nextRefresh = 0;
        }

        /// <summary>
        /// 확인 번호를 정한다 (연결 화면이 부른다). 이때부터 이 번호로 인사(HELLO)한 폰만 받는다.
        /// null·빈 문자열이면 인사 없이 받는다. 숫자가 아니면 false (바꾸지 않음)
        /// </summary>
        public bool SetConfirmCode(string code)
        {
            if (Receiver != null && !Receiver.SetConfirmCode(code)) return false;
            if (Receiver == null && !string.IsNullOrWhiteSpace(code) && !Hello.TryParseCode(code, out _)) return false;
            confirmCode = code ?? "";
            return true;
        }

        void OnDisable()
        {
            if (Receiver != null)
            {
                if (Receiver.Recording) StopRecording();   // Play를 그냥 꺼도 녹화는 닫아서 남긴다
                Receiver.Dispose();
            }
            Receiver = null;
        }

        // ---- 다시 틀기 (Play 중에 켜고 끄기) ----

        /// <summary>
        /// 폰 대신 녹화(.tmr)를 튼다 (폰 받기는 멈춘다). file이 비면 녹화 폴더에서 고른다: 이름에 dance가 있고 fast가 없는 것 먼저, 같으면 가장 최근 것.
        /// 파일이 없거나 못 읽으면 false
        /// </summary>
        public bool StartReplay(string file = null)
        {
            if (Receiver == null) return false;
            string path = PickRecording(file);
            if (path.Length == 0) return false;
            if (Receiver.Recording) StopRecording();
            return Receiver.StartReplay(path, replayLoop, replaySpeed);
        }

        /// <summary>다시 틀기를 끝내고 폰을 다시 받는다 (폰은 스스로 다시 인사한다)</summary>
        public bool StopReplay()
        {
            if (Receiver == null || !Receiver.Replaying) return false;
            return Receiver.Start(port);
        }

        /// <summary>다시 틀 녹화 파일 고르기. file이 있으면 그 파일(저장소 맨 위 기준 경로도 됨), 없으면 녹화 폴더에서. 못 찾으면 빈 문자열</summary>
        public string PickRecording(string file = null)
        {
            if (!string.IsNullOrWhiteSpace(file))
            {
                string p = ResolvePath(file.Trim());
                return File.Exists(p) ? p : "";
            }
            string dir = RecordFolder();
            if (!Directory.Exists(dir)) return "";
            string best = "";
            int bestRank = -1;
            foreach (var f in Directory.GetFiles(dir, "*.tmr"))
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                if (n.Contains("fake") || n.Contains("보정")) continue;
                int rank = n.Contains("dance") ? (n.Contains("fast") ? 1 : 2) : 0;
                // 같은 등급이면 이름(= 찍은 시각)이 늦은 것
                if (rank > bestRank || (rank == bestRank && string.CompareOrdinal(f, best) > 0)) { bestRank = rank; best = f; }
            }
            return best;
        }

        // ---- 녹화 ----

        /// <summary>저장 폴더 (없으면 녹화를 시작할 때 만든다)</summary>
        public string RecordFolder()
        {
            if (!string.IsNullOrWhiteSpace(recordFolder)) return ResolvePath(recordFolder.Trim());
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/recordings"));   // 저장소 맨 위 data/ (git 제외)
#else
            return Path.Combine(Application.persistentDataPath, "recordings");
#endif
        }

        /// <summary>저장소 맨 위 기준 경로도 받는다 (에디터에서)</summary>
        static string ResolvePath(string p)
        {
            if (Path.IsPathRooted(p)) return p;
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../..", p));
#else
            return Path.GetFullPath(p);
#endif
        }

        /// <summary>녹화를 시작한다. 파일 이름: rec_날짜_시각_번호_이름.tmr</summary>
        [ContextMenu("녹화 시작")]
        public bool StartRecording()
        {
            if (Receiver == null || Receiver.Recording || Receiver.Replaying) return false;
            take++;
            sb.Length = 0;
            sb.Append("rec_").Append(System.DateTime.Now.ToString("yyyyMMdd_HHmmss")).Append('_').Append(take.ToString("00"));
            string label = SafeLabel(recordLabel);
            if (label.Length > 0) sb.Append('_').Append(label);
            sb.Append(PhoneRecordingFormat.Extension);
            string path = Path.Combine(RecordFolder(), sb.ToString());
            if (!Receiver.StartRecording(path, recordLabel)) { take--; lastSaved = "녹화 시작 실패: " + Receiver.Status; return false; }
            lastSaved = "";
            nextRefresh = 0;
            return true;
        }

        /// <summary>녹화를 끝내고 저장한다</summary>
        [ContextMenu("녹화 끝")]
        public PhoneRecordingSummary StopRecording()
        {
            if (Receiver == null) return null;
            var sum = Receiver.StopRecording();
            if (sum == null) return null;
            sb.Length = 0;
            sb.Append(sum.Error.Length > 0 ? "저장 문제: " + sum.Error + " · " : "저장됨: ");
            sb.Append(Path.GetFileName(sum.Path)).Append(" · ").Append(sum.Seconds.ToString("F1")).Append("초");
            for (int cam = 0; cam < sum.Frames.Length; cam++)
                if (sum.Frames[cam] > 0)
                    sb.Append(" · 카메라 ").Append(cam).Append(": ").Append(sum.Frames[cam]).Append("장 (빠짐 ").Append(sum.Lost[cam]).Append(')');
            lastSaved = sb.ToString();
            Debug.Log("[폰 수신] " + lastSaved + "\n" + sum.Path);
            nextRefresh = 0;
            return sum;
        }

        /// <summary>파일 이름에 못 쓰는 글자와 빈칸을 _로 바꾼다</summary>
        static string SafeLabel(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return "";
            var chars = label.Trim().ToCharArray();
            var bad = Path.GetInvalidFileNameChars();
            for (int i = 0; i < chars.Length; i++)
                if (char.IsWhiteSpace(chars[i]) || System.Array.IndexOf(bad, chars[i]) >= 0 || chars[i] == '.') chars[i] = '_';
            return new string(chars);
        }

        void Update()
        {
            if (Receiver == null || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.25f;   // 글씨는 1초에 4번만 다시 만든다
            status = Receiver.Status;

            sb.Length = 0;
            sb.Append("폰 수신 · ").Append(status).Append('\n');
            if (Receiver.Replaying)
                sb.Append("다시 트는 중: ").Append(Path.GetFileName(Receiver.ReplayPath)).Append(" · ")
                  .Append(Receiver.ReplaySeconds.ToString("F1")).Append("초 · 반복 ").Append(Receiver.ReplayLoops).Append("번 (폰이 아니라 녹화 파일)\n");
            else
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
            if (Receiver.HelloRequired) sb.Append("확인 번호로 인사한 폰만 받는 중\n");
            if (Receiver.HelloRejected > 0) sb.Append("거절한 인사 ").Append(Receiver.HelloRejected).Append("번 (확인 번호 틀림 · 번호 겹침)\n");
            if (Receiver.NotHello > 0) sb.Append("인사 안 한 폰의 패킷 ").Append(Receiver.NotHello).Append("개 버림\n");
            if (Receiver.Recording)
            {
                sb.Append("● 녹화 중 ").Append(Receiver.RecordingSeconds.ToString("F1")).Append("초");
                for (int cam = 0; cam < PhoneReceiver.MaxCams; cam++)
                {
                    int n = Receiver.RecordedFrames(cam);
                    if (n > 0) sb.Append(" · 카메라 ").Append(cam).Append(": ").Append(n).Append("장");
                }
                sb.Append('\n');
            }
            else if (lastSaved.Length > 0) sb.Append(lastSaved).Append('\n');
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
            if (Receiver != null && !Receiver.Replaying) DrawRecordBar(box);
        }

        /// <summary>상태 글씨 바로 아래(아래쪽에 붙였으면 바로 위)에 녹화 버튼과 이름 칸을 그린다</summary>
        void DrawRecordBar(Rect box)
        {
            if (buttonStyle == null)
            {
                buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 16, fontStyle = FontStyle.Bold };
                fieldStyle = new GUIStyle(GUI.skin.textField) { fontSize = 16, alignment = TextAnchor.MiddleLeft };
            }
            const float h = 36f;
            float y = anchorBottom ? box.y - h - 6f : box.yMax + 6f;
            bool rec = Receiver.Recording;
            GUI.color = rec ? new Color(1f, 0.45f, 0.45f) : Color.white;
            if (GUI.Button(new Rect(box.x, y, 150, h), rec ? "■ 녹화 끝" : "● 녹화 시작", buttonStyle))
            {
                if (rec) StopRecording(); else StartRecording();
            }
            GUI.color = Color.white;
            if (!rec)
            {
                GUI.Label(new Rect(box.x + 160, y, 50, h), "이름", style);
                recordLabel = GUI.TextField(new Rect(box.x + 205, y, 220, h), recordLabel ?? "", 40, fieldStyle);
            }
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
