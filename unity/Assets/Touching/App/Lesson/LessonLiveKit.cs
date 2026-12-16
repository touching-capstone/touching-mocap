// 레슨 룸의 LiveKit 연결 (#41). Sandbox_C의 LiveKitConnectionTest(#29 · #33)에서 화면(IMGUI)을 빼고 옮긴 것.
//
// 하는 일
//   1. 서버 주소 + 입장권(토큰)으로 방에 들어간다
//   2. (켜면) 내 웹캠 · 마이크를 방에 올린다. 상대 영상은 RemoteVideo로 꺼내 화면이 그리고, 음성은 스피커로
//   3. 내 캐릭터(myAvatar)에 새 자세가 오면 PoseCodec 222바이트로 보내고(손실 허용), 받은 자세는 상대 캐릭터(peerAvatar)에 넣는다
//   4. 레슨 신호(멈춤 · 되감기 · 가리키기, 결정 0020): 토픽 "lesson", 확실히 도착하는 전송. SendLesson으로 보내고,
//      받은 것은 가장 새 것 하나만 남겨 두었다가 화면이 메인 스레드에서 TryTakeLesson으로 가져간다.
//      핀(강사가 잡아 올린 자세, 결정 0023)도 같은 토픽: 무대(stage)의 기록이 만든 것을 강사가 보내고, 받은 쪽은 무대에 넣는다
//   5. 채팅: 토픽 "chat", 확실히 도착하는 전송. 글자(UTF-8)만 보내고, 보낸 사람 이름은 LiveKit 참가자 이름(화면 이름)을 쓴다.
//      받은 글은 줄에 쌓아 두었다가 화면이 메인 스레드에서 TryTakeChat으로 하나씩 가져간다. 저장하지 않는다
// 화면(LessonRoomScreen)은 Join · Leave를 부르고 Status · 숫자 · 영상을 읽기만 한다.
// 입장권은 앱 서버가 만든다. LiveKit 키·시크릿은 이 앱에 넣지 않는다.

using System;
using System.Collections;
using System.Collections.Generic;
using LiveKit;
using LiveKit.Proto;
using Touching.Core;
using Touching.Remote;
using Touching.View;
using UnityEngine;
using UnityEngine.Rendering;
using Touching.Sources;
using RoomOptions = LiveKit.RoomOptions;

namespace Touching.App.Lesson
{
    public class LessonLiveKit : MonoBehaviour
    {
        [Header("관절")]
        [Tooltip("내 캐릭터. 이 캐릭터가 지금 하는 자세를 상대에게 보낸다 (3D 무대의 myAvatar)")]
        public RemoteAvatar myAvatar;
        [Tooltip("상대 캐릭터. 받은 자세를 여기에 넣는다 (3D 무대의 peerAvatar)")]
        public RemoteAvatar peerAvatar;
        public bool sendPose = true;
        [Tooltip("3D 무대. 넣으면 레슨 신호 · 핀을 주고받는다 (무대의 teacher가 켜져 있을 때만 보낸다)")]
        public LessonStage stage;

        [Header("내 장치")]
        public bool publishCamera = true;
        /// <summary>내 영상을 방에 올리지 않고 내 화면에만 보여 준다 (전시 모드: 가상 강사는 영상을 안 본다 → 그래픽카드에서 읽어 오는 일을 아예 안 한다, 12/17)</summary>
        [NonSerialized] public bool localVideoOnly;
        bool _localCam;
        [Tooltip("정면 영상이 없을 때 직접 열 웹캠 이름 (일부만 맞아도 됨). 비우면 동작 인식용 웹캠(Kiyo 등)을 뺀 첫 웹캠 (#218)")]
        public string cameraDevice = "";
        [Tooltip("두 노트북이 가까이 있으면 끈다 (하울링)")]
        public bool publishMicrophone = false;
        public int cameraWidth = 640;
        public int cameraHeight = 480;
        public int cameraFps = 30;

