// 손바닥 방향 확인 (12/17): 보정용 녹화를 앱의 3D 계산에 그대로 흘려 손 값을 CSV로 남긴다. 예전 방식 · 새 방식 두 번.
// Unity를 닫고: <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.HandCheck.Run -hcOut <폴더> -hcFiles "a.tmr;b.tmr" -logFile ...
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Touching.Core;
using Touching.Triangulate;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class HandCheck
    {
        const string KeyOn = "Touching.HandCheck.On";
        static double began;

        static string Arg(string n, string d) { var a = Environment.GetCommandLineArgs(); for (int k = 0; k < a.Length - 1; k++) if (a[k] == n) return a[k + 1]; return d; }

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            began = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { if (EditorApplication.timeSinceStartup - began > 120) EditorApplication.Exit(2); return; }
            EditorApplication.update -= Tick;
            SessionState.EraseBool(KeyOn);
            int code = 0;
            PalmRoll.Outside = float.Parse(Arg("-hcOutside", "0.5"), CultureInfo.InvariantCulture);
            try { foreach (var f in Arg("-hcFiles", "").Split(';')) { One(f, false); One(f, true); } }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void One(string file, bool vote)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var go = new GameObject("hand");
            var m = PhoneMocap.AddTo(go, null);
            m.enabled = false; m.palmVote = vote;
            var T = typeof(PhoneMocap);
            T.GetMethod("LoadCamerasFrom", any).Invoke(m, new object[] { Path.ChangeExtension(file, ".cameras.json") });
            var bundler = (FrameBundler)T.GetField("bundler", any).GetValue(m);
            var solve = T.GetMethod("Solve", any);
            bundler.Reset();
            var csv = new StringBuilder();
            m.OnPose += f =>
            {
                csv.Append(f.Time.ToString("F4", CultureInfo.InvariantCulture)).Append(',').Append(f.HandMask);
                foreach (var v in f.Hands) csv.Append(',').Append(v.ToString("F4", CultureInfo.InvariantCulture));
                foreach (var v in f.Xyz) csv.Append(',').Append(v.ToString("F4", CultureInfo.InvariantCulture));
                csv.Append('\n');
            };
            int n = 0;
            var watch = new System.Diagnostics.Stopwatch();
            var read = (IEnumerable<Frame2D>)typeof(CalibrationView).GetMethod("Frames", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { file, new Frame2D() });
            foreach (var f in read)
            {
                bundler.Push(f);
                int guard = 0;
                while (guard++ < 4 && bundler.Next(f.Time, out double time, out int cams))
                    if (cams >= 2) { watch.Start(); solve.Invoke(m, new object[] { time }); watch.Stop(); n++; }
            }
            string o = Path.Combine(Arg("-hcOut", "."), Path.GetFileName(file).Substring(4, 15) + (vote ? "_new" : "_old") + ".csv");
            File.WriteAllText(o, csv.ToString());
            Debug.Log($"[손 확인] {Path.GetFileName(o)} · {n}칸 · 한 칸 계산 {watch.Elapsed.TotalMilliseconds / Math.Max(1, n):F2}ms");
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
