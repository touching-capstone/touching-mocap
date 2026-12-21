// #29 LiveKit 연결 테스트 (개발용). Sandbox_C 에 빈 GameObject 를 만들고 이 컴포넌트를 붙여 쓴다.
//
// 하는 일
//   1. 서버 주소 + 토큰으로 방에 입장
//   2. (켜면) 내 웹캠 · 마이크를 방에 올림
//   3. 상대의 영상은 화면에 그리고, 음성은 스피커로 재생
//   4. "데이터 보내기" 버튼 → 상대 Console 에 글자가 찍히는지 (W2 관절 전송의 기초)
//
// 토큰은 server/dev/make_dev_token.py 로 만든다. 키·시크릿은 이 코드에 넣지 않는다.
// 화면은 IMGUI(OnGUI)로 간단히 그린다 — 실제 앱 화면은 W3에 D 와이어프레임대로 새로 만든다.

using System.Collections;
using System.Collections.Generic;
using System.Text;
using LiveKit;
using LiveKit.Proto;
using Touching.Core;
using Touching.Remote;
using UnityEngine;
using RoomOptions = LiveKit.RoomOptions;

namespace Touching.App.Dev
{
    public class LiveKitConnectionTest : MonoBehaviour
    {
        [Header("연결")]
        [SerializeField] string serverUrl = "ws://127.0.0.1:7880";
        [SerializeField, TextArea(2, 6)] string token = "";
        [SerializeField] bool connectOnStart = false;

        [Header("내 장치")]
        [SerializeField] bool publishCamera = true;
        [SerializeField] bool publishMicrophone = true;
        [SerializeField] int cameraWidth = 640;
        [SerializeField] int cameraHeight = 480;
        [SerializeField] int cameraFps = 30;

        [Header("관절 (#33)")]
        [Tooltip("내 자세를 보여 주는 캐릭터. 이 캐릭터가 지금 하는 자세를 상대에게 보낸다 (지금은 FakePoseSource가 움직임, W4에 엔진 출력으로 바뀜)")]
        [SerializeField] RemoteAvatar myAvatar;
        [Tooltip("상대가 보낸 관절로 움직이는 캐릭터")]
        [SerializeField] RemoteAvatar peerAvatar;
        [SerializeField] bool sendPose = true;

        const string PoseTopic = "pose";

        Room _room;
        bool _connected; // _room 은 연결 시도 중에도 null 이 아니다. 연결이 끝나야 LocalParticipant 를 쓸 수 있다.
        string _status = "연결 전";
        readonly List<string> _log = new();

        // 내 쪽
        WebCamTexture _webCam;
        WebCameraSource _camSource;
        LocalVideoTrack _camTrack;
        MicrophoneSource _micSource;
        LocalAudioTrack _micTrack;
        GameObject _micObject;

        // 상대 쪽 (트랙 Sid → 스트림)
        readonly Dictionary<string, VideoStream> _remoteVideo = new();
        readonly Dictionary<string, Texture> _remoteTextures = new();
        readonly Dictionary<string, string> _remoteVideoOwner = new();
        readonly Dictionary<string, AudioStream> _remoteAudio = new();
        readonly Dictionary<string, GameObject> _remoteAudioObjects = new();

        // 관절 보내기 · 받기 (매 프레임 할당하지 않도록 버퍼를 재사용)
        readonly PoseFrame _sendFrame = new PoseFrame();
        readonly byte[] _poseBuf = new byte[PoseCodec.Size];
        ushort _poseSeq;
        int _lastSrcSeq = -1;
        int _poseSent, _poseRecv, _poseBad;
        bool _lost; // 서버와 끊김 → 보내지 않는다 ("나가기" 버튼은 남겨 둔다)

        void Awake()
        {
            // 창이 포커스를 잃어도 멈추지 않게 (기본값은 멈춤 → 상대 영상이 클릭할 때만 갱신됨).
            // 팀 공용 PlayerSettings 대신 여기서만 켠다. 실제 앱(Desktop)은 W3에 팀과 정해 PlayerSettings 로.
            Application.runInBackground = true;

            // 앱 서버에서 토큰 받기 패널 (#34). 씬을 고치지 않고 자동으로 붙인다
            if (GetComponent<AppServerTokenPanel>() == null) gameObject.AddComponent<AppServerTokenPanel>();
        }

        void Start()
        {
            if (connectOnStart && !string.IsNullOrWhiteSpace(token))
                StartCoroutine(Connect());
        }

        // ── 연결 ────────────────────────────────────────────