        const string PoseTopic = "pose";
        const string LessonTopic = "lesson";
        const string ChatTopic = "chat";
        const string InfoTopic = "info";   // 2바이트: [종류, 값]. 1 = 내 캐릭터 번호(성별) · 2 = 강사가 레슨을 끝냄
        public const byte InfoCharacter = 1, InfoEnded = 2;
        /// <summary>상대가 알려 준 캐릭터 번호 (아직 모르면 -1)</summary>
        public int PeerCharacter { get; private set; } = -1;
        /// <summary>상대(강사)가 레슨을 끝냈다고 알렸다</summary>
        public bool PeerEnded { get; private set; }

        /// <summary>작은 알림을 상대에게 보낸다 (확실히 도착하는 전송)</summary>
        public bool SendInfo(byte kind, byte value)
        {
            if (!_connected || _lost) return false;
            _room.LocalParticipant.PublishData(new[] { kind, value }, reliable: true, topic: InfoTopic);
            return true;
        }
        /// <summary>채팅 한 줄 최대 글자 수</summary>
        public const int ChatMaxChars = 200;

        public string Status { get; private set; } = "연결 전";
        /// <summary>방에 들어갔거나 들어가는 중</summary>
        public bool IsInRoom => _room != null;
        /// <summary>방에 들어감 (보내기·받기 가능)</summary>
        public bool IsConnected => _connected && !_lost;
        public int PoseSent { get; private set; }
        public int PoseRecv { get; private set; }
        public int PoseBad { get; private set; }
        public int LessonSent { get; private set; }
        public int LessonRecv { get; private set; }
        /// <summary>내 화면 이름 (방에 들어간 뒤)</summary>
        public string MyName => _connected ? (string.IsNullOrEmpty(_room.LocalParticipant.Name) ? _room.LocalParticipant.Identity : _room.LocalParticipant.Name) : "";
        public string RoomName => _connected ? _room.Name : "";
        public int PeerCount => _connected ? _room.RemoteParticipants.Count : 0;
        /// <summary>상대 이름 (먼저 들어온 한 명)</summary>
        public string PeerName
        {
            get
            {
                if (!_connected) return "";
                foreach (var p in _room.RemoteParticipants.Values) return string.IsNullOrEmpty(p.Name) ? p.Identity : p.Name;
                return "";
            }
        }
        /// <summary>내 웹캠 (안 켜졌으면 null)</summary>
        public Texture LocalVideo => (_frontSource != null || _localCam) && FrontVideo.Instance != null && FrontVideo.Instance.Texture != null ? FrontVideo.Instance.Texture
                                   : _webCam != null && _webCam.isPlaying ? _webCam : null;
        /// <summary>상대 영상 (아직 없으면 null)</summary>
        public Texture RemoteVideo
        {
            get { foreach (var t in _remoteTextures.Values) if (t != null) return t; return null; }
        }

        // ───── 방 안에서 마이크 · 영상 켜고 끄기 (12/4 레슨 룸 단추). 끄고 들어왔어도 방 안에서 켜면 그때 올린다 ─────
        /// <summary>마이크를 방에 올렸나 (들어올 때 켜져 있었나)</summary>
        public bool HasMic => _micTrack != null;
        public bool HasCam => _camTrack != null || _localCam;
        /// <summary>내 마이크 · 영상이 지금 상대에게 가는 중인가</summary>
        public bool MicOn => _micTrack != null && !_micMuted;
        public bool CamOn => HasCam && !_camMuted;
        bool _micMuted, _camMuted, _camPublishing, _micPublishing;

        /// <summary>영상 올리기는 한 번에 하나만: 방에 들어올 때와 카메라 단추가 겹쳐도 두 번 올리지 않는다</summary>
        IEnumerator PublishCameraOnce()
        {
            if (_camPublishing || _camTrack != null) yield break;
            if (localVideoOnly) { FrontVideo.Ensure(); _localCam = true; _camMuted = false; yield break; }
            _camPublishing = true;
            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            if (Application.HasUserAuthorization(UserAuthorization.WebCam)) yield return PublishCamera();
            _camPublishing = false;
        }

        IEnumerator PublishMicrophoneOnce()
        {
            if (_micPublishing || _micTrack != null) yield break;
            _micPublishing = true;
            yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
            if (Application.HasUserAuthorization(UserAuthorization.Microphone)) yield return PublishMicrophone();
            _micPublishing = false;
        }

