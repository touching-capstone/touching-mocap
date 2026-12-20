// 12/10 화면 녹화의 강사 캐릭터만 어깨를 고쳐 다시 그리기 (데모 영상용, 개발 도구). 투명 배경 PNG로 뽑고, 원본에 끼우는 건 파이썬이 한다.
// Unity를 닫고: <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.ShoulderRender.Run -srLesson <수업 폴더> -srFrom 90 -srStart 100 -srEnd 125 -srSize 3000x1540 -srOut <폴더> -srGain 1.2,0 -logFile ...
using System;
using System.Globalization;
using System.IO;
using Touching.Core;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class ShoulderRender
    {
        const string KeyOn = "Touching.ShoulderRender.On";
        const int Fps = 60;
        static LessonStage stage;
        static PoseTrack track;
        static readonly PoseFrame frame = new PoseFrame();
        static Texture2D tex;
        static string outDir;
        static float from, start, end;
        static int W, H, cropW, i = -1, wait, saved;
        static ushort seq;
        static double began;

        static string Arg(string n, string d) { var a = Environment.GetCommandLineArgs(); for (int k = 0; k < a.Length - 1; k++) if (a[k] == n) return a[k + 1]; return d; }
        static float F(string n, string d) => float.Parse(Arg(n, d), CultureInfo.InvariantCulture);

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Desktop.unity");
            // 조명 · 렌더 설정은 앱과 같게 쓰고, 화면 · 수신기 같은 앱 코드는 끈다
            foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
                if (r.GetComponentInChildren<Light>() == null) r.SetActive(false);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            began = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        }

        static void Setup()
        {
            from = F("-srFrom", "90"); start = F("-srStart", "100"); end = F("-srEnd", "125");
            var wh = Arg("-srSize", "3000x1540").Split('x'); W = int.Parse(wh[0]); H = int.Parse(wh[1]);
            outDir = Arg("-srOut", ""); Directory.CreateDirectory(outDir);
            using (var fs = File.OpenRead(Path.Combine(Arg("-srLesson", ""), Arg("-srTrack", "me.tpl")))) track = PoseLogReader.Read(fs, from - 1f, end + 2f);
            Time.captureFramerate = Fps;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Touching/Engine/View/LessonStage.prefab");
            var go = UnityEngine.Object.Instantiate(prefab, new Vector3(100f, 0f, 0f), Quaternion.identity);
            stage = go.GetComponent<LessonStage>();
            stage.keepInPlace = true; stage.fixedCamera = false; stage.floorMarks = false;   // 12/10 그날 설정
            stage.background = new Color(0f, 0f, 0f, 0f);
        }

        // 원본에서 읽은 빨간 표시: 한 줄 = "시각 뼈비트" (그 시각부터). 관절이 화면 어디에 보이는지는 joints.csv로 남긴다 (파이썬이 원본과 맞춰 본다)
        static readonly System.Collections.Generic.List<(float t, int mask)> marks = new System.Collections.Generic.List<(float, int)>();
        static readonly System.Text.StringBuilder csv = new System.Text.StringBuilder();
        static System.Reflection.MethodInfo M(string n) => typeof(LessonStage).GetMethod(n, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        static System.Reflection.MethodInfo jointPos, bar, toward;

        static bool Joint(int j, out Vector3 w) { var a = new object[] { false, j, null }; bool ok = (bool)jointPos.Invoke(stage, a); w = ok ? (Vector3)a[2] : Vector3.zero; return ok; }

        static void Marks(float t)
        {
            csv.Append(t.ToString("F4", CultureInfo.InvariantCulture));
            for (int j = 0; j < Joints17.Count; j++)
            {
                Vector3 v = Joint(j, out Vector3 w) ? stage.viewCamera.WorldToViewportPoint(w) : new Vector3(-1f, -1f, 0f);
                csv.Append(FormattableString.Invariant($",{v.x * cropW:F1},{(1f - v.y) * H:F1}"));
            }
            for (int k = 0; k < PoseCompare.Bones; k++)   // 빨간 막대가 실제로 그려질 자리 (카메라 쪽으로 띄운 뒤)
            {
                bool torso = k == 0 || k == 1 || k == 2 || k == 3 || k == 6 || k == 9 || k == 12;
                float lift = torso ? stage.diffLiftTorso : stage.diffLiftLimb;
                foreach (int j in new[] { PoseCompare.BoneA[k], PoseCompare.BoneB[k] })
                {
                    Vector3 v = Joint(j, out Vector3 w) ? stage.viewCamera.WorldToViewportPoint((Vector3)toward.Invoke(stage, new object[] { w, lift })) : new Vector3(-1f, -1f, 0f);
                    csv.Append(FormattableString.Invariant($",{v.x * cropW:F1},{(1f - v.y) * H:F1}"));
                }
            }
            csv.Append('\n');
            int mask = 0;
            foreach (var m in marks) { if (m.t > t + 1e-4f) break; mask = m.mask; }
            for (int k = 0; k < PoseCompare.Bones; k++)
                if ((mask & (1 << k)) != 0 && Joint(PoseCompare.BoneA[k], out Vector3 a) && Joint(PoseCompare.BoneB[k], out Vector3 b))
                {
                    bool torso = k == 0 || k == 1 || k == 2 || k == 3 || k == 6 || k == 9 || k == 12;
                    float lift = torso ? stage.diffLiftTorso : stage.diffLiftLimb;
                    bar.Invoke(stage, new object[] { toward.Invoke(stage, new object[] { a, lift }), toward.Invoke(stage, new object[] { b, lift }), stage.diffRadius, stage.diffColor });
                }
        }

        // 핀 자리에서 멈췄을 때의 흰 막대 (옮기기 전 자리). -srBefore "시작:끝:그 동작의 시각:관절,관절;…" — LessonStage.DrawBefore와 같은 계산
        static readonly System.Collections.Generic.List<(float a, float b, float at, int[] js)> befores = new System.Collections.Generic.List<(float, float, float, int[])>();
        static readonly PoseFrame beforeFrame = new PoseFrame();

        static void Before(float t)
        {
            foreach (var w in befores)
            {
                if (t < w.a || t >= w.b || !beforeTrack.Sample(w.at, beforeFrame)) continue;
                float[] x = beforeFrame.Xyz; var done = new Vector3?[Joints17.Count];
                foreach (int j in w.js)
                {
                    int p = Joints17.Parent[j];
                    if (!Joint(p, out Vector3 pNow) || !Joint(j, out Vector3 cNow)) continue;
                    Vector3 f = done[p] ?? pNow;
                    var d = new Vector3(-(x[j * 3] - x[p * 3]), x[j * 3 + 1] - x[p * 3 + 1], -(x[j * 3 + 2] - x[p * 3 + 2]));   // 거울
                    Vector3 to = f + d.normalized * (cNow - pNow).magnitude; done[j] = to;
                    bar.Invoke(stage, new object[] { f, to, stage.beforeRadius, stage.beforeColor });
                    M("Dot").Invoke(stage, new object[] { to, stage.beforeRadius * 3f, stage.beforeColor });
                }
            }
        }
        static PoseTrack beforeTrack;

        static void Configure()
        {
            string bf = Arg("-srBefore", "");
            if (bf != "")
            {
                foreach (var l in bf.Split(';')) { var q = l.Split(':'); befores.Add((float.Parse(q[0], CultureInfo.InvariantCulture), float.Parse(q[1], CultureInfo.InvariantCulture), float.Parse(q[2], CultureInfo.InvariantCulture), Array.ConvertAll(q[3].Split(','), int.Parse))); }
                using (var fs = File.OpenRead(Path.Combine(Arg("-srLesson", ""), Arg("-srTrack", "me.tpl")))) beforeTrack = PoseLogReader.Read(fs, befores[0].at - 2f, befores[0].at + 2f);
            }
            jointPos = M("JointPosition"); bar = M("Bar"); toward = M("TowardCamera");
            string mf = Arg("-srMarks", "");
            if (mf != "") foreach (var l in File.ReadAllLines(mf)) { var q = l.Split(' '); if (q.Length == 2) marks.Add((float.Parse(q[0], CultureInfo.InvariantCulture), int.Parse(q[1]))); }
            int pt = int.Parse(Arg("-srPoint", "-1"));
            stage.UseNothing();
            int ch = int.Parse(Arg("-srChar", "1")); stage.SetCharacters(ch, ch);   // 0 = 남, 1 = 여
            stage.myAvatar.mirror = true; stage.myAvatar.character.Recenter();
            stage.SetRole(Arg("-srRole", "teacher") == "teacher");
            stage.Resize(W, H);
            bool mine = Arg("-srView", "side") == "mine";   // mine = 입장 미리보기처럼 나 혼자 칸 전체
            stage.SetView(mine ? LessonStage.View.MineOnly : LessonStage.View.SideBySide);
            cropW = mine ? W : W / 2;
            var c = stage.myAvatar.character;
            c.shoulderGain = F("-srGain", "0"); c.shoulderUpMax = F("-srUpMax", "25"); c.shoulderDownMax = 10f; c.shoulderDead = 0.012f;
            c.shoulderDrop = F("-srDrop", "0"); c.shoulderRhythm = F("-srRhythm", "0");
            c.bodyCollide = Arg("-srCollide", "1") != "0";   // 0 = 몸 뚫림 막기 끄기 (예전 그림과 맞춰 볼 때)
            if (pt >= 0) stage.Point(false, pt);
            tex = new Texture2D(cropW, H, TextureFormat.RGBA32, false);
            Debug.Log($"[어깨 렌더] {stage.CharacterName} · 거울 {stage.myAvatar.mirror} · 자세 {track.Count}칸 · gain {c.shoulderGain}");
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup - began > 3600) { Debug.LogError("[어깨 렌더] 시간 초과"); Quit(2); return; }
            if (!EditorApplication.isPlaying) return;
            if (stage == null) { Setup(); wait = Time.frameCount + 10; return; }
            if (Time.frameCount < wait) return;
            if (i < 0) { Configure(); i = 0; wait = Time.frameCount + 5; return; }
            if (Time.frameCount == last) return;
            last = Time.frameCount;
            float t = from + i / (float)Fps;                       // 앞 장에서 넣은 자세가 지금 캐릭터에 들어가 있다
            if (i > 0 && t - 1f / Fps >= start) Save(t - 1f / Fps);
            if (t > end) { File.WriteAllText(Path.Combine(outDir, "joints.csv"), csv.ToString()); Debug.Log($"[어깨 렌더] 끝 {saved}장 → {outDir}"); Quit(0); return; }
            track.Sample(t, frame); frame.Seq = ++seq; frame.Time = t;
            stage.myAvatar.Push(frame);
            i++;
        }
        static int last = -1;

        static void Save(float t)
        {
            var cam = stage.viewCamera;
            Marks(t); Before(t);
            cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = stage.Texture;
            tex.ReadPixels(new Rect(0, 0, cropW, H), 0, 0); RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(outDir, $"{saved:00000}.png"), tex.EncodeToPNG());
            saved++;
        }

        static void Quit(int code)
        {
            EditorApplication.update -= Tick; SessionState.SetBool(KeyOn, false); EditorApplication.Exit(code);
        }
    }
}
