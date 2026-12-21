// 멈춤 · 되감기 · 느리게(#166) + 가리키기 · 레슨 신호(#70) 자동 확인 (개발 도구, Unity 창 없이): 3D 무대에 가짜 동작을 넣고 순서대로 눌러 보며 숫자를 로그에 남긴다
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.StageHistoryCheck.Run -logFile data/results/history_check.log
//   로그에서 "[기록 확인]" 줄을 본다. 마지막 줄이 "통과"면 종료 코드 0, 아니면 1
using System.Collections.Generic;
using Touching.Core;
using Touching.Remote;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class StageHistoryCheck
    {
        const string KeyOn = "Touching.StageHistoryCheck.On";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        static LessonStage stage, other;      // other = 신호를 받는 쪽(상대 노트북 흉내)
        static readonly LessonSignal sig = new LessonSignal(), got = new LessonSignal();
        static readonly byte[] buf = new byte[LessonSignalCodec.Size];
        static int sent;
        static double t0;
        static int step;
        static readonly List<string> fails = new List<string>();
        static float[] frozen;
        static ushort seqAtPause;
        static float behindAtSlow;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Sandbox_B.unity");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) Spawn(); };
        }

        static void Spawn()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            if (prefab == null) { Debug.LogError("[기록 확인] 무대 프리팹이 없음"); Finish(); return; }
            var go = Object.Instantiate(prefab, new Vector3(300f, 0f, 0f), Quaternion.identity);
            stage = go.GetComponent<LessonStage>();
            other = Object.Instantiate(prefab, new Vector3(340f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            foreach (var a in new[] { stage.myAvatar, stage.peerAvatar, other.myAvatar, other.peerAvatar })
            {
                var fake = new GameObject("가짜 동작 (기록 확인)").AddComponent<FakePoseSource>();
                fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;
                fake.target = a;
            }
            t0 = EditorApplication.timeSinceStartup;
        }

        static float T => (float)(EditorApplication.timeSinceStartup - t0);

        // 손 값 (결정 0021): 형식 2판 왕복 · 옛 패킷 거절 · 133점에서 손바닥 방향과 주먹 계산
        static void HandChecks(RemoteAvatar me)
        {
            var a = new PoseFrame();
            for (int i = 0; i < a.Hands.Length; i++) a.Hands[i] = 0.1f * (i + 1);
            a.SetHand(PoseFrame.LeftHand, true, false);
            a.SetHand(PoseFrame.RightHand, true, true);
            var bytes = PoseCodec.Encode(a);
            var b = new PoseFrame();
            bool ok = PoseCodec.TryDecode(bytes, bytes.Length, b) && b.HandMask == a.HandMask && b.HasHand(0) && !b.IsHandHeld(0) && b.IsHandHeld(1);
            for (int i = 0; i < a.Hands.Length; i++) ok &= b.Hands[i] == a.Hands[i];
            Check(ok && PoseCodec.Size == 346, $"손 값이 패킷을 거쳐도 그대로 ({PoseCodec.Size}바이트)");
            var old = new byte[222];
            System.Array.Copy(bytes, old, 222);
            old[1] = 1;
            Check(!PoseCodec.TryDecode(old, old.Length, b), "옛 형식(1판 222바이트) 패킷은 받지 않음");

            var cur = me.Shown;
            var d = new Vector3(cur.Hands[0], cur.Hands[1], cur.Hands[2]);
            var n = new Vector3(cur.Hands[3], cur.Hands[4], cur.Hands[5]);
            Check(cur.HasHand(0) && cur.HasHand(1) && Mathf.Abs(d.magnitude - 1f) < 0.05f && Mathf.Abs(n.magnitude - 1f) < 0.05f,
                $"가짜 동작의 손 값이 캐릭터까지 옴 (방향 길이 {d.magnitude:0.00} · {n.magnitude:0.00})");

            // 133점으로 만든 손: 사람 기준 왼쪽 = +x, 앞 = +z. 왼손을 들어 손바닥을 앞으로 → 엄지(검지 쪽)가 몸 쪽(-x)
            var names = new string[133];
            for (int i = 0; i < 133; i++) names[i] = "kp" + i;
            names[5] = "left_shoulder"; names[6] = "right_shoulder"; names[7] = "left_elbow"; names[8] = "right_elbow";
            names[9] = "left_wrist"; names[10] = "right_wrist"; names[11] = "left_hip"; names[12] = "right_hip";
            var L = Touching.Retarget.MocapJoints.Layout.FromNames(names);
            var xyz = new float[133 * 3];
            for (int i = 0; i < xyz.Length; i++) xyz[i] = float.NaN;
            var into = new float[PoseFrame.HandFloats * 2];
            for (int side = 0; side < 2; side++)
            {
                float sx = side == 0 ? 1f : -1f;         // 오른손은 좌우로 뒤집은 모양
                int h = side == 0 ? 91 : 112;
                var wrist = new Vector3(0.4f * sx, 1.5f, 0f);
                Put(xyz, side == 0 ? 7 : 8, wrist + Vector3.down * 0.25f);
                for (int pass = 0; pass < 2; pass++)     // 0 = 편 손, 1 = 주먹
                {
                    Put(xyz, h, wrist);
                    for (int f = 0; f < 4; f++)
                    {
                        var root = wrist + new Vector3((-0.03f + 0.02f * f) * sx, 0.08f, 0f);
                        Put(xyz, h + 5 + f * 4, root);
                        if (pass == 0) for (int k = 1; k < 4; k++) Put(xyz, h + 5 + f * 4 + k, root + Vector3.up * 0.025f * k);
                        else
                        {
                            // 쥔 손가락: 위 → 앞(손바닥 쪽) → 아래로 말린다
                            Put(xyz, h + 6 + f * 4, root + new Vector3(0, 0.005f, 0.025f));
                            Put(xyz, h + 7 + f * 4, root + new Vector3(0, -0.015f, 0.035f));
                            Put(xyz, h + 8 + f * 4, root + new Vector3(0, -0.02f, 0.012f));
                        }
                    }
                    bool got = Touching.Retarget.MocapJoints.Hand(L, xyz, side == 1, into, side * PoseFrame.HandFloats);
                    int o = side * PoseFrame.HandFloats;
                    string who = side == 0 ? "왼손" : "오른손";
                    if (pass == 0) Check(got && into[o + 1] > 0.95f && into[o + 5] > 0.95f && into[o + 6] < 0.05f,
                        $"133점 → {who}: 손가락 위 · 손바닥 앞 · 편 손 (위 {into[o + 1]:0.00} · 앞 {into[o + 5]:0.00} · 주먹 {into[o + 6]:0.00})");
                    else Check(got && into[o + 5] > 0.95f && into[o + 6] > 0.95f, $"133점 → {who}: 쥐면 주먹 {into[o + 6]:0.00}");
                }
            }
            Put(xyz, 91 + 17, new Vector3(0.4f, 1.9f, 0f));   // 새끼 뿌리가 손목에서 40cm = 잘못 잡은 점
            Check(!Touching.Retarget.MocapJoints.Hand(L, xyz, false, into, 0), "사람 손 크기가 아니면 손 값을 내지 않음");
        }

        static void Put(float[] xyz, int k, Vector3 v) { xyz[k * 3] = v.x; xyz[k * 3 + 1] = v.y; xyz[k * 3 + 2] = v.z; }

        static void Check(bool ok, string what)
        {
            Debug.Log("[기록 확인] " + (ok ? "OK   " : "실패 ") + what);
            if (!ok) fails.Add(what);
        }

        static float Diff(float[] a, float[] b)
        {
            float m = 0f;
            for (int i = 0; i < a.Length; i++) m = Mathf.Max(m, Mathf.Abs(a[i] - b[i]));
            return m;
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || stage == null) return;
            if (T > 60f) { Check(false, "시간 초과"); Finish(); return; }
            var me = stage.myAvatar; var peer = stage.peerAvatar;
            // 레슨 신호: 매 프레임 물어보고, 보낼 것이 있으면 바이트로 바꿨다가 풀어서 받는 쪽에 넣는다 (LiveKit 자리)
            if (stage.PollSignal(sig))
            {
                LessonSignalCodec.Encode(sig, buf);
                if (LessonSignalCodec.TryDecode(buf, buf.Length, got)) { other.ApplySignal(got); sent++; }
            }
            switch (step)
            {
                case 0:   // 6초 쌓기
                    if (T < 6f) return;
                    Check(stage.IsLive && stage.HistorySeconds > 4f, $"쌓임: 기록 {stage.HistorySeconds:0.0}초 (6초 동안)");
                    Check(stage.Pause() && stage.IsPaused && !stage.IsLive, "멈춤");
                    frozen = (float[])me.Shown.Xyz.Clone(); seqAtPause = me.Current.Seq;
                    step = 1; t0 = EditorApplication.timeSinceStartup; return;
                case 1:   // 2초 멈춰 둠: 보이는 자세는 그대로, 보낼 자세(Current)는 계속 흐름, 기록 길이는 그대로
                    if (T < 2f) return;
                    Check(Diff(frozen, me.Shown.Xyz) < 1e-6f, "멈춘 동안 보이는 자세가 그대로");
                    Check(me.Current.Seq != seqAtPause, $"멈춘 동안에도 보낼 자세는 흐름 (Seq {seqAtPause} → {me.Current.Seq})");
                    Check(me.IsConnected && peer.IsConnected, "멈춘 동안 연결 상태 유지");
                    Check(stage.Rewind(3f) && Mathf.Abs(stage.Behind - 3f) < 0.05f, $"3초 되감기 → {stage.Behind:0.00}초 전");
                    Check(Mathf.Abs(peer.Behind - me.Behind) < 0.05f, $"상대도 같은 자리 (나 {me.Behind:0.00} · 상대 {peer.Behind:0.00})");
                    Check(Diff(frozen, me.Shown.Xyz) > 0.01f, "되감으니 자세가 달라짐");
                    step = 10; return;
                case 10:  // 한 프레임 뒤: 받는 쪽도 같은 자리에 멈춰 있어야 한다
                    Check(other.IsPaused && Mathf.Abs(other.Behind - stage.Behind) < 0.05f, $"신호: 받는 쪽도 멈춤 · 같은 자리 (보낸 쪽 {stage.Behind:0.00} · 받는 쪽 {other.Behind:0.00}초 전)");
                    stage.Point(true, Joints17.LWrist);
                    step = 11; return;
                case 11:
                    Check(other.IsPointing && !other.PointOnPeer && other.PointJoint == Joints17.LWrist, "신호: 강사가 '상대의 왼손목'을 가리키면 받는 쪽은 '내 왼손목'");
                    {
                        bool has = stage.JointPosition(false, Joints17.RKnee, out Vector3 w);
                        Vector3 v = stage.viewCamera.WorldToViewportPoint(w);
                        var vp = stage.Orbit.viewport;
                        var screen = new Vector2((vp.x + v.x * vp.width) * Screen.width, (vp.y + v.y * vp.height) * Screen.height);
                        bool hit = stage.PickJoint(screen, out bool onPeer, out int joint);
                        Check(has && hit && joint == Joints17.RKnee, $"누른 자리에서 관절 고르기: 오른무릎 자리 → {(hit ? Joints17.Names[joint] : "없음")}{(onPeer ? " (상대)" : " (나)")}");
                        Check(!stage.PickJoint(new Vector2(2f, 2f), out _, out _), "빈 곳을 누르면 고르지 않음");
                    }
                    stage.ClearPoint();
                    Check(stage.Play(0.5f) && !stage.IsPaused, "느리게 재생 (0.5배)");
                    behindAtSlow = stage.Behind;
                    step = 2; t0 = EditorApplication.timeSinceStartup; return;
                case 2:   // 느리게 2초: 기록은 2초 늘고 보는 자리는 1초 감 → 1초 더 밀림
                    if (T < 2f) return;
                    Check(Mathf.Abs(stage.Behind - (behindAtSlow + 1f)) < 0.2f, $"느리게 2초 → {behindAtSlow:0.00} → {stage.Behind:0.00}초 전 (1초쯤 더 밀려야 함)");
                    Check(stage.Play(2f), "2배로 따라잡기");
                    step = 3; t0 = EditorApplication.timeSinceStartup; return;
                case 3:   // 2배: 4초 밀린 것을 4초쯤에 따라잡고 스스로 실시간
                    if (!stage.IsLive && T < 8f) return;
                    Check(stage.IsLive, $"따라잡으면 스스로 실시간 ({T:0.0}초 걸림)");
                    stage.SeekBehind(1f);
                    Check(stage.IsPaused && Mathf.Abs(stage.Behind - 1f) < 0.05f, "실시간에서 1초 앞으로 가면 멈춘 채");
                    stage.GoLive();
                    step = 4; t0 = EditorApplication.timeSinceStartup; return;
                case 4:
                    if (T < 0.5f) return;
                    Check(stage.IsLive && Diff(me.Shown.Xyz, me.Current.Xyz) < 1e-6f, "실시간 단추 → 최신 자세");
                    Check(other.IsLive && !other.IsPointing, "신호: 받는 쪽도 실시간 · 가리키기 지워짐");
                    Check(sent >= 8 && sent < 120, $"신호 보낸 횟수 {sent}번 (바뀔 때 + 0.5초마다, 매 프레임 아님)");
                    {
                        var junk = new byte[LessonSignalCodec.Size];
                        Check(!LessonSignalCodec.TryDecode(PoseCodec.Encode(new PoseFrame()), PoseCodec.Size, got) && !LessonSignalCodec.TryDecode(junk, junk.Length, got)
                              && !PoseCodec.TryDecode(buf, buf.Length, new PoseFrame()), "자세 패킷과 레슨 신호는 서로 받지 않음");
                    }
                    // 시점 (레슨 신호 4판, 12/14): 강사가 돌리고 확대하면 받는 쪽도 따라간다
                    stage.Orbit.Rotate(100f, 0f);
                    stage.Orbit.Zoom(4f);
                    step = 5; t0 = EditorApplication.timeSinceStartup; return;
                case 5:
                    if (T < 0.3f) return;
                    {
                        var a = stage.Orbit; var b = other.Orbit;
                        Check(b != null && Mathf.Abs(Mathf.DeltaAngle(a.YawFromStart, b.YawFromStart)) < 1f && Mathf.Abs(a.DistanceRatio - b.DistanceRatio) < 0.02f && Mathf.Abs(a.YawFromStart) > 30f,
                            $"시점: 강사가 {a.YawFromStart:0}° 돌리고 거리 {a.DistanceRatio:0.00}배 → 받는 쪽 {b?.YawFromStart:0}° · {b?.DistanceRatio:0.00}배");
                        b.Rotate(-50f, 0f);   // 받는 쪽이 스스로 돌린 것은 강사가 다시 바꿀 때까지 그대로
                    }
                    step = 6; t0 = EditorApplication.timeSinceStartup; return;
                case 6:
                    if (T < 1.2f) return;   // 0.5초마다 다시 보내는 신호가 두 번 넘게 와도
                    Check(Mathf.Abs(Mathf.DeltaAngle(stage.Orbit.YawFromStart, other.Orbit.YawFromStart)) > 20f, "시점: 강사가 그대로면 받는 쪽이 돌린 것은 되돌리지 않음");
                    HandChecks(me);
                    Debug.Log(fails.Count == 0 ? "[기록 확인] 통과" : "[기록 확인] 실패 " + fails.Count + "개: " + string.Join(" / ", fails));
                    Finish(); return;
            }
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(fails.Count == 0 && step == 6 ? 0 : 1);
        }
    }
}