        public void SetMicOn(bool on)
        {
            // 마이크 없이 들어온 방(설정이 '끔'이었음)에서 켜면 그때 올린다
            if (_micTrack == null)
            {
                if (on && _connected && !_micPublishing) StartCoroutine(PublishMicrophoneOnce());
                return;
            }
            _micMuted = !on;
            try { ((ILocalTrack)_micTrack).SetMute(!on); } catch (Exception e) { Debug.LogWarning("[레슨 룸] 마이크 끄기 실패: " + e.Message); }
        }

        public void SetCamOn(bool on)
        {
            // 영상 없이 들어온 방(설정이 '끔'이었음)에서 켜면 그때 올린다
            if (_localCam) { _camMuted = !on; return; }
            if (_camTrack == null)
            {
                if (on && _connected && !_camPublishing) StartCoroutine(PublishCameraOnce());
                return;
            }
            _camMuted = !on;
            try { ((ILocalTrack)_camTrack).SetMute(!on); } catch (Exception e) { Debug.LogWarning("[레슨 룸] 영상 끄기 실패: " + e.Message); }
        }

        /// <summary>상대 마이크 · 영상 상태: 1 켜짐 · 0 꺼짐 · -1 안 올림(또는 상대 없음)</summary>
        public int PeerMic => PeerTrack(TrackKind.KindAudio);
        public int PeerCam => PeerTrack(TrackKind.KindVideo);

        int PeerTrack(TrackKind kind)
        {
            if (!_connected) return -1;
            foreach (var p in _room.RemoteParticipants.Values)
            {
                foreach (var pub in p.Tracks.Values) if (pub.Kind == kind) return pub.Muted ? 0 : 1;
                return -1;
            }
            return -1;
        }

        Room _room;
        bool _connected;   // _room은 연결 시도 중에도 null이 아니다. 연결이 끝나야 LocalParticipant를 쓸 수 있다
        bool _lost;        // 서버와 끊김 → 보내지 않는다

        WebCamTexture _webCam;
        WebCameraSource _camSource;
        TextureVideoSource _frontSource;   // 정면 카메라(폰 · 웹캠 프로그램)가 TCP 9871로 보낸 영상 (FrontVideo)
        LocalVideoTrack _camTrack;
        MicrophoneSource _micSource;
        LocalAudioTrack _micTrack;
        GameObject _micObject;

        readonly Dictionary<string, VideoStream> _remoteVideo = new();
        readonly Dictionary<string, Texture> _remoteTextures = new();
        readonly Dictionary<string, AudioStream> _remoteAudio = new();
        readonly Dictionary<string, GameObject> _remoteAudioObjects = new();

        // 매 프레임 할당하지 않도록 재사용
        readonly PoseFrame _sendFrame = new PoseFrame();
        readonly byte[] _poseBuf = new byte[PoseCodec.Size];
        ushort _poseSeq;
        readonly Queue<byte[]> _pinIn = new Queue<byte[]>(), _pinOut = new Queue<byte[]>();   // 핀: 받은 것은 메인 스레드에서 무대에 넣는다
        LessonRecord _pinSource;
        int _lastSrcSeq = -1;

        // 받은 레슨 신호: 다른 스레드에서 올 수 있어 잠가 두고, 가장 새 것 하나만 남긴다
        readonly object _lessonLock = new object();
        readonly byte[] _lessonBuf = new byte[LessonSignalCodec.Size];
        bool _lessonWaiting;

        // 받은 채팅: 다른 스레드에서 올 수 있어 잠가 둔다. 화면이 안 가져가도 너무 쌓이지 않게 오래된 것부터 버린다
        readonly object _chatLock = new object();
        readonly Queue<(string name, string text)> _chatIn = new();
        const int ChatQueueMax = 50;

        void Awake()
        {
            // 창이 포커스를 잃어도 멈추지 않게 (멈추면 상대 영상·자세가 클릭할 때만 갱신된다)
            Application.runInBackground = true;
        }

        /// <summary>방에 들어간다. 이미 들어가 있으면 무시</summary>
        public void Join(string serverUrl, string token)
        {
            if (_room != null) return;
            PeerCharacter = -1; PeerEnded = false;
            StartCoroutine(Connect(serverUrl, token));
        }

