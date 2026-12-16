// 전시 모드 흐름 자동 확인 (12/16): Desktop 씬 Play → 방 입장(코드) → 연결 → 미리보기 → 레슨룸에서 가상 강사의 관절값이 오는지 재고 화면을 찍는다.
// 먼저 켤 것: .venv/bin/python tools/exhibit_teacher.py · data/exhibit.json. 창을 띄운다 (-batchmode 없이)
//   <Unity> -projectPath unity -executeMethod Touching.EditorTools.ExhibitShot.Run -logFile <로그>
// 결과: data/shots/exh_*.png + 로그의 "[전시 확인]" 줄
using System.IO;
using Touching.App.Lesson;
using Touching.App.UI;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.EditorTools
{
    public static class ExhibitShot
    {
        const string KeyOn = "Touching.ExhibitShot.On", Tag = "[전시 확인] ";
        static double t0;
        static int step, recv0, fails;
        static LessonStage stage;
        static LessonRecord R => stage.Record;
        static EntryScreens entry;
        static LessonLiveKit link;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Desktop.unity");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            CamVideoShot.NoWebcam();
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) t0 = EditorApplication.timeSinceStartup; };
        }

        static void Shot(string name)
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/shots"));
            Directory.CreateDirectory(dir);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            Debug.Log($"{Tag}{name} · 화면 {entry.Current} · 방 {link.Status} · 강사 {link.PeerCount}명 '{link.PeerName}' · 받은 자세 {link.PoseRecv} · 깨진 것 {link.PoseBad}");
        }

        static VisualElement Root => entry.GetComponent<UIDocument>().rootVisualElement;
        static void Click(string name)
        {
            var b = Root.Q<Button>(name);
            if (b == null) { Debug.LogError(Tag + "단추 없음 " + name); return; }
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
        }
        static void Alt5(bool down) => UnityEngine.InputSystem.InputSystem.QueueStateEvent(UnityEngine.InputSystem.Keyboard.current, down ? new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.LeftAlt, UnityEngine.InputSystem.Key.Digit5) : new UnityEngine.InputSystem.LowLevel.KeyboardState());
        static void Key(int n) => Object.FindFirstObjectByType<ExhibitKeys>().Cue(n);
        static void Check(string what, bool ok) { if (!ok) fails++; Debug.Log($"{Tag}{(ok ? "○" : "✕")} {what}"); }
        static void Next() { step++; t0 = EditorApplication.timeSinceStartup; }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || t0 == 0) return;
            double t = EditorApplication.timeSinceStartup - t0;
            if (entry == null) entry = Object.FindFirstObjectByType<EntryScreens>();
            if (link == null) link = Object.FindFirstObjectByType<LessonLiveKit>();
            if (entry == null || link == null) { if (t > 20) Finish("화면을 못 찾음", 1); return; }
            switch (step)
            {
                case 0: if (t < 4) return;
                    // 시험 창이 뒤에 있어도 흉내 낸 키를 받게 (이 실행 동안만)
                    UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
                    UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                    Shot("exh_01_first"); Next(); break;
                case 1: if (t < .5) return; Root.Q<TextField>("room-code").value = "121718"; Next(); break;
                case 2: if (t < .7) return; Shot("exh_02_code"); Next(); break;
                case 3: if (t < .5) return; Click("code-next"); Next(); break;
                case 4: if (t < 2) return; Shot("exh_03_connect"); Next(); break;
                case 5: if (t < .5) return; entry.ShowScreen("calib"); step = 110; t0 = EditorApplication.timeSinceStartup; break;
                case 110: if (t < 4) return; Debug.Log(Tag + "위치 맞추기 단추: " + Root.Q<Button>("calib-reuse")?.text); Shot("exh_calib"); step = 112; t0 = EditorApplication.timeSinceStartup; break;
                case 112: if (t < .5) return; entry.ShowScreen("connect"); step = 111; t0 = EditorApplication.timeSinceStartup; break;
                case 111: if (t < 1) return; Click("skip-phones"); step = 6; t0 = EditorApplication.timeSinceStartup; break;
                case 6: if (t < 2) return; Shot("exh_04_preview"); Next(); break;
                case 7: if (t < .5) return; Click("enter-lesson"); Next(); break;
                case 8: if (!link.IsConnected || link.PoseRecv == 0) { if (t > 20) { Shot("exh_05_fail"); Finish("강사 자세가 안 옴", 1); } return; }
                    Debug.Log($"{Tag}입장 → 첫 자세 {t:0.0}초");
                    // 카메라 대신: 폰 녹화를 틀어 "앞에 선 수강생"으로 쓴다 (실시간과 같은 3D 계산)
                    stage = Object.FindFirstObjectByType<LessonStage>(); link.sendPose = true;
                    Debug.Log(Tag + "수강생 = 폰 녹화 " + stage.UseReplay()); Click("view-side"); Next(); break;
                case 9: if (t < 3) return; Shot("exh_05_lesson"); recv0 = link.PoseRecv; Next(); break;
                case 10: if (t < 5) return; Debug.Log($"{Tag}5초 동안 {(link.PoseRecv - recv0) / t:0.0}fps · 화면 {1f / Time.smoothDeltaTime:0}fps"); Key(3); Next(); break;   // 체크포인트가 없을 때 3 → 안내만
                case 11: if (t < 1.5) return; Check("체크포인트 없이 3 = 안 열림", !R.IsViewing); Key(1); Next(); break;
                case 12: if (t < 1.6) return; Shot("exh_06_wave"); Next(); break;
                case 13: if (t < 3) return; Key(2); Next(); break;
                case 14: if (!R.IsMarking) { if (t > 8) Finish("강사 녹화가 시작 안 됨", 1); return; } Debug.Log($"{Tag}Option 2 → 녹화 시작 {t:0.0}초"); Next(); break;
                case 15: if (t < 8) return; Shot("exh_07_record"); Check("녹화 중 음악", stage.Music != null && stage.Music.IsPlaying); Next(); break;
                case 16: if (R.IsMarking) { if (t > 40) Finish("녹화가 안 끝남", 1); return; } Check($"체크포인트 저장 {(R.Checkpoints.Count > 0 ? R.Checkpoints[0].Length : 0):0.0}초", R.Checkpoints.Count == 1); Next(); break;
                case 17: if (t < 2) return; Key(3); Next(); break;
                case 18: if (t < 10) return; Shot("exh_08_follow"); Check("3-1 따라 추기: 강사 = 녹화 · 수강생 = 실시간", R.IsViewing && R.Playing && stage.peerAvatar.IsRecorded && !stage.myAvatar.IsRecorded); Check("따라 출 때 음악", stage.Music.IsPlaying); Key(3); Next(); break;
                case 19: if (t < 3.5) return; Shot("exh_09_turn"); Check($"3-2 돌리기 {stage.Orbit.YawFromStart:0}도 · 멈춤", R.IsViewing && !R.Playing && Mathf.Abs(stage.Orbit.YawFromStart) > 80); Key(3); Next(); break;
                case 20: if (t < 5) return;
                    stage.JointPosition(false, Object.FindFirstObjectByType<ExhibitKeys>().LastJoint, out Vector3 jw); Vector3 vp = stage.viewCamera.WorldToViewportPoint(jw);
                    Check($"짚은 관절이 화면 안 ({vp.x:0.00}, {vp.y:0.00})", vp.z > 0 && vp.x > .1f && vp.x < .9f && vp.y > .1f && vp.y < .9f); Shot("exh_10_point"); Check($"3-3 짚기: 관절 {Object.FindFirstObjectByType<ExhibitKeys>().LastJoint} · 가장 다른 뼈 {(R.WorstLimb() >= 0 ? LessonRecord.BoneNames[R.WorstLimb()] : "없음")} · 확대 {stage.Orbit.DistanceRatio:0.00}", stage.Orbit.DistanceRatio < 0.6f && R.WorstLimb() >= 0); Key(3); Next(); break;
                case 21: if (t < 6) return; Shot("exh_11_slow"); Check($"0.5배는 5초부터 (지금 {R.Position:F1}초)", R.Position > 5f && R.Position < 9.5f); Check($"3-4 0.5배 · 시도 {R.Attempt}", R.Playing && Mathf.Abs(R.Speed - .5f) < .01f && R.Attempt == 2 && Mathf.Abs(stage.Orbit.YawFromStart) < 2); Debug.Log($"{Tag}막대 {stage.DiffBarsShown}개 · 창이 앞에 있음 {Application.isFocused}"); Alt5(true); step = 210; t0 = EditorApplication.timeSinceStartup; break;
                case 210: if (t < .3) return; Alt5(false); if (t < 1.2) return; Check($"Alt+5 = 표시 끔 (막대 {stage.DiffBarsShown}개 · 다른 곳 {R.DiffCount}곳은 계속 셈)", !stage.showDiffMarks && stage.DiffBarsShown == 0); Shot("exh_11_marks_off"); Key(3); step = 22; t0 = EditorApplication.timeSinceStartup; break;
                case 22: if (t < 28.5) return; Check($"끝난 뒤 분홍 표시도 꺼짐 (막대 {stage.DiffBarsShown}개)", R.ShowHeat && stage.DiffBarsShown == 0); Alt5(true); step = 220; t0 = EditorApplication.timeSinceStartup; break;
                case 220: if (t < .3) return; Alt5(false); if (t < 1.2) return; Check($"Alt+5 다시 = 표시 켬 (막대 {stage.DiffBarsShown}개)", stage.showDiffMarks && stage.DiffBarsShown > 0); Check($"3-5 1배로 끝까지 · 시도 {R.Attempt}", R.AttemptDone && R.Attempt == 3 && Mathf.Abs(R.Speed - 1f) < .01f); Shot("exh_12_end"); Key(3); step = 23; t0 = EditorApplication.timeSinceStartup; break;
                case 23: if (t < 3.5) return; Check($"끝난 뒤 3 = 다시 돌리기 (자리 {R.Position:0.0}초)", !R.Playing && R.Position < R.LoopTo - 5 && Mathf.Abs(stage.Orbit.YawFromStart) > 80); Key(4); Next(); break;
                case 24: if (t < 2) return; Check("4 = 실시간", !R.IsViewing); Shot("exh_13_live"); Next(); break;
                case 25: if (t < .5) return; Check("임시 기록 있음", Directory.Exists(Touching.App.Server.ExhibitMode.TempLesson)); Click("leave"); Click("back"); Next(); break;
                case 26: if (t < 2) return; Check("나가면 임시 기록 지움", !Directory.Exists(Touching.App.Server.ExhibitMode.TempLesson));
                    Check("나간 뒤 빈 초대 코드", entry.Current == "code" && !link.IsInRoom && Root.Q<TextField>("room-code").value == ""); Finish(fails == 0 ? "통과" : $"실패 {fails}개", fails == 0 ? 0 : 1); break;
            }
        }

        static void Finish(string result, int code)
        {
            Debug.Log(Tag + result);
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(code);
        }
    }
}
