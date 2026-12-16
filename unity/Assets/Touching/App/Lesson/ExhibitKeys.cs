// 전시 모드의 강사 키 (12/16): 레슨룸에서 Option(Windows는 Alt) + 숫자 → 가상 강사(tools/exhibit_teacher.py)에게 시킨다.
//   1 = 인사 · 2 = 강사가 춤을 한 번 녹화(음악) → 체크포인트 · 3 = 체크포인트 레슨, 누를 때마다 다음 단계
//       (따라 추기 → 옆으로 돌리기 → 가장 다른 관절 짚기 → 0.5배 → 1배 → 다시 돌리기 …) · 4 = 실시간으로
//   5 = 몸에 칠하는 틀린 곳 표시(빨강 · 분홍) 켜고 끄기. 강사에게 보내지 않고 이 화면에서만, 복습(연습실)에서도 된다
// 화면을 바꾸는 것은 이 코드가 아니라 강사가 LiveKit으로 보내는 레슨 신호다 (진짜 강사 앱과 같은 길).
// 짚을 관절만 여기서 골라 알려 준다: 이 화면의 수강생이 강사와 가장 오래 달랐던 팔 · 다리 (LessonRecord.WorstLimb)
using System;
using System.Collections;
using System.Globalization;
using Touching.App.Server;
using Touching.Core;
using Touching.View;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;

namespace Touching.App.Lesson
{
    public class ExhibitKeys : MonoBehaviour
    {
        /// <summary>화면에 잠깐 띄울 말</summary>
        public Action<string> Say;
        /// <summary>마지막으로 짚은 관절 (확인용)</summary>
        public int LastJoint { get; private set; } = -1;

        LessonStage _stage;
        LessonLiveKit _link;
        bool _busy, _wasInRoom;

        [Serializable] class Reply { public bool ok; public string message; public int step; }

        void Awake() => ExhibitMode.DeleteTempLesson();   // 지난번에 앱이 갑자기 꺼졌으면 남아 있을 수 있다

        void Update()
        {
            // 가상 강사의 자료 원점 = 춤추는 자리의 가운데 → 그것을 제자리로 (처음 보인 자리로 잡으면 레슨 뒤에 옆으로 치우쳐 선다)
            if (_stage == null) _stage = FindFirstObjectByType<LessonStage>();
            if (_link == null) _link = FindFirstObjectByType<LessonLiveKit>();
            var peer = _stage != null && _stage.peerAvatar != null ? _stage.peerAvatar.character : null;
            bool inRoom = ExhibitMode.On && _stage != null && _link != null && _link.IsConnected;
            if (inRoom && !_wasInRoom) _stage.NewPerson();   // 체험자가 바뀌었다: 앞사람의 뼈 길이로 관절을 채우지 않게 (키 차이가 크면 스스로 못 고친다)
            _wasInRoom = inRoom;
            if (peer != null) peer.homeAtOrigin = inRoom || (_stage.InPractice && LessonRecord.IsRefined(_stage.Record.Folder));
            if (_stage != null) _stage.Record.smoothOptions = inRoom ? LessonRecord.AsIs : null;   // 가상 강사의 춤은 그대로 튼다
            var kb = Keyboard.current;
            if (kb == null || !ExhibitMode.On || !kb.altKey.isPressed) return;
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) Cue(1);
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) Cue(2);
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) Cue(3);
            else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) Cue(4);
            else if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) ToggleMarks();
        }

        void ToggleMarks()
        {
            if (_stage == null) return;
            _stage.showDiffMarks = !_stage.showDiffMarks;
            Say?.Invoke(_stage.showDiffMarks ? "틀린 곳 표시 켬" : "틀린 곳 표시 끔");
        }

        public void Cue(int n)
        {
            if (_busy || _stage == null || _link == null || !_link.IsConnected) return;
            StartCoroutine(Send(n));
        }

        IEnumerator Send(int n)
        {
            _busy = true;
            bool mirror = _stage.myAvatar != null && _stage.myAvatar.mirror;
            string q = "?mirror=" + (mirror ? 1 : 0);
            var orbit = _stage.Orbit;
            if (orbit != null) q += "&pitch=" + F(orbit.Pitch);
            if (n == 3 && _stage.Record.IsViewing)
            {
                int bone = _stage.Record.WorstLimb();
                int joint = bone >= 0 ? PoseCompare.BoneB[bone] : Joints17.RWrist;
                LastJoint = joint;
                q += "&joint=" + joint;
                if (bone >= 0) q += "&name=" + UnityWebRequest.EscapeURL(LessonRecord.BoneNames[bone]);
                if (orbit != null && _stage.JointPosition(false, joint, out Vector3 at))
                {
                    Vector3 pan = at - orbit.Focus;
                    q += "&px=" + F(pan.x) + "&py=" + F(pan.y) + "&pz=" + F(pan.z);
                }
            }
            using (var req = new UnityWebRequest(ExhibitMode.Server + "/cue/" + n + q, "POST"))
            {
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = 3;
                yield return req.SendWebRequest();
                _busy = false;
                if (req.result != UnityWebRequest.Result.Success) { Say?.Invoke("강사 프로그램이 꺼져 있어요"); yield break; }
                Reply r = null;
                try { r = JsonUtility.FromJson<Reply>(req.downloadHandler.text); } catch (ArgumentException) { }
                _followFrom = n == 3 && r != null && r.step == 3 ? Time.unscaledTime + 2.2f : -1f;   // 강사의 확대가 끝난 뒤부터
                if (r != null && !string.IsNullOrEmpty(r.message)) Say?.Invoke(r.message);
            }
        }

        void OnDisable() => _busy = false;

        // 짚는 동안(3단계) 그 관절을 화면 가운데로 따라간다: 수강생은 실시간이라 움직이면 짚은 곳이 화면 밖으로 나간다. 강사 칸도 같은 관절을 본다
        float _followFrom = -1f;

        void LateUpdate()
        {
            if (_followFrom < 0f || _stage == null) return;
            if (!_stage.Record.IsViewing || _stage.Record.Playing) { _followFrom = -1f; return; }
            if (Time.unscaledTime < _followFrom) return;
            Follow(_stage.Orbit, false);
            if (_stage.IsSplit) Follow(_stage.PeerOrbit, true);
        }

        void Follow(OrbitView o, bool peer)
        {
            if (o == null || !_stage.JointPosition(peer, LastJoint, out Vector3 at)) return;
            o.SetView(o.YawFromStart, o.Pitch, o.DistanceRatio, Vector3.Lerp(o.Pan, at - o.Focus, 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime)));
        }

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