        /// <summary>방에서 나온다</summary>
        public void Leave()
        {
            CleanUp();
            Status = "연결 전";
        }

        IEnumerator Connect(string serverUrl, string token)
        {
            Status = "방에 들어가는 중…";
            _room = new Room();
            _room.ParticipantConnected += p => Debug.Log($"[레슨 룸] 입장: {p.Identity}");
            _room.ParticipantDisconnected += p => Debug.Log($"[레슨 룸] 퇴장: {p.Identity}");
            _room.TrackSubscribed += OnTrackSubscribed;
            _room.TrackUnsubscribed += OnTrackUnsubscribed;
            _room.DataReceived += OnDataReceived;
            _room.Disconnected += _ => { _lost = true; Status = "연결이 끊겼어요. 나간 뒤 다시 들어와 주세요"; };

            var connect = _room.Connect(serverUrl.Trim(), token.Trim(), new RoomOptions());
            yield return connect;
            if (connect.IsError)
            {
                _room = null;
                Status = "방에 못 들어갔어요. LiveKit 서버가 켜져 있는지 확인해 주세요";
                yield break;
            }

            _connected = true;
            Status = "연결됨";
            Debug.Log($"[레슨 룸] 연결됨 · 방 '{_room.Name}' · 나 '{_room.LocalParticipant.Identity}'");

            // 권한이 없으면 그 장치만 건너뛰고 방에는 남는다 (받기 · 관절은 계속 된다)
            // 마이크를 먼저 올린다: 영상은 정면 카메라를 최대 60초 기다릴 수 있어서, 뒤에 두면 그동안 말이 안 들린다
            if (publishMicrophone) yield return PublishMicrophoneOnce();
            if (publishCamera) yield return PublishCameraOnce();
        }

        /// <summary>동작 인식용 웹캠(결정 0025: Kiyo X 2대, Python 프로그램이 연다)으로 짐작되는 이름.
        /// Windows에서 Kiyo X는 "USB 비디오 장치"로만 보인다</summary>
        static readonly string[] MocapCameraNames = { "kiyo", "razer", "usb 비디오 장치", "usb video device" };

