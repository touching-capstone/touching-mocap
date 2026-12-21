// 촬영용 가짜 강사 (12/15 시연 영상 재촬영, B 개발 도구).
// 강사가 없는 날, 강사 노트북 앱이 안무가 수업 기록(me.tpl)을 "지금 추는 것처럼" 상대에게 보내고, 강사 조작을 대본대로 한다.
// 수강생 앱은 아무것도 바꾸지 않는다 — LiveKit으로 진짜 강사가 들어온 것과 똑같이 받는다.
//
// 켜지는 조건: film.json이 있을 때만 (에디터 = 저장소 data/film.json, 빌드한 앱 = 앱 데이터 폴더 film.json). 없으면 아무것도 안 한다.
// 켜지면: 이 앱의 폰 수신기를 끈다 (같은 맥의 수강생 앱이 포트 9870을 쓰게) · 내 캐릭터 = 녹화 · 상태 문구 = status 값.
//
// 키 (Option/Alt + 숫자, 강사 앱 창에서):
//   1 = 강사 녹화 켜기 (체크포인트 앞 구간을 이어서 되풀이 = 대기 중 움직임)
//   2 = 체크포인트 녹화: 3·2·1 → 안무가가 그 체크포인트를 춘 구간 그대로 → 끝에서 스스로 정지
//   3 = 체크포인트 레슨 대본: 열기 → 한 번 보기(옆으로 돌려 보기) → 멈춤 + 강사 무릎 확대 · 가리키기 → 0.5배 → 1배 → 멈춤 + 수강생 무릎 확대 · 가리키기 → 1배
//       시점(돌리기 · 확대)은 레슨 신호로 수강생 화면도 같이 따라간다
//   4 = 실시간으로 (체크포인트 닫기) · 0 = 대본 멈춤 · 9 = 이 안내 숨기기/보이기
using System;
using System.Collections;
using System.IO;
using Touching.Core;
using Touching.Sources;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Touching.View
{
    public class FilmTeacher : MonoBehaviour
    {
        [Serializable]
        public class Config
        {
            public string lesson = "lesson_20261210_174907";   // 수업 기록 폴더 (LessonRecord.Root 아래)
            public string track = "me.tpl";                    // 강사(안무가)의 동작
            public int checkpoint = 1;                         // 춤출 체크포인트 번호 (그 수업의)
            public float leadSec = 15f;                        // 대기 춤 = 체크포인트 시작 전 이만큼
            public string status = "폰 3대 · 실시간";           // 3D 칸 상태 문구
            public int pointJoint = Joints17.RWrist;           // 가리킬 관절 (10 = 오른 손목, 7 = 왼 손목, 15 = 오른 무릎)
            public bool pointOnStudent = false;                // true = 수강생 손목 · false = 강사 손목 (강사가 자기 춤의 손목을 짚어 준다)
            public float pauseAt = 0.45f;                      // 구간의 어디서 멈출까 (0~1)
            public float pointSec = 5f;                        // 가리키고 멈춰 있는 시간
            public float turnDeg = 110f;                        // 보는 중 · 가리킬 때 옆으로 돌리는 각도
            public float musicStart = 0f;                      // 체크포인트 녹화 때 곡을 몇 초 자리부터 틀까 (안무가가 그 구간을 춘 곡 자리)
            public int character = 1;                          // 강사 캐릭터 (0 = 남 · 1 = 여)
            public float smoothSec = 0.1f;                     // 녹화 매끄럽게 하는 정도 (초). 12/10 녹화는 팔꿈치가 튀어 기본(0.035)보다 세게
            public float elbowMinDeg = 35f;                    // 팔꿈치가 이보다 접히지 않게 + 뒤로 꺾이면 앞으로 (12/10 녹화는 2~4°까지 접히고 가끔 뒤로 꺾임). 0 = 끔
            public bool hands = false;                         // 녹화의 손바닥 뒤집힘 · 주먹 값을 쓸까 (튀어서 기본 끔)
            public float zoom = 0.3f;                          // 가리킬 때 확대 (카메라 거리 배율, 작을수록 크게)
        }
        [Serializable] class CpFile { public Cp[] checkpoints; }
        [Serializable] class Cp { public int number; public float startSec, endSec; }

        public static string Folder => Application.isEditor
            ? Path.GetFullPath(Path.Combine(Application.dataPath, "../../data"))
            : Application.persistentDataPath;
        public static string ConfigPath => Path.Combine(Folder, "film.json");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Application.isBatchMode || !File.Exists(ConfigPath)) return;
            var go = new GameObject("촬영용 가짜 강사 (FilmTeacher)");
            DontDestroyOnLoad(go);
            go.AddComponent<FilmTeacher>();
        }

        enum Mode { Off, Idle, Marking }

        Config cfg = new Config();
        LessonStage stage;
        PoseTrack track;
        float cpStart, cpEnd, idleFrom, idleTo;
        Mode mode = Mode.Off;
        float t;                 // 녹화 속 시각 (수업 시각)
        ushort seq;
        readonly PoseFrame frame = new PoseFrame(), fa = new PoseFrame(), fb = new PoseFrame();
        Coroutine script;
        string scriptStep = "";
        string message = "";
        bool showHelp = true;
        Component link;
        float nextFind, nextLinkFind;
        const float Blend = 0.6f;   // 대기 춤이 처음으로 돌아갈 때 섞는 시간

        void Start()
        {
            try { cfg = JsonUtility.FromJson<Config>(File.ReadAllText(ConfigPath)) ?? new Config(); }
            catch (Exception e) { message = "film.json을 못 읽음: " + e.Message; }
            // 같은 맥의 수강생 앱이 폰 · 웹캠을 받게 이 앱의 수신기는 끈다
            foreach (var rx in FindObjectsByType<PhoneReceiverView>(FindObjectsInactive.Include, FindObjectsSortMode.None)) rx.enabled = false;
            LoadTrack();
            Debug.Log("[촬영용 강사] " + ConfigPath + " · " + message + " · 녹화 " + (track != null ? track.Count + "칸" : "없음"));
        }

        void LoadTrack()
        {
            string dir = Path.Combine(LessonRecord.Root, cfg.lesson);
            try
            {
                var cps = JsonUtility.FromJson<CpFile>(File.ReadAllText(Path.Combine(dir, "checkpoints.json")));
                Cp c = null;
                foreach (var x in cps.checkpoints) if (x.number == cfg.checkpoint) c = x;
                if (c == null) { message = $"체크포인트 {cfg.checkpoint}번이 없음 · {dir}"; return; }
                cpStart = c.startSec; cpEnd = c.endSec;
                idleFrom = Mathf.Max(0f, cpStart - cfg.leadSec); idleTo = cpStart - 3.5f;
                using (var fs = new FileStream(Path.Combine(dir, cfg.track), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    track = PoseLogReader.Read(fs, idleFrom - 1f, cpEnd + 4f);
                if (track == null || track.Count == 0) { message = "강사 녹화를 못 읽음 · " + cfg.track; track = null; return; }
                PoseTrackSmoother.Smooth(track, new PoseTrackSmoother.Options { Sigma = Mathf.Max(0.01f, cfg.smoothSec) });
                // 12/10 녹화의 손바닥 방향 값이 튀어 손이 빙글빙글 돈다 → 손은 팔만 따라가게 (film.json "hands": true면 그대로)
                if (!cfg.hands) for (int i = 0; i < track.Count; i++) track.FrameAt(i).HandMask = 0;
                if (cfg.elbowMinDeg > 0f) for (int i = 0; i < track.Count; i++) FixElbows(track.FrameAt(i).Xyz, cfg.elbowMinDeg);
                message = $"녹화 준비됨 · {cfg.lesson} · 체크포인트 {cfg.checkpoint} ({cpEnd - cpStart:0}초)";
            }
            catch (Exception e) { message = "강사 녹화를 못 읽음: " + e.Message; track = null; }
        }

        // 팔꿈치 다듬기: 위팔 기준으로 아래팔이 몸 뒤로 굽으면 앞으로 뒤집고, minDeg보다 접히면 그 각도까지 편다 (아래팔 길이 그대로)
        static void FixElbows(float[] x, float minDeg)
        {
            Vector3 P(int j) => new Vector3(x[j * 3], x[j * 3 + 1], x[j * 3 + 2]);
            Vector3 up = P(Joints17.CenterShoulder) - P(Joints17.Root);
            Vector3 fw = Vector3.Cross(P(Joints17.LShoulder) - P(Joints17.RShoulder), up);
            if (up.sqrMagnitude < 1e-6f || fw.sqrMagnitude < 1e-6f) return;
            fw.Normalize();
            for (int side = 0; side < 2; side++)
            {
                int s = side == 0 ? Joints17.LShoulder : Joints17.RShoulder, e = s + 1, w = s + 2;
                Vector3 E = P(e), u = P(s) - E, v = P(w) - E;
                float lu = u.magnitude, lv = v.magnitude;
                if (lu < 1e-4f || lv < 1e-4f || float.IsNaN(lu + lv)) continue;
                Vector3 un = u / lu;
                float along = Vector3.Dot(v, un);
                Vector3 perp = v - along * un;
                float ang = Vector3.Angle(u, v);
                bool back = Vector3.Dot(perp, fw) < 0f && ang < 150f;
                if (back) perp -= 2f * Vector3.Dot(perp, fw) * fw;   // 몸 앞쪽으로 거울
                if (!back && ang >= minDeg) continue;
                Vector3 pd = perp.sqrMagnitude > 1e-8f ? perp.normalized : fw;
                float a = Mathf.Max(ang, minDeg) * Mathf.Deg2Rad;
                Vector3 nv = (Mathf.Cos(a) * un + Mathf.Sin(a) * pd) * lv;
                x[w * 3] = E.x + nv.x; x[w * 3 + 1] = E.y + nv.y; x[w * 3 + 2] = E.z + nv.z;
            }
        }

        void Update()
        {
            if (stage == null && Time.unscaledTime >= nextFind)
            {
                nextFind = Time.unscaledTime + 1f;
                stage = FindFirstObjectByType<LessonStage>(FindObjectsInactive.Include);
            }
            Keys();
            if (stage == null || track == null || mode == Mode.Off) return;

            if (stage.CurrentSource != LessonStage.Source.None) stage.UseNothing();   // 화면이 폰으로 되돌려도 녹화가 이긴다
            stage.statusOverride = cfg.status;
            if (stage.CharacterIndex != cfg.character) stage.SetCharacters(cfg.character, -1);   // 상대에게도 이 번호가 간다
            KeepSendingPose();

            t += Time.deltaTime;
            var r = stage.Record;
            if (mode == Mode.Marking)
            {
                if (r.IsMarking && t >= cpEnd) { var c = r.StopCheckpoint(); message = c != null ? $"체크포인트 {c.Number}번 남김" : "너무 짧아서 안 남음"; }
                if (t >= cpEnd + 2f) { mode = Mode.Idle; t = idleFrom; }
            }
            if (mode == Mode.Idle && t >= idleTo) t = idleFrom;

            if (mode == Mode.Idle && t > idleTo - Blend)
            {   // 끝 → 처음을 섞어서 튀지 않게
                track.Sample(t, fa); track.Sample(idleFrom - (idleTo - t), fb);
                PoseLog.Lerp(fa, fb, 1f - (idleTo - t) / Blend, frame);
            }
            else track.Sample(t, frame);
            frame.Seq = seq++;
            frame.Time = t;
            if (stage.myAvatar != null) stage.myAvatar.Push(frame);
        }

        // 폰 없이 들어간 앱은 내 3D를 보내지 않는다 (LessonLiveKit.sendPose = false) → 녹화 강사는 보내야 한다.
        // App 코드는 Engine에서 부를 수 없어서 이름으로 찾아 켠다 (촬영용에서만)
        void KeepSendingPose()
        {
            if (link == null && Time.unscaledTime >= nextLinkFind)
            {
                nextLinkFind = Time.unscaledTime + 1f;
                foreach (var m in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                    if (m.GetType().Name == "LessonLiveKit") { link = m; break; }
            }
            if (link == null) return;
            var f = link.GetType().GetField("sendPose");
            if (f != null && !(bool)f.GetValue(link)) f.SetValue(link, true);
        }

        void Keys()
        {
            var kb = Keyboard.current;
            if (kb == null || !kb.altKey.isPressed) return;
            if (kb.digit1Key.wasPressedThisFrame) StartIdle();
            else if (kb.digit2Key.wasPressedThisFrame) StartMarking();
            else if (kb.digit3Key.wasPressedThisFrame) StartLesson();
            else if (kb.digit4Key.wasPressedThisFrame) { StopScript(); if (stage != null) stage.CloseCheckpoint(); message = "실시간으로"; }
            else if (kb.digit0Key.wasPressedThisFrame) { StopScript(); message = "대본 멈춤"; }
            else if (kb.digit9Key.wasPressedThisFrame) showHelp = !showHelp;
        }

        void StartIdle()
        {
            if (track == null) return;
            if (mode == Mode.Off || mode == Mode.Marking) t = idleFrom;
            mode = Mode.Idle;
            message = "강사 녹화 켜짐 (대기 춤)";
        }

        void StartMarking()
        {
            if (track == null || stage == null) return;
            var r = stage.Record;
            if (!r.IsRecording) { message = "동작 기록이 꺼져 있음 → 설정에서 켜고 방에 다시 들어가기"; return; }
            if (r.IsViewing) stage.CloseCheckpoint();
            if (!r.StartCheckpoint(0, true, Mathf.Max(0f, cfg.musicStart))) { message = "체크포인트를 시작하지 못함 (이미 녹화 중?)"; return; }
            mode = Mode.Marking;
            t = cpStart - r.countdownSec;   // 3·2·1이 끝나는 순간 = 안무가가 그 구간을 춘 시작
            message = "체크포인트 녹화 중 (끝에서 스스로 정지)";
        }

        void StartLesson()
        {
            if (stage == null) return;
            if (mode == Mode.Off) StartIdle();
            StopScript();
            script = StartCoroutine(LessonScript());
        }

        void StopScript()
        {
            if (script != null) StopCoroutine(script);
            script = null; scriptStep = "";
        }

        IEnumerator LessonScript()
        {
            var r = stage.Record;
            var list = r.Checkpoints;
            if (list.Count == 0) { message = "체크포인트가 없음 → 먼저 Alt+2"; yield break; }
            int n = list[list.Count - 1].Number;
            if (!stage.ViewCheckpoint(n)) { message = "체크포인트를 못 엶 (수강생이 방에 있을 때 남긴 것만)"; yield break; }
            r.Play(1f);
            float len = r.Viewing.Length;

            var o = stage.Orbit;
            float y0 = o != null ? o.YawFromStart : 0f, p0 = o != null ? o.Pitch : 10f;

            // 대본 (12/14 다시): 보다가 → 크게 돌리고 → 손목으로 확대 → 멈추고 → 파란 점으로 가리키기 → 풀고 0.5배 · 1배
            float at = Mathf.Clamp(len * cfg.pauseAt, 6f, Mathf.Max(6f, len - 1f));   // 멈출 자리 (체크포인트 안 초)
            scriptStep = "① 같이 보기";
            while (r.IsViewing && (r.InPreRoll || r.Position < at - 5.5f)) yield return null;

            scriptStep = "② 옆으로 크게 돌리기";
            yield return Look(y0 + cfg.turnDeg, p0 + 8f, 0.9f, -1, cfg.pointOnStudent, 2.5f);

            scriptStep = "③ 손목으로 확대";
            yield return Look(y0 + cfg.turnDeg, p0 + 5f, cfg.zoom, cfg.pointJoint, cfg.pointOnStudent, 2.5f);

            scriptStep = "④ 멈춤";
            yield return PauseAt(at);
            yield return new WaitForSeconds(0.8f);

            scriptStep = "⑤ 파란 점으로 가리키기";
            stage.Point(cfg.pointOnStudent, cfg.pointJoint);
            yield return new WaitForSeconds(cfg.pointSec);
            stage.ClearPoint();

            scriptStep = "⑥ 풀고 0.5배로 다시";
            yield return Look(y0, p0, 1f, -1, false, 2f);
            r.Seek(0f);
            r.Play(0.5f);
            int l0 = r.Loops;
            while (r.Loops == l0) yield return null;

            scriptStep = "⑦ 1배로 한 번 (수강생 따라 추기)";
            r.Play(1f);
            l0 = r.Loops;
            while (r.Loops == l0) yield return null;

            scriptStep = "⑧ 1배로 계속 (Alt+4 = 실시간으로)";
            r.Play(1f);
            script = null;
        }

        // 시점을 sec초에 걸쳐 옮긴다 (joint >= 0이면 그 관절이 화면 가운데로). 강사 무대의 시점 = 레슨 신호로 수강생도 따라간다
        IEnumerator Look(float yaw, float pitch, float dist, int joint, bool onPeer, float sec)
        {
            var o = stage.Orbit;
            if (o == null) yield break;
            float ya = o.YawFromStart, pa = o.Pitch, da = o.DistanceRatio;
            Vector3 qa = o.Pan;
            for (float k = 0f; k < 1f; )
            {
                k = Mathf.Min(1f, k + Time.deltaTime / Mathf.Max(0.05f, sec));
                float e = k * k * (3f - 2f * k);
                Vector3 qb = joint >= 0 && stage.JointPosition(onPeer, joint, out Vector3 w) ? w - o.Focus : Vector3.zero;
                o.SetView(Mathf.Lerp(ya, yaw, e), Mathf.Lerp(pa, pitch, e), Mathf.Lerp(da, dist, e), Vector3.Lerp(qa, qb, e));
                yield return null;
            }
        }

        IEnumerator PauseAt(float pos)
        {
            var r = stage.Record;
            while (r.IsViewing && (r.InPreRoll || r.Position < pos)) yield return null;
            r.Pause();
        }

        void OnGUI()
        {
            if (!showHelp) return;
            string text = "촬영용 가짜 강사 · Alt+1 녹화 강사 · 2 체크포인트 녹화 · 3 레슨 대본 · 4 실시간 · 0 대본 멈춤 · 9 숨김\n"
                + (mode == Mode.Off ? "꺼짐" : mode == Mode.Idle ? "대기 춤" : "체크포인트 녹화") + (scriptStep.Length > 0 ? " · " + scriptStep : "") + " · " + message;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.MiddleLeft, wordWrap = true };
            GUI.Box(new Rect(8, Screen.height - 58, Mathf.Min(Screen.width - 16, 900), 50), text, style);
        }

        void OnDestroy() { if (stage != null) stage.statusOverride = null; }
    }
}
