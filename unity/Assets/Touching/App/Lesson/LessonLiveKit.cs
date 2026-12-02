// 레슨 룸의 LiveKit 연결 (#41). Sandbox_C의 LiveKitConnectionTest(#29 · #33)에서 화면(IMGUI)을 빼고 옮긴 것.
//
// 하는 일
//   1. 서버 주소 + 입장권(토큰)으로 방에 들어간다
//   2. (켜면) 내 웹캠 · 마이크를 방에 올린다. 상대 영상은 RemoteVideo로 꺼내 화면이 그리고, 음성은 스피커로
//   3. 내 캐릭터(myAvatar)에 새 자세가 오면 PoseCodec 280바이트로 보내고(손실 허용), 받은 자세는 상대 캐릭터(peerAvatar)에 넣는다
//   4. 레슨 신호 · 핀 (토픽 lesson, 확실히 도착하는 전송, 결정 0020 · 0023): 무대(stage)가 강사 것이면 멈춤 · 가리키기 · 체크포인트 상태와
//      핀을 보내고, 받은 쪽은 무대에 반영한다. 강사만 보낸다 (둘 다 보내면 서로 되돌린다)
// 화면(LessonRoomScreen)은 Join · Leave를 부르고 Status · 숫자 · 영상을 읽기만 한다.
// 입장권은 앱 서버가 만든다. LiveKit 키·시크릿은 이 앱에 넣지 않는다.

using System.Collections;
using System.Collections.Generic;
using LiveKit;
using LiveKit.Proto;
using Touching.Core;
using Touching.Remote;
using Touching.View;
using UnityEngine;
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
        [Tooltip("두 노트북이 가까이 있으면 끈다 (하울링)")]
        public bool publishMicrophone = false;
        public int cameraWidth = 640;
        public int cameraHeight = 480;
        public int cameraFps = 30;

        const string PoseTopic = "pose";
        const string LessonTopic = "lesson";
        public int SignalSent { get; private set; }
        public int SignalRecv { get; private set; }

        public string Status { get; private set; } = "연결 전";
        /// <summary>방에 들어갔거나 들어가는 중</summary>
        public bool IsInRoom => _room != null;
        /// <summary>방에 들어감 (보내기·받기 가능)</summary>
        public bool IsConnected => _connected && !_lost;
        public int PoseSent { get; private set; }
        public int PoseRecv { get; private set; }
        public int PoseBad { get; private set; }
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
        public Texture LocalVideo => _webCam != null && _webCam.isPlaying ? _webCam : null;
        /// <summary>상대 영상 (아직 없으면 null)</summary>
        public Texture RemoteVideo
        {
            get { foreach (var t in _remoteTextures.Values) if (t != null) return t; return null; }
        }

        Room _room;
        bool _connected;   // _room은 연결 시도 중에도 null이 아니다. 연결이 끝나야 LocalParticipant를 쓸 수 있다
        bool _lost;        // 서버와 끊김 → 보내지 않는다

        WebCamTexture _webCam;
        WebCameraSource _camSource;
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
        readonly LessonSignal _signal = new LessonSignal(), _gotSignal = new LessonSignal();
        readonly byte[] _signalBuf = new byte[LessonSignalCodec.Size];
        readonly Queue<byte[]> _lessonIn = new Queue<byte[]>(), _pinOut = new Queue<byte[]>();   // 받은 것은 메인 스레드에서 무대에 넣는다
        LessonRecord _pinSource;
        int _lastSrcSeq = -1;

        void Awake()
        {
            // 창이 포커스를 잃어도 멈추지 않게 (멈추면 상대 영상·자세가 클릭할 때만 갱신된다)
            Application.runInBackground = true;
        }

        /// <summary>방에 들어간다. 이미 들어가 있으면 무시</summary>
        public void Join(string serverUrl, string token)
        {
            if (_room != null) return;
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
            if (publishCamera)
            {
                yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
                if (Application.HasUserAuthorization(UserAuthorization.WebCam)) yield return PublishCamera();
            }
            if (publishMicrophone)
            {
                yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
                if (Application.HasUserAuthorization(UserAuthorization.Microphone)) yield return PublishMicrophone();
            }
        }

        IEnumerator PublishCamera()
        {
            if (WebCamTexture.devices.Length == 0) { Debug.Log("[레슨 룸] 웹캠이 없습니다"); yield break; }
            var device = WebCamTexture.devices[0].name;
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
            if (publish.IsError) { Debug.Log("[레슨 룸] 웹캠 올리기 실패"); yield break; }
            _camSource.Start();
            StartCoroutine(_camSource.Update());
        }

        IEnumerator PublishMicrophone()
        {
            if (Microphone.devices.Length == 0) yield break;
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
            if (publish.IsError) { Debug.Log("[레슨 룸] 마이크 올리기 실패"); yield break; }
            _micSource.Start();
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
        // 레슨 신호 · 핀: 받은 것을 무대에 넣고, 내가 강사면 보낸다
        void Update()
        {
            if (stage == null) return;
            if (_pinSource != stage.Record)
            {
                if (_pinSource != null) _pinSource.OnPinPacket -= QueuePin;
                _pinSource = stage.Record;
                _pinSource.OnPinPacket += QueuePin;
            }
            while (true)
            {
                byte[] d;
                lock (_lessonIn) { if (_lessonIn.Count == 0) break; d = _lessonIn.Dequeue(); }
                if (stage.teacher) continue;                                   // 강사는 받지 않는다
                if (LessonSignalCodec.TryDecode(d, d.Length, _gotSignal)) { stage.ApplySignal(_gotSignal); SignalRecv++; }
                else if (stage.Record.ApplyPinPacket(d, d.Length)) SignalRecv++;
            }
            if (!_connected || _lost || !stage.teacher) { _pinOut.Clear(); return; }
            if (stage.PollSignal(_signal))
            {
                LessonSignalCodec.Encode(_signal, _signalBuf);
                _room.LocalParticipant.PublishData(_signalBuf, reliable: true, topic: LessonTopic);
                SignalSent++;
            }
            while (_pinOut.Count > 0) { _room.LocalParticipant.PublishData(_pinOut.Dequeue(), reliable: true, topic: LessonTopic); SignalSent++; }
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

        void OnDataReceived(byte[] data, Participant participant, DataPacketKind kind, string topic)
        {
            if (topic == LessonTopic) { if (data != null && data.Length > 0) lock (_lessonIn) _lessonIn.Enqueue((byte[])data.Clone()); return; }
            if (topic != PoseTopic) return;
            if (peerAvatar != null && peerAvatar.TryPush(data, data.Length)) PoseRecv++;
            else PoseBad++;
        }

        void CleanUp()
        {
            StopAllCoroutines();
            if (_camSource != null) { _camSource.Stop(); _camSource.Dispose(); _camSource = null; }
            if (_webCam != null) { _webCam.Stop(); _webCam = null; }
            if (_micSource != null) { _micSource.Stop(); _micSource.Dispose(); _micSource = null; }
            if (_micObject != null) { Destroy(_micObject); _micObject = null; }
            _camTrack = null; _micTrack = null;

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
        }

        void OnDestroy() => CleanUp();
    }
}
