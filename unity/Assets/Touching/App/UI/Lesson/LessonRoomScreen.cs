// ③ 레슨 룸 화면 (#41, 11/23 촬영용 1차). 모양은 Entry/EntryScreens.uxml 의 "screen-lesson" + Theme/WeivTheme.uss
//
// 하는 일
//   - B의 3D 무대(LessonStage, 칸 하나에 나 + 상대)를 화면 칸에 넣는다
//       입장 전 미리보기의 "내 3D 캐릭터" 칸 = 내 동작만(MineOnly) · 레슨 룸의 3D 칸 = 겹쳐 / 나란히 / 내 동작만
//       무대는 하나만 쓴다 → 화면이 바뀌어도 3D 계산이 끊기지 않는다
//   - 내 동작: 폰 3대(UseMocap) 또는 영상 춤(UseDance). 무대의 status 문구("영상에서 뽑은 춤 …")를 꼭 보여 준다
//   - 방 연결: 앱 서버(개발용 /api/livekit/token, #34) → 입장권 → LessonLiveKit.Join → 내 자세 보내기 · 상대 자세 받기
//     로그인 · 방 코드(#48, PR #163)가 합쳐지면 /api/rooms/{code}/join 으로 바꾼다
// 설정(앱 서버 주소 · 이름 · 역할 · 내 동작)은 PlayerPrefs에 남겨 다음에 그대로 쓴다.