        IEnumerator Connect()
        {
            if (_room != null) yield break;
            _status = "연결 중…";

            _room = new Room();
            _room.ParticipantConnected += p => Log($"입장: {p.Identity}");
            _room.ParticipantDisconnected += p => Log($"퇴장: {p.Identity}");
            _room.TrackSubscribed += OnTrackSubscribed;
            _room.TrackUnsubscribed += OnTrackUnsubscribed;
            _room.DataReceived += OnDataReceived;
            _room.Disconnected += _ => { _lost = true; _status = "연결 끊김"; Log("서버와 연결이 끊겼습니다"); };

            var connect = _room.Connect(serverUrl.Trim(), token.Trim(), new RoomOptions());
            yield return connect;

            if (connect.IsError)
            {
                _status = "연결 실패 — 서버가 켜져 있는지, 토큰이 맞는지 확인하세요";
                Log(_status);
                _room = null;
                yield break;
            }

            _connected = true;
            _status = $"연결됨 · 방 '{_room.Name}' · 나 '{_room.LocalParticipant.Identity}'";
            Log(_status);
            foreach (var p in _room.RemoteParticipants.Values) Log($"이미 있는 참가자: {p.Identity}");

            // Mac·iOS 는 권한을 요청해야 허락 창이 뜨고, 허락 전에는 웹캠·마이크가 올라가지 않는다.
            // 권한이 없으면 해당 장치만 건너뛰고 방에는 남는다 (받기·데이터는 계속 된다).
            if (publishCamera)
            {
                yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
                if (Application.HasUserAuthorization(UserAuthorization.WebCam)) yield return PublishCamera();
                else Log("카메라 권한이 없어 웹캠을 올리지 않습니다 — 시스템 설정에서 허용하세요");
            }
            if (publishMicrophone)
            {
                yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
                if (Application.HasUserAuthorization(UserAuthorization.Microphone)) yield return PublishMicrophone();
                else Log("마이크 권한이 없어 마이크를 올리지 않습니다 — 시스템 설정에서 허용하세요");
            }
        }

        void Disconnect()
        {
            CleanUp();
            _status = "연결 전";
            Log("나가기");
        }

        /// <summary>방에 들어갔거나 들어가는 중인가</summary>
        public bool IsInRoom => _room != null;

        /// <summary>앱 서버가 준 LiveKit 주소와 토큰을 입력 칸에 채운다 (#34)</summary>
        public void SetConnection(string url, string newToken)
        {
            serverUrl = url;
            token = newToken;
            Log($"앱 서버에서 토큰 받음 → {url}");
        }

        // ── 내 웹캠 · 마이크 올리기 ──────────────────────────

        IEnumerator PublishCamera()
        {
            // 동작 인식용 웹캠(Kiyo X)은 쓰지 않는다 (#218)
            var device = Touching.App.Lesson.LessonLiveKit.PickCallCamera(null);
            if (device == null) { Log("쓸 웹캠이 없습니다 (동작 인식용 웹캠은 빼고 찾음)"); yield break; }
            _webCam = new WebCamTexture(device, cameraWidth, cameraHeight, cameraFps);
            _webCam.Play();

            // 웹캠이 실제로 켜질 때까지 최대 3초 기다림 (다른 프로그램이 쓰고 있으면 안 켜짐)
            float t = 0f;
            while (_webCam.width <= 16 && t < 3f) { t += Time.deltaTime; yield return null; }
            if (_webCam.width <= 16)
            {
                Log($"웹캠 '{device}'을 켤 수 없습니다 (다른 프로그램이 쓰는 중일 수 있음) — 영상 없이 계속");
                _webCam.Stop(); _webCam = null;
                yield break;
            }

            _camSource = new WebCameraSource(_webCam);
            _camTrack = LocalVideoTrack.CreateVideoTrack("camera", _camSource, _room);
            var options = new TrackPublishOptions
            {
                VideoCodec = VideoCodec.Vp8,
                VideoEncoding = new VideoEncoding { MaxBitrate = 512_000, MaxFramerate = cameraFps },
                Simulcast = false,
                Source = TrackSource.SourceCamera,
            };
            var publish = _room.LocalParticipant.PublishTrack(_camTrack, options);
            yield return publish;
            if (publish.IsError) { Log("웹캠 올리기 실패"); yield break; }

            _camSource.Start();
            StartCoroutine(_camSource.Update());
            Log($"내 웹캠 올림: {device} {_webCam.width}x{_webCam.height}");
        }