        /// <summary>영상통화에 직접 열 웹캠 이름. <paramref name="preferred"/>가 있으면 그 이름을 포함하는 웹캠만,
        /// 없으면 동작 인식용 웹캠을 뺀 첫 웹캠. 쓸 웹캠이 없으면 null (#218)</summary>
        public static string PickCallCamera(string preferred)
        {
            var devices = WebCamTexture.devices;
            if (!string.IsNullOrWhiteSpace(preferred))
            {
                foreach (var d in devices)
                    if (d.name.IndexOf(preferred.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) return d.name;
                return null;
            }
            foreach (var d in devices)
            {
                bool mocap = false;
                foreach (var n in MocapCameraNames)
                    if (d.name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) { mocap = true; break; }
                if (!mocap) return d.name;
            }
            return null;
        }

        IEnumerator PublishCamera()
        {
            // 정면 카메라 영상이 오면 그것을 올린다 (결정 0009). 동작 인식용 웹캠은 Python 프로그램이 이미 열고 있어서
            // Unity가 또 열면 인식이 60 → 30fps로 떨어진다 (12/9 측정) → 그 프로그램이 보내 주는 장을 쓴다
            var front = FrontVideo.Ensure();
            float wait = 0f;
            // 웹캠 프로그램이 도는 중이면 웹캠을 직접 열지 않는다: Unity가 같은 웹캠을 640×480으로 열면 그 프로그램이
            // 정면 장을 전부 버려서(화면 크기가 바뀜) 정면 카메라가 0fps가 된다 (12/10). 프로그램이 막 켜지는 중일 수 있어 더 기다린다
            var launcher = WebcamLauncher.Instance;
            // 손으로 켠 웹캠 프로그램도 같다: 웹캠 설정에 --webcam이 있으면 웹캠을 직접 열지 않는다 (12/14 촬영 때 kiyo2를 열어 엉뚱한 화면)
            bool SenderOn() => launcher != null && ((launcher.Settings?.args ?? "").Contains("--webcam") || launcher.IsRunning || launcher.State == WebcamLauncher.Status.Starting || launcher.State == WebcamLauncher.Status.Running);
            while (!front.Live && (wait < 3f || (SenderOn() && wait < 60f))) { wait += Time.unscaledDeltaTime; yield return null; }
            if (!front.Live && SenderOn())
            {
                Debug.LogWarning("[레슨 룸] 정면 영상이 오지 않아 영상 없이 계속합니다 (웹캠은 동작 인식 프로그램이 쓰는 중이라 직접 열지 않음). 카메라 단추를 다시 누르면 다시 시도해요");
                yield break;
            }
            if (front.Live)
            {
                _frontSource = new TextureVideoSource(front.Texture);
                _camTrack = LocalVideoTrack.CreateVideoTrack("camera", _frontSource, _room);
                var frontOptions = new TrackPublishOptions
                {
                    VideoCodec = VideoCodec.Vp8,
                    VideoEncoding = new VideoEncoding { MaxBitrate = 512_000, MaxFramerate = cameraFps },
                    Simulcast = false,
                    Source = TrackSource.SourceCamera,
                };
                var frontPublish = _room.LocalParticipant.PublishTrack(_camTrack, frontOptions);
                yield return frontPublish;
                if (frontPublish.IsError) { Debug.Log("[레슨 룸] 정면 영상 올리기 실패"); DropCamera(); yield break; }
                _frontSource.Start();
                StartCoroutine(_frontSource.Update());
                Debug.Log($"[레슨 룸] 영상통화 = 정면 카메라 영상 ({front.Texture.width}×{front.Texture.height}, {front.Fps:0}fps)");
                yield break;
            }

            var device = PickCallCamera(cameraDevice);
            if (device == null) { Debug.Log("[레슨 룸] 영상통화에 쓸 웹캠이 없어 영상 없이 계속 (동작 인식용 웹캠은 직접 열지 않음)"); yield break; }
            _webCam = new WebCamTexture(device, cameraWidth, cameraHeight, cameraFps);
            _webCam.Play();
            float t = 0f;   // 실제로 켜질 때까지 최대 3초 (다른 프로그램이 쓰면 안 켜진다)
            while (_webCam.width <= 16 && t < 3f) { t += Time.deltaTime; yield return null; }
            if (_webCam.width <= 16) { _webCam.Stop(); _webCam = null; Debug.Log($"[레슨 룸] 웹캠 '{device}'을 켤 수 없어 영상 없이 계속"); yield break; }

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
            if (publish.IsError) { Debug.Log("[레슨 룸] 웹캠 올리기 실패"); DropCamera(); yield break; }
            _camSource.Start();
            StartCoroutine(_camSource.Update());
        }

        IEnumerator PublishMicrophone()
        {
            if (Microphone.devices.Length == 0) { Debug.Log("[레슨 룸] 마이크가 없습니다"); yield break; }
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
            if (publish.IsError) { Debug.Log("[레슨 룸] 마이크 올리기 실패"); DropMicrophone(); yield break; }
            _micSource.Start();
            Debug.Log($"[레슨 룸] 마이크 켜짐: {device}");
        }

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
                    stream.Start();
                    StartCoroutine(stream.Update());
                    break;
                }
                case RemoteAudioTrack audio:
                {
                    var obj = new GameObject($"상대 음성: {participant.Identity}");
                    obj.transform.SetParent(transform);
                    var source = obj.AddComponent<AudioSource>();
                    _remoteAudio[audio.Sid] = new AudioStream(audio, source);
                    _remoteAudioObjects[audio.Sid] = obj;
                    break;
                }
            }
        }

        void OnTrackUnsubscribed(IRemoteTrack track, RemoteTrackPublication publication, RemoteParticipant participant)
        {
            var sid = publication.Sid;
            if (_remoteVideo.TryGetValue(sid, out var v)) { v.Stop(); v.Dispose(); _remoteVideo.Remove(sid); }
            _remoteTextures.Remove(sid);
            if (_remoteAudio.TryGetValue(sid, out var a)) { a.Dispose(); _remoteAudio.Remove(sid); }
            if (_remoteAudioObjects.TryGetValue(sid, out var o)) { Destroy(o); _remoteAudioObjects.Remove(sid); }
        }

        // 내 캐릭터에 새 자세가 적용되면(LateUpdate = 모든 Update 뒤) 222바이트로 보낸다. 새 자세가 없으면 보내지 않는다
        // 핀: 받은 것을 무대에 넣고, 내가 강사면 보낸다 (레슨 신호는 화면이 SendLesson · TryTakeLesson으로 주고받는다)
        void Update()
        {
            if (stage == null || stage.Record == null) return;
            if (_pinSource != stage.Record)
            {
                if (_pinSource != null) _pinSource.OnPinPacket -= QueuePin;
                _pinSource = stage.Record;
                _pinSource.OnPinPacket += QueuePin;
            }
            while (true)
            {
                byte[] d;
                lock (_pinIn) { if (_pinIn.Count == 0) break; d = _pinIn.Dequeue(); }
                if (stage.Record.ApplyPinPacket(d, d.Length)) LessonRecv++;   // 12/4: 수강생도 핀을 고친다 → 양쪽 다 받는다
            }
            if (!_connected || _lost) { _pinOut.Clear(); return; }
            while (_pinOut.Count > 0) { _room.LocalParticipant.PublishData(_pinOut.Dequeue(), reliable: true, topic: LessonTopic); LessonSent++; }
        }

        void QueuePin(byte[] packet) { if (packet != null) _pinOut.Enqueue(packet); }

        void LateUpdate()
        {
            if (!_connected || _lost || !sendPose || myAvatar == null) return;
            var cur = myAvatar.Current;
            if (myAvatar.Received == 0 || cur.Seq == _lastSrcSeq) return;
            if (cur.Xyz[1] == 0f) return;   // 아직 첫 자세 전 (골반 높이 0 = 빈 자세)
            _lastSrcSeq = cur.Seq;

            _sendFrame.CopyFrom(cur);
            _sendFrame.Seq = _poseSeq++;    // 받는 쪽은 이 번호로 늦게 온 프레임을 버린다
            _sendFrame.Time = Time.realtimeSinceStartupAsDouble;
            PoseCodec.Encode(_sendFrame, _poseBuf);
            _room.LocalParticipant.PublishData(_poseBuf, reliable: false, topic: PoseTopic);   // 손실 허용 (결정 0002)
            PoseSent++;
        }

        /// <summary>레슨 신호 16바이트를 상대에게 보낸다 (확실히 도착하는 전송). 방에 없으면 false</summary>
        public bool SendLesson(byte[] signal)
        {
            if (!_connected || _lost || signal == null) return false;
            _room.LocalParticipant.PublishData(signal, reliable: true, topic: LessonTopic);
            LessonSent++;
            return true;
        }

        /// <summary>받아 둔 레슨 신호가 있으면 into에 복사하고 true (메인 스레드에서 부른다)</summary>
        public bool TryTakeLesson(byte[] into)
        {
            lock (_lessonLock)
            {
                if (!_lessonWaiting) return false;
                Buffer.BlockCopy(_lessonBuf, 0, into, 0, LessonSignalCodec.Size);
                _lessonWaiting = false;
                return true;
            }
        }

        /// <summary>채팅 한 줄을 상대에게 보낸다. 방에 없거나 빈 글이면 false</summary>
        public bool SendChat(string text)
        {
            text = (text ?? "").Trim();
            if (!_connected || _lost || text.Length == 0) return false;
            if (text.Length > ChatMaxChars) text = text.Substring(0, ChatMaxChars);
            _room.LocalParticipant.PublishData(System.Text.Encoding.UTF8.GetBytes(text), reliable: true, topic: ChatTopic);
            return true;
        }

        /// <summary>받아 둔 채팅이 있으면 하나 꺼내고 true (메인 스레드에서 부른다)</summary>
        public bool TryTakeChat(out string name, out string text)
        {
            lock (_chatLock)
            {
                if (_chatIn.Count == 0) { name = text = null; return false; }
                (name, text) = _chatIn.Dequeue();
                return true;
            }
        }

        void OnDataReceived(byte[] data, Participant participant, DataPacketKind kind, string topic)
        {
            if (topic == ChatTopic)
            {
                if (data == null || data.Length == 0) return;
                string text;
                try { text = System.Text.Encoding.UTF8.GetString(data); } catch (Exception) { return; }
                if (text.Length > ChatMaxChars) text = text.Substring(0, ChatMaxChars);
                string name = participant == null ? "상대" : string.IsNullOrEmpty(participant.Name) ? participant.Identity : participant.Name;
                lock (_chatLock)
                {
                    if (_chatIn.Count >= ChatQueueMax) _chatIn.Dequeue();
                    _chatIn.Enqueue((name, text));
                }
                return;
            }
            if (topic == InfoTopic)
            {
                if (data == null || data.Length < 2) return;
                if (data[0] == InfoCharacter) PeerCharacter = data[1];
                else if (data[0] == InfoEnded) PeerEnded = true;
                return;
            }
            if (topic == LessonTopic)
            {
                if (data == null || data.Length == 0) return;
                // 핀(결정 0023)은 같은 토픽으로 온다 → 첫 바이트로 나눠 줄에 쌓고, 강사가 아니면 메인 스레드에서 무대에 넣는다
                if (data[0] == PinCodec.Magic) { lock (_pinIn) { if (_pinIn.Count < 64) _pinIn.Enqueue((byte[])data.Clone()); } return; }
                if (data.Length < LessonSignalCodec.Size) return;
                lock (_lessonLock) { Buffer.BlockCopy(data, 0, _lessonBuf, 0, LessonSignalCodec.Size); _lessonWaiting = true; }
                LessonRecv++;
                return;
            }
            if (topic != PoseTopic) return;
            if (peerAvatar != null && peerAvatar.TryPush(data, data.Length)) PoseRecv++;
            else PoseBad++;
        }

        /// <summary>내 영상을 비운다 (나갈 때 · 올리기에 실패했을 때 → 카메라 단추로 다시 올릴 수 있다)</summary>
        void DropCamera()
        {
            _localCam = false;
            if (_camSource != null || _frontSource != null)
            {
                // LiveKit의 영상 올리기는 그래픽카드가 그림을 읽어 오는 중인 메모리를 기다리지 않고 지운다 (TextureVideoSource.Dispose)
                // → 방을 나갈 때 빌드한 앱이 통째로 꺼졌다 (12/17 전시 PC, 에디터에서는 "NativeArray … undisposable" 오류로만 보임).
                // 다 읽을 때까지 기다린 뒤에 지운다 (몇 ms)
                _camSource?.Stop(); _frontSource?.Stop();
                RenderTexture.active = null;
                AsyncGPUReadback.WaitAllRequests();
            }
            if (_camSource != null) { _camSource.Stop(); _camSource.Dispose(); _camSource = null; }
            if (_frontSource != null) { _frontSource.Stop(); _frontSource.Dispose(); _frontSource = null; }
            if (_webCam != null) { _webCam.Stop(); _webCam = null; }
            _camTrack = null; _camMuted = false;
        }

        void DropMicrophone()
        {
            if (_micSource != null) { _micSource.Stop(); _micSource.Dispose(); _micSource = null; }
            if (_micObject != null) { Destroy(_micObject); _micObject = null; }
            _micTrack = null; _micMuted = false;
        }

        void CleanUp()
        {
            StopAllCoroutines();
            _camPublishing = _micPublishing = false;   // 올리던 중에 나가면 Publish…Once가 끝까지 못 가서 여기서 푼다
            DropCamera();
            DropMicrophone();

            foreach (var v in _remoteVideo.Values) { v.Stop(); v.Dispose(); }
            _remoteVideo.Clear(); _remoteTextures.Clear();
            foreach (var a in _remoteAudio.Values) a.Dispose();
            _remoteAudio.Clear();
            foreach (var o in _remoteAudioObjects.Values) if (o != null) Destroy(o);
            _remoteAudioObjects.Clear();

            _room?.Disconnect();
            _room = null;
            _connected = false;
            _lost = false;
            _lastSrcSeq = -1;
            PoseSent = PoseRecv = PoseBad = 0;
            LessonSent = LessonRecv = 0;
            lock (_lessonLock) _lessonWaiting = false;
            lock (_chatLock) _chatIn.Clear();
        }

        void OnDestroy() => CleanUp();
    }
}
