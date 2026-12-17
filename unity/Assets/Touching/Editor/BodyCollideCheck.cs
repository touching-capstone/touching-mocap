// 팔이 몸통을 뚫는지 확인 (12/17): 녹화에서 뽑은 자세 CSV(시각, 손 있음, 손 14, 관절 51)를 캐릭터에 넣고,
// 밀어내기를 끈 것 · 켠 것에서 아래팔 · 손의 겉면 점이 진짜 몸통 메시 안에 있는지 센다 (밀어낼 때 쓰는 타원과 다른 방법으로 잰다).
// <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.BodyCollideCheck.Run -bcFiles "a.csv;b.csv" [-bcShot <폴더>] -logFile ...
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Touching.Retarget;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class BodyCollideCheck
    {
        const string KeyOn = "Touching.BodyCollideCheck.On", Tag = "[몸통 확인] ";
        static string Arg(string n, string d) { var a = Environment.GetCommandLineArgs(); for (int k = 0; k < a.Length - 1; k++) if (a[k] == n) return a[k + 1]; return d; }

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook() { if (SessionState.GetBool(KeyOn, false)) EditorApplication.update += Tick; }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            EditorApplication.update -= Tick; SessionState.EraseBool(KeyOn);
            int code = 0;
            try { foreach (var c in new[] { "Human_Women", "Human_Men" }) foreach (var f in Arg("-bcFiles", "").Split(';')) One(c, f); }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Feed(BodycheckRetargeter rt, string line, float[] pose, float[] hands)
        {
            var v = line.Split(',');
            for (int i = 0; i < 14; i++) hands[i] = float.Parse(v[2 + i], CultureInfo.InvariantCulture);
            for (int i = 0; i < 51; i++) pose[i] = float.Parse(v[16 + i], CultureInfo.InvariantCulture);
            rt.PushLive(pose); rt.PushHands(hands, byte.Parse(v[1])); rt.StepLive();
        }

        static void One(string who, string file)
        {
            var go = (GameObject)UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Touching/Engine/TestAssets/{who}.fbx"));
            var rt = go.AddComponent<BodycheckRetargeter>(); rt.enabled = false; rt.Init(); rt.smoothing = 0f; rt.handSmoothing = 0f;
            var an = go.GetComponent<Animator>();
            Debug.Log(Tag + who + " " + rt.Shell?.Describe());
            Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            var torsoBones = new HashSet<Transform> { B(HumanBodyBones.Hips), B(HumanBodyBones.Spine), B(HumanBodyBones.Chest), B(HumanBodyBones.UpperChest) };
            var armRoots = new[] { B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.RightLowerArm) };
            Transform lw = B(HumanBodyBones.LeftHand), rw = B(HumanBodyBones.RightHand), le = armRoots[0], re = armRoots[1];
            var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>();
            var tris = new List<int[]>(); var arms = new List<int[]>(); var baked = new List<Mesh>();
            foreach (var r in smrs)
            {
                var w = r.sharedMesh.boneWeights; var b = r.bones; var t = r.sharedMesh.triangles; var keep = new List<int>();
                bool Torso(int i) => !armRoots.Any(a => b[w[i].boneIndex0].IsChildOf(a)) && w[i].boneIndex0 >= 0;   // 몸통 + 나머지 몸 (구멍이 없어야 안팎을 가릴 수 있다)
                for (int i = 0; i < t.Length; i += 3) if (Torso(t[i]) && Torso(t[i + 1]) && Torso(t[i + 2])) { keep.Add(t[i]); keep.Add(t[i + 1]); keep.Add(t[i + 2]); }
                tris.Add(keep.ToArray());
                var av = Enumerable.Range(0, w.Length).Where(i => w[i].weight0 > 0.8f && armRoots.Any(a => b[w[i].boneIndex0].IsChildOf(a))).ToArray();
                int every = Mathf.Max(1, av.Length / 90);
                arms.Add(av.Where((_, i) => i % every == 0).ToArray()); baked.Add(new Mesh());
            }
            var weights = smrs.Select(r => r.sharedMesh.boneWeights).ToArray();
            var lines = File.ReadAllLines(file);
            var pose = new float[51]; var hands = new float[14];
            int n = 0; var bad = new int[2]; var inside = new long[2]; long total = 0; var worst = new float[2]; var deep = new int[2];
            var last = new Vector3[2, 2]; var jump = new int[2]; int moves = 0; float bend = 0; float maxBend = 0; var ms = new System.Diagnostics.Stopwatch();
            var V = new List<Vector3>();
            (float depth, int count) top = default; int topLine = -1, maxLine = -1;
            for (int k = 0; k < lines.Length; k++)
            {
                var v = lines[k].Split(','); if (v.Length < 67) continue;
                float F(int i) => float.Parse(v[i], CultureInfo.InvariantCulture);
                for (int i = 0; i < 14; i++) hands[i] = F(2 + i);
                for (int i = 0; i < 51; i++) pose[i] = F(16 + i);
                if (pose.Any(float.IsNaN)) continue;
                bool look = k % 20 == 0;
                Vector3 offL = default, offR = default;
                for (int on = 0; on < 2; on++)
                {
                    rt.bodyCollide = on == 1; rt.PushLive(pose); rt.PushHands(hands.Select(x => float.IsNaN(x) ? 0f : x).ToArray(), byte.Parse(v[1]));
                    if (on == 1) ms.Start(); rt.StepLive(); if (on == 1) ms.Stop();
                    Vector3 hp = B(HumanBodyBones.Hips).position, L = lw.position - hp, R = rw.position - hp;
                    if (on == 0) { offL = L; offR = R; } else { float m = Mathf.Max(Vector3.Distance(L, offL), Vector3.Distance(R, offR)); if (m > 0.001f) { moves++; bend += m; if (m > maxBend) { maxBend = m; maxLine = k; } } }
                    if (k > 0 && (Vector3.Distance(L, last[on, 0]) > 0.08f || Vector3.Distance(R, last[on, 1]) > 0.08f)) jump[on]++;
                    last[on, 0] = L; last[on, 1] = R;
                    if (!look) continue;
                    int c = 0; float d = 0;
                    for (int s = 0; s < smrs.Length; s++)
                    {
                        if (tris[s].Length == 0 || arms[s].Length == 0) continue;
                        smrs[s].BakeMesh(baked[s], true); baked[s].GetVertices(V);
                        if (on == 0) total += arms[s].Length;
                        foreach (int a in arms[s])
                        {
                            Vector3 q = V[a]; double om = 0; float near = 9f; int nearAt = 0;
                            var T = tris[s];
                            for (int i = 0; i < T.Length; i += 3)
                            {
                                Vector3 A = V[T[i]] - q, Bq = V[T[i + 1]] - q, C = V[T[i + 2]] - q;
                                float la = A.magnitude, lb = Bq.magnitude, lc = C.magnitude; if (la < near) { near = la; nearAt = T[i]; }
                                om += 2 * Math.Atan2(Vector3.Dot(A, Vector3.Cross(Bq, C)), la * lb * lc + Vector3.Dot(A, Bq) * lc + Vector3.Dot(Bq, C) * la + Vector3.Dot(C, A) * lb);
                            }
                            if (Math.Abs(om) > 4 * Math.PI * 0.6 && !smrs[s].bones[weights[s][nearAt].boneIndex0].IsChildOf(B(HumanBodyBones.Neck))) { c++; d = Mathf.Max(d, near * smrs[s].transform.lossyScale.x); }
                        }
                    }
                    inside[on] += c; if (c >= 3) bad[on]++; if (c >= 3 && d > 0.03f) deep[on]++; worst[on] = Mathf.Max(worst[on], d);
                    if (on == 0 && c > top.count) { top = (d, c); topLine = k; }
                }
                if (look) n++;
            }
            Debug.Log($"{Tag}{who} {Path.GetFileNameWithoutExtension(file)} · 본 자세 {n} · 뚫은 자세 {100f * bad[0] / n:0.0}% → {100f * bad[1] / n:0.0}% · 3cm 넘게 {100f * deep[0] / n:0.0}% → {100f * deep[1] / n:0.0}% · 안쪽 점 {100f * inside[0] / total:0.00}% → {100f * inside[1] / total:0.00}% · 손목 옮김 {100f * moves / lines.Length:0}% 평균 {100 * bend / Mathf.Max(1, moves):0.0}cm 최대 {100 * maxBend:0}cm · 한 칸 8cm 넘게 튐 {jump[0]} → {jump[1]} · 계산 {ms.Elapsed.TotalMilliseconds / lines.Length:0.000}ms · 가장 심한 줄 {topLine} · 가장 많이 옮긴 줄 {maxLine}");
            string shot = Arg("-bcShot", "");
            foreach (var (name, line) in new[] { ("top", topLine), ("max", maxLine) })
            if (shot != "" && line >= 0)
            {
                var v = lines[line].Split(',');
                for (int i = 0; i < 14; i++) hands[i] = float.Parse(v[2 + i], CultureInfo.InvariantCulture); for (int i = 0; i < 51; i++) pose[i] = float.Parse(v[16 + i], CultureInfo.InvariantCulture);
                var cam = Camera.main; var tex = new RenderTexture(600, 800, 24); cam.targetTexture = tex; cam.fieldOfView = 35;
                for (int on = 0; on < 2; on++)
                    for (int side = 0; side < 3; side++)
                    {
                        rt.bodyCollide = on == 1;
                        for (int q = Mathf.Max(0, line - 120); q <= line; q++) Feed(rt, lines[q], pose, hands);
                        // 한 프레임 안에서는 스킨 메시가 한 번만 갱신된다 → 지금 모양을 굳혀서 찍는다
                        var still = new List<GameObject>();
                        foreach (var r in smrs)
                        {
                            var m = new Mesh(); r.BakeMesh(m, true); r.enabled = false;
                            var g = new GameObject("still", typeof(MeshFilter), typeof(MeshRenderer)); still.Add(g);
                            g.GetComponent<MeshFilter>().sharedMesh = m; g.GetComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
                            g.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation); g.transform.localScale = r.transform.lossyScale;
                        }
                        Vector3 c = B(HumanBodyBones.Spine).position + Vector3.up * .15f, fw = Vector3.Cross(B(HumanBodyBones.RightUpperArm).position - B(HumanBodyBones.LeftUpperArm).position, Vector3.up).normalized;
                        cam.transform.position = c + Quaternion.AngleAxis(side == 0 ? 15 : side == 1 ? 75 : 195, Vector3.up) * fw * 2f; cam.transform.LookAt(c); cam.Render(); foreach (var g in still) UnityEngine.Object.DestroyImmediate(g);
                        RenderTexture.active = tex; var im = new Texture2D(600, 800, TextureFormat.RGB24, false); im.ReadPixels(new Rect(0, 0, 600, 800), 0, 0); RenderTexture.active = null;
                        File.WriteAllBytes(Path.Combine(shot, $"bc_{who}_{Path.GetFileNameWithoutExtension(file)}_{name}_{on}{side}.png"), im.EncodeToPNG());
                    }
                cam.targetTexture = null;
            }
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