        IEnumerator PublishMicrophone()
        {
            if (Microphone.devices.Length == 0) { Log("마이크가 없습니다"); yield break; }

            var device = Microphone.devices[0];
            _micObject = new GameObject($"내 마이크: {device}");
            _micObject.transform.SetParent(transform);

            var processing = new AudioProcessingOptions { EchoCancellation = true, NoiseSuppression = true, AutoGainControl = true };
            _micSource = new MicrophoneSource(device, _micObject, processing);
            _micTrack = LocalAudioTrack.CreateAudioTrack("microphone", _micSource, _room);
            var options = new TrackPublishOptions
            {
                AudioEncoding = new AudioEncoding { MaxBitrate = 64_000 },
                Source = TrackSource.SourceMicrophone,
            };
            var publish = _room.LocalParticipant.PublishTrack(_micTrack, options);
            yield return publish;
            if (publish.IsError) { Log("마이크 올리기 실패"); yield break; }

            _micSource.Start();
            Log($"내 마이크 올림: {device}");
        }

        // ── 상대 영상 · 음성 받기 ────────────────────────────

        void OnTrackSubscribed(IRemoteTrack track, RemoteTrackPublication publication, RemoteParticipant participant)
        {
            switch (track)
            {
                case RemoteVideoTrack video:
                {
                    var sid = video.Sid;
                    var stream = new VideoStream(video);
                    stream.TextureReceived += tex => _remoteTextures[sid] = tex;
                    _remoteVideo[sid] = stream;
                    _remoteVideoOwner[sid] = participant.Identity;
                    stream.Start();
                    StartCoroutine(stream.Update());
                    Log($"{participant.Identity}의 영상 받는 중");
                    break;
                }
                case RemoteAudioTrack audio:
                {
                    var obj = new GameObject($"상대 음성: {participant.Identity}");
                    obj.transform.SetParent(transform);
                    var source = obj.AddComponent<AudioSource>();
                    _remoteAudio[audio.Sid] = new AudioStream(audio, source);
                    _remoteAudioObjects[audio.Sid] = obj;
                    Log($"{participant.Identity}의 음성 받는 중");
                    break;
                }
            }
        }

        void OnTrackUnsubscribed(IRemoteTrack track, RemoteTrackPublication publication, RemoteParticipant participant)
        {
            var sid = publication.Sid;
            if (_remoteVideo.TryGetValue(sid, out var v)) { v.Stop(); v.Dispose(); _remoteVideo.Remove(sid); }
            _remoteTextures.Remove(sid);
            _remoteVideoOwner.Remove(sid);
            if (_remoteAudio.TryGetValue(sid, out var a)) { a.Dispose(); _remoteAudio.Remove(sid); }
            if (_remoteAudioObjects.TryGetValue(sid, out var o)) { Destroy(o); _remoteAudioObjects.Remove(sid); }
        }

        // ── 데이터 (W2에 PoseCodec 222바이트로 바뀔 자리) ─────

        void SendTestData()
        {
            if (!_connected) return;
            var msg =$"안녕! from {_room.LocalParticipant.Identity} @ {System.DateTime.Now:HH:mm:ss}";
            // reliable: false = 손실 허용 (늦은 프레임은 버림, docs/decisions/0002)
            _room.LocalParticipant.PublishData(Encoding.UTF8.GetBytes(msg), reliable: false, topic: "test");
            Log($"보냄: {msg}");
        }

        // 내 캐릭터에 새 자세가 적용되면(LateUpdate = 모든 Update 뒤) 그 자세를 PoseCodec 222바이트로 보낸다.
        // 새 자세가 없으면 보내지 않는다 → 보내는 속도 = 자세가 만들어지는 속도 (지금 30fps).
        void LateUpdate()
        {
            if (!_connected || !sendPose || myAvatar == null) return;
            var cur = myAvatar.Current;
            if (_lost || myAvatar.Received == 0 || cur.Seq == _lastSrcSeq) return;
            if (cur.Xyz[1] == 0f) return;              // 아직 첫 자세가 적용되기 전 (골반 높이 0 = 빈 자세)
            _lastSrcSeq = cur.Seq;

            _sendFrame.CopyFrom(cur);
            _sendFrame.Seq = _poseSeq++;               // 받는 쪽은 이 번호로 늦게 온 프레임을 버린다
            _sendFrame.Time = Time.realtimeSinceStartupAsDouble;
            PoseCodec.Encode(_sendFrame, _poseBuf);
            // reliable: false = 손실 허용. 잃어버린 프레임은 다시 보내지 않는다 (docs/decisions/0002)
            _room.LocalParticipant.PublishData(_poseBuf, reliable: false, topic: PoseTopic);
            _poseSent++;
        }

        void OnDataReceived(byte[] data, Participant participant, DataPacketKind kind, string topic)
        {
            if (topic == PoseTopic)
            {
                // 초당 30번 오므로 기록에 남기지 않고 숫자만 센다
                if (peerAvatar != null && peerAvatar.TryPush(data, data.Length)) _poseRecv++;
                else _poseBad++;
                return;
            }
            var who = participant != null ? participant.Identity : "?";
            Log($"받음 ({who}, {data.Length}바이트): {Encoding.UTF8.GetString(data)}");
        }