using System;
using System.Collections;
using System.Net.Http;
using System.Text;
using Touching.App.Lesson;
using Touching.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    [RequireComponent(typeof(UIDocument))]
    public class LessonRoomScreen : MonoBehaviour
    {
        [SerializeField] EntryScreens entry;
        [Tooltip("B의 3D 무대 (Engine/View/LessonStage.prefab)")]
        [SerializeField] LessonStage stage;
        [SerializeField] LessonLiveKit link;

        [Header("방 연결 (처음 값, 바꾸면 PlayerPrefs에 남는다)")]
        [SerializeField] string appServerUrl = "http://127.0.0.1:8080";
        [SerializeField] string room = "touching-dev";

        const string KeyServer = "Touching.App.Lesson.Server";
        const string KeyName = "Touching.App.Lesson.Name";
        const string KeyTeacher = "Touching.App.Lesson.Teacher";
        const string KeyDance = "Touching.App.Lesson.Dance";
        const string KeyCamera = "Touching.App.Lesson.Camera";
        const string KeyMic = "Touching.App.Lesson.Mic";

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        [Serializable] class TokenRequest { public string room; public string identity; }
        [Serializable] class TokenResponse { public string serverUrl; public string token; }

        VisualElement _root, _stageRender, _charRender, _active, _peerVideo, _myVideo, _legendMe;
        Label _roomState, _stageStatus, _message, _peerName, _peerHint, _legendMeText, _legendPeerText;
        Button _viewOverlay, _viewSide, _viewMine, _roleTeacher, _roleStudent, _srcMocap, _srcDance, _join;
        TextField _server, _name;
        Toggle _camera, _mic;
        Image _peerImage, _myImage;

        bool _teacher, _dance, _busy;
        LessonStage.View _lessonView = LessonStage.View.Overlay;
        RenderTexture _boundTexture;
        Rect _boundRect;
        float _nextRefresh;

        void OnEnable()
        {
            if (entry == null) entry = GetComponent<EntryScreens>();
            if (stage == null) stage = FindFirstObjectByType<LessonStage>();
            if (link == null) link = GetComponent<LessonLiveKit>();

            _root = GetComponent<UIDocument>().rootVisualElement;
            var lesson = _root.Q("screen-lesson");
            if (lesson == null) { Debug.LogWarning("[레슨 룸] 화면 파일에 screen-lesson 이 없습니다"); enabled = false; return; }

            _stageRender = _root.Q("stage-render");
            _charRender = _root.Q("char-render");
            _roomState = _root.Q<Label>("room-state");
            _stageStatus = _root.Q<Label>("stage-status");
            _message = _root.Q<Label>("join-message");
            _peerName = _root.Q<Label>("peer-video-name");
            _peerHint = _root.Q<Label>("peer-video-hint");
            _legendMe = _root.Q("legend-me");
            _legendMeText = _root.Q<Label>("legend-me-text");
            _legendPeerText = _root.Q<Label>("legend-peer-text");
            _peerVideo = _root.Q("peer-video");
            _myVideo = _root.Q("my-video");
            _viewOverlay = _root.Q<Button>("view-overlay");
            _viewSide = _root.Q<Button>("view-side");
            _viewMine = _root.Q<Button>("view-mine");
            _roleTeacher = _root.Q<Button>("role-teacher");
            _roleStudent = _root.Q<Button>("role-student");
            _srcMocap = _root.Q<Button>("src-mocap");
            _srcDance = _root.Q<Button>("src-dance");
            _join = _root.Q<Button>("join");
            _server = _root.Q<TextField>("server-url");
            _name = _root.Q<TextField>("my-name");
            _camera = _root.Q<Toggle>("use-camera");
            _mic = _root.Q<Toggle>("use-mic");

            // 영상은 Image 칸에 그린다 (웹캠 · LiveKit 영상은 RenderTexture가 아니라서 배경 그림으로 못 넣는다)
            _peerImage = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _peerImage.style.position = Position.Absolute;
            _peerImage.style.left = 0; _peerImage.style.top = 0; _peerImage.style.right = 0; _peerImage.style.bottom = 0;
            _peerVideo.Add(_peerImage);
            _myImage = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _myImage.style.flexGrow = 1;
            _myVideo.Add(_myImage);

            _viewOverlay.clicked += () => SetLessonView(LessonStage.View.Overlay);
            _viewSide.clicked += () => SetLessonView(LessonStage.View.SideBySide);
            _viewMine.clicked += () => SetLessonView(LessonStage.View.MineOnly);
            _root.Q<Button>("view-reset").clicked += () => { if (stage != null && stage.Orbit != null) stage.Orbit.ResetView(); };
            _roleTeacher.clicked += () => SetRole(true);
            _roleStudent.clicked += () => SetRole(false);
            _srcMocap.clicked += () => SetSource(false);
            _srcDance.clicked += () => SetSource(true);
            _join.clicked += OnJoinClicked;

            // 칸 크기가 정해지거나 바뀌면 무대 그림 크기 · 조작 영역을 다시 맞춘다
            _stageRender.RegisterCallback<GeometryChangedEvent>(_ => Bind());
            _charRender?.RegisterCallback<GeometryChangedEvent>(_ => Bind());
            if (entry != null) entry.ScreenShown += OnScreenShown;

            LoadPrefs();
        }

        void OnDisable()
        {
            if (entry != null) entry.ScreenShown -= OnScreenShown;
            SavePrefs();
        }

        void Start()
        {
            if (stage == null) { Debug.LogWarning("[레슨 룸] 3D 무대(LessonStage)가 장면에 없습니다 — 메뉴 Touching > 개발 (C) > Desktop 씬에 입장 준비 · 레슨 룸 만들기"); return; }
            if (link != null)
            {
                if (link.myAvatar == null) link.myAvatar = stage.myAvatar;
                if (link.peerAvatar == null) link.peerAvatar = stage.peerAvatar;
            }
            stage.SetRole(_teacher);
            SetSource(_dance);
            OnScreenShown(entry != null ? entry.Current : "lesson");
            RefreshButtons();
        }

        // ───────────────────────── 화면 · 무대 그림 ─────────────────────────

        void OnScreenShown(string screen)
        {
            if (stage == null) return;
            _active = screen == "lesson" ? _stageRender : screen == "preview" ? _charRender : null;
            stage.SetView(screen == "lesson" ? _lessonView : LessonStage.View.MineOnly);
            Bind();
        }

        /// <summary>지금 보이는 칸에 무대 그림을 넣고, 그 칸 안의 드래그 · 휠만 받게 한다</summary>
        void Bind()
        {
            if (stage == null) return;
            if (stage.Orbit != null) stage.Orbit.inputEnabled = _active != null;
            if (_active == null || _active.panel == null) return;

            var wb = _active.worldBound;
            var screen = _active.panel.visualTree.layout;   // 화면 전체 (패널 좌표)
            if (!(wb.width >= 2f) || !(wb.height >= 2f) || !(screen.width >= 1f) || !(screen.height >= 1f)) return;   // 아직 배치 전(0 · NaN)

            // 패널 좌표 → 화면 비율 0~1 (왼쪽 아래가 0,0) · 실제 픽셀
            var rect = new Rect(wb.x / screen.width, 1f - wb.yMax / screen.height, wb.width / screen.width, wb.height / screen.height);
            stage.Resize(Mathf.RoundToInt(rect.width * Screen.width), Mathf.RoundToInt(rect.height * Screen.height));
            stage.SetViewport(rect);
            _boundRect = rect;

            if (_boundTexture != stage.Texture || _active.style.backgroundImage.value.renderTexture != stage.Texture)
            {
                _boundTexture = stage.Texture;
                var bg = new StyleBackground(Background.FromRenderTexture(_boundTexture));
                _active.style.backgroundImage = bg;
            }
            // 안 보이는 칸은 그림을 비운다 (같은 그림을 두 칸에 넣지 않는다)
            var other = _active == _stageRender ? _charRender : _stageRender;
            if (other != null) other.style.backgroundImage = StyleKeyword.None;
        }

        void SetLessonView(LessonStage.View v)
        {
            _lessonView = v;
            if (stage != null && _active == _stageRender) stage.SetView(v);
            RefreshButtons();
        }

        void SetRole(bool teacher)
        {
            bool nameIsDefault = _name.value == "" || _name.value == DefaultName(_teacher);
            _teacher = teacher;
            if (nameIsDefault) _name.SetValueWithoutNotify(DefaultName(teacher));
            if (stage != null) stage.SetRole(teacher);
            RefreshButtons();
        }

        static string DefaultName(bool teacher) => teacher ? "instructor" : "student";

        void SetSource(bool dance)
        {
            _dance = dance;
            if (stage != null)
            {
                if (dance) stage.UseDance();
                else stage.UseMocap();
            }
            RefreshButtons();
        }

        void RefreshButtons()
        {
            On(_viewOverlay, _lessonView == LessonStage.View.Overlay);
            On(_viewSide, _lessonView == LessonStage.View.SideBySide);
            On(_viewMine, _lessonView == LessonStage.View.MineOnly);
            On(_roleTeacher, _teacher);
            On(_roleStudent, !_teacher);
            On(_srcMocap, !_dance);
            On(_srcDance, _dance);
            _legendMe.EnableInClassList("legend__dot--teacher", _teacher);
            _legendMe.EnableInClassList("legend__dot--student", !_teacher);
            _legendMeText.text = _teacher ? "나 (강사)" : "나 (수강생)";
        }

        static void On(Button b, bool on) => b?.EnableInClassList("seg__item--on", on);

        // ───────────────────────── 방 연결 ─────────────────────────

        void OnJoinClicked()
        {
            if (link == null) { _message.text = "LiveKit 연결 부품(LessonLiveKit)이 없어요"; return; }
            if (link.IsInRoom) { link.Leave(); _message.text = "방에서 나왔어요"; return; }
            if (_busy) return;
            link.publishCamera = _camera.value;
            link.publishMicrophone = _mic.value;
            SavePrefs();
            StartCoroutine(FetchAndJoin());
        }

        // 앱 서버(개발용 #34) → LiveKit 주소 + 입장권 → 방에 들어가기
        IEnumerator FetchAndJoin()
        {
            _busy = true;
            _message.text = "앱 서버에서 입장권 받는 중…";
            var body = JsonUtility.ToJson(new TokenRequest { room = room.Trim(), identity = _name.value.Trim() });
            var url = _server.value.Trim().TrimEnd('/') + "/api/livekit/token";
            // UnityWebRequest는 프로젝트 설정이 http://를 막아서 C# 기본 HttpClient를 쓴다 (AppServerTokenPanel과 같음)
            var task = Http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted || task.IsCanceled)
            {
                _message.text = "앱 서버에 연결하지 못했어요. 서버가 켜져 있는지, 주소·포트가 맞는지 확인해 주세요";
                _busy = false;
                yield break;
            }
            using var res = task.Result;
            var read = res.Content.ReadAsStringAsync();
            while (!read.IsCompleted) yield return null;
            _busy = false;
            if (!res.IsSuccessStatusCode)
            {
                _message.text = (int)res.StatusCode == 400 ? "이름은 영문 · 숫자 · - · _ 로 1~64자예요" : $"입장권을 받지 못했어요 (HTTP {(int)res.StatusCode})";
                yield break;
            }
            var data = JsonUtility.FromJson<TokenResponse>(read.Result);
            _message.text = $"LiveKit {data.serverUrl} 에 들어가는 중…";
            link.Join(data.serverUrl, data.token);
        }

        // ───────────────────────── 매 프레임 ─────────────────────────

        void Update()
        {
            if (link != null)
            {
                _peerImage.image = link.RemoteVideo;
                _myImage.image = link.LocalVideo;
                _myVideo.style.display = link.LocalVideo != null ? DisplayStyle.Flex : DisplayStyle.None;
                _peerHint.style.display = link.RemoteVideo != null ? DisplayStyle.None : DisplayStyle.Flex;
            }

            // 화면 크기가 바뀌면(창 크기 조절) 다시 맞춘다
            if (_active != null && _active.panel != null)
            {
                var wb = _active.worldBound;
                var s = _active.panel.visualTree.layout;
                if (s.width > 0 && s.height > 0 && wb.width >= 2f && wb.height >= 2f)
                {
                    var r = new Rect(wb.x / s.width, 1f - wb.yMax / s.height, wb.width / s.width, wb.height / s.height);
                    if (r != _boundRect) Bind();
                }
            }

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            if (stage != null) _stageStatus.text = stage.status;

            bool inRoom = link != null && link.IsInRoom;
            bool connected = link != null && link.IsConnected;
            _join.text = inRoom ? "나가기" : "방에 들어가기";
            _join.EnableInClassList("join-button--leave", inRoom);
            _join.SetEnabled(!_busy);
            _server.SetEnabled(!inRoom);
            _name.SetEnabled(!inRoom);
            _camera.SetEnabled(!inRoom);
            _mic.SetEnabled(!inRoom);

            string state = link == null ? "연결 부품 없음" : !inRoom ? "연결 전" : !connected ? link.Status
                : link.PeerCount == 0 ? $"연결됨 · 상대를 기다리는 중" : $"연결됨 · {link.PeerName}";
            _roomState.text = state;
            foreach (var k in new[] { "chip--waiting", "chip--connected", "chip--lost" })
                _roomState.EnableInClassList(k, k == (connected ? "chip--connected" : inRoom ? "chip--lost" : "chip--waiting"));

            if (connected)
                _message.text = $"방 '{link.RoomName}' · 관절 보냄 {link.PoseSent} · 받음 {link.PoseRecv}" + (link.PoseBad > 0 ? $" · 못 읽음 {link.PoseBad}" : "");
            else if (inRoom && !_busy) _message.text = link.Status;

            _peerName.text = connected && link.PeerCount > 0 ? $"상대 영상 · {link.PeerName}" : "상대 영상";
            _legendPeerText.text = stage != null && stage.PeerVisible ? "상대" : "상대 (자세가 오면 보여요)";
        }

        // ───────────────────────── 설정 남기기 ─────────────────────────

        void LoadPrefs()
        {
            _teacher = PlayerPrefs.GetInt(KeyTeacher, 0) == 1;
            _dance = PlayerPrefs.GetInt(KeyDance, 0) == 1;
            _server.SetValueWithoutNotify(PlayerPrefs.GetString(KeyServer, appServerUrl));
            _name.SetValueWithoutNotify(PlayerPrefs.GetString(KeyName, DefaultName(_teacher)));
            _camera.SetValueWithoutNotify(PlayerPrefs.GetInt(KeyCamera, 1) == 1);
            _mic.SetValueWithoutNotify(PlayerPrefs.GetInt(KeyMic, 0) == 1);
        }

        void SavePrefs()
        {
            if (_server == null) return;
            PlayerPrefs.SetString(KeyServer, _server.value.Trim());
            PlayerPrefs.SetString(KeyName, _name.value.Trim());
            PlayerPrefs.SetInt(KeyTeacher, _teacher ? 1 : 0);
            PlayerPrefs.SetInt(KeyDance, _dance ? 1 : 0);
            PlayerPrefs.SetInt(KeyCamera, _camera.value ? 1 : 0);
            PlayerPrefs.SetInt(KeyMic, _mic.value ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