        // ── 정리 ────────────────────────────────────────────

        void CleanUp()
        {
            StopAllCoroutines();

            if (_camSource != null) { _camSource.Stop(); _camSource.Dispose(); _camSource = null; }
            if (_webCam != null) { _webCam.Stop(); _webCam = null; }
            if (_micSource != null) { _micSource.Stop(); _micSource.Dispose(); _micSource = null; }
            if (_micObject != null) { Destroy(_micObject); _micObject = null; }
            _camTrack = null; _micTrack = null;

            foreach (var v in _remoteVideo.Values) { v.Stop(); v.Dispose(); }
            _remoteVideo.Clear(); _remoteTextures.Clear(); _remoteVideoOwner.Clear();
            foreach (var a in _remoteAudio.Values) a.Dispose();
            _remoteAudio.Clear();
            foreach (var o in _remoteAudioObjects.Values) if (o != null) Destroy(o);
            _remoteAudioObjects.Clear();

            _room?.Disconnect();
            _room = null;
            _connected = false;
            _lost = false;
            _lastSrcSeq = -1;
            _poseSent = _poseRecv = _poseBad = 0;
        }

        void OnDestroy() => CleanUp();

        void Log(string msg)
        {
            Debug.Log($"[LiveKit 테스트] {msg}");
            _log.Add($"{System.DateTime.Now:HH:mm:ss}  {msg}");
            if (_log.Count > 12) _log.RemoveAt(0);
        }

        // ── 화면 (IMGUI) ────────────────────────────────────

        void OnGUI()
        {
            GUI.skin.label.fontSize = 14;
            GUI.skin.button.fontSize = 14;
            GUI.skin.textField.fontSize = 13;

            GUILayout.BeginArea(new Rect(10, 10, 460, Screen.height - 20));
            GUILayout.BeginVertical(DevGui.Panel);   // 글씨 뒤 반투명 판 (글씨 양에 맞춰 늘어남)
            GUILayout.Label("<b>LiveKit 연결 테스트 (#29 · #33)</b>", new GUIStyle(GUI.skin.label) { richText = true, fontSize = 16 });
            GUILayout.Label($"상태: {_status}");

            if (_room == null)
            {
                GUILayout.Label("서버 주소");
                serverUrl = GUILayout.TextField(serverUrl);
                GUILayout.Label("토큰 (python server/dev/make_dev_token.py 로 만든 것)");
                token = GUILayout.TextArea(token, GUILayout.Height(60));
                publishCamera = GUILayout.Toggle(publishCamera, " 내 웹캠 올리기");
                publishMicrophone = GUILayout.Toggle(publishMicrophone, " 내 마이크 올리기");
                GUI.enabled = !string.IsNullOrWhiteSpace(token);
                if (GUILayout.Button("방에 들어가기", GUILayout.Height(32))) StartCoroutine(Connect());
                GUI.enabled = true;
            }
            else if (_connected)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("데이터 보내기", GUILayout.Height(32))) SendTestData();
                if (GUILayout.Button("나가기", GUILayout.Height(32))) Disconnect();
                GUILayout.EndHorizontal();
                sendPose = GUILayout.Toggle(sendPose, " 내 관절 보내기");
                GUILayout.Label($"관절: 보냄 {_poseSent} · 받음 {_poseRecv} · 못 읽음 {_poseBad}");
                if (peerAvatar != null)
                    GUILayout.Label($"상대 캐릭터: {(peerAvatar.IsConnected ? "움직이는 중" : "관절이 안 옴")}");
            }

            GUILayout.Space(8);
            GUILayout.Label("기록");
            foreach (var line in _log) GUILayout.Label(line);
            GUILayout.EndVertical();
            GUILayout.EndArea();

            // 오른쪽: 내 웹캠(작게) + 상대 영상
            float x = 490, y = 10, w = 320, h = 240;
            if (_webCam != null && _webCam.isPlaying)
            {
                DevGui.Label(new Vector2(x, y - 2), "나");
                GUI.DrawTexture(new Rect(x, y + 20, w * 0.5f, h * 0.5f), _webCam, ScaleMode.ScaleToFit);
                y += h * 0.5f + 30;
            }
            foreach (var kv in _remoteTextures)
            {
                if (kv.Value == null) continue;
                DevGui.Label(new Vector2(x, y - 2), _remoteVideoOwner.TryGetValue(kv.Key, out var who) ? who : "상대");
                GUI.DrawTexture(new Rect(x, y + 20, w, h), kv.Value, ScaleMode.ScaleToFit);
                y += h + 30;
            }
        }
    }
}
