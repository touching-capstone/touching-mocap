// 막대 인형: Humanoid 캐릭터의 뼈 위치를 따라 원통(뼈)과 공(관절)을 그린다 (#128 인터뷰용 비교 영상)
//
// 캐릭터 하나(보이지 않게 꺼 둔 것)를 "움직임 주인"으로 두고, 그 뼈 위치만 읽어서 그물(Mesh) 하나로 그린다.
// → 다른 캐릭터와 똑같은 동작·같은 박자로 움직인다.
// 에디터에서 한 장씩 그릴 때는 Refresh()를 직접 부른다. Play 중에는 LateUpdate가 부른다.
using System.Collections.Generic;
using UnityEngine;

namespace Touching.Showcase
{
    public class StickFigure : MonoBehaviour
    {
        [Tooltip("뼈 위치를 읽어 올 캐릭터 (Humanoid)")]
        public Animator source;
        [Tooltip("뼈 굵기 (미터)")]
        public float thickness = 0.035f;
        [Tooltip("손가락도 그린다 (뼈가 있는 캐릭터만)")]
        public bool fingers = true;
        public Material boneMaterial;
        public Material jointMaterial;

        struct Seg { public Transform a, b; public float radius; }
        struct Dot { public Transform at; public float size; public float up; }
        readonly List<Seg> segs = new List<Seg>();
        readonly List<Dot> dots = new List<Dot>();
        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<Vector3> normals = new List<Vector3>();
        Transform root;
        Mesh mesh;
        static Vector3[] cylV, cylN, sphV, sphN;
        static int[] cylT, sphT;

        static readonly HumanBodyBones[][] Chains =
        {
            new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head },
            new[] { HumanBodyBones.Neck, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand },
            new[] { HumanBodyBones.Neck, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand },
            new[] { HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes },
            new[] { HumanBodyBones.Hips, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes },
        };

        static readonly HumanBodyBones[][] FingerChains =
        {
            new[] { HumanBodyBones.LeftHand, HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal },
            new[] { HumanBodyBones.LeftHand, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal },
            new[] { HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
            new[] { HumanBodyBones.LeftHand, HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal },
            new[] { HumanBodyBones.LeftHand, HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal },
            new[] { HumanBodyBones.RightHand, HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal },
            new[] { HumanBodyBones.RightHand, HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
            new[] { HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
            new[] { HumanBodyBones.RightHand, HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
            new[] { HumanBodyBones.RightHand, HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal },
        };

        // 뼈와 관절을 "따로 움직이는 물체 여러 개"로 두지 않고 그물(Mesh) 하나로 매번 다시 만든다.
        // 이유: 에디터에서 한 장씩 그릴 때는 물체를 옮긴 것이 그림에 반영되지 않는 경우가 있다. 그물 내용을 바꾸는 것은 항상 반영된다.

        /// <summary>그릴 준비를 한다. source와 재질을 정한 뒤 한 번 부른다</summary>
        public void Build()
        {
            if (root != null) DestroyImmediate(root.gameObject);
            segs.Clear(); dots.Clear();
            if (source == null || !source.isHuman) return;
            LoadTemplates();

            foreach (var chain in Chains) AddChain(chain, thickness, true);
            if (fingers) foreach (var chain in FingerChains) AddChain(chain, thickness * 0.3f, false);
            var head = source.GetBoneTransform(HumanBodyBones.Head);
            if (head != null) dots.Add(new Dot { at = head, size = 0.2f, up = 0.09f });

            // 그물의 삼각형 차례는 바뀌지 않는다 → 한 번만 만든다. 0번: 뼈(원통), 1번: 관절(공)
            var cylTris = new List<int>(segs.Count * cylT.Length);
            var sphTris = new List<int>(dots.Count * sphT.Length);
            for (int i = 0; i < segs.Count; i++)
                foreach (int t in cylT) cylTris.Add(i * cylV.Length + t);
            int sphereStart = segs.Count * cylV.Length;
            for (int i = 0; i < dots.Count; i++)
                foreach (int t in sphT) sphTris.Add(sphereStart + i * sphV.Length + t);

            var go = new GameObject("막대 인형 그림");
            root = go.transform;
            root.SetParent(transform, false);
            root.position = Vector3.zero;          // 꼭짓점을 월드 좌표로 넣으므로 이 물체는 원점에 고정한다
            root.rotation = Quaternion.identity;
            root.localScale = Vector3.one;

            mesh = new Mesh { name = "StickFigure", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.MarkDynamic();
            Fill();
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(cylTris, 0);
            mesh.SetTriangles(sphTris, 1);
            mesh.bounds = new Bounds(transform.position + Vector3.up, Vector3.one * 8f);   // 넉넉히: 화면 밖으로 잘못 걸러지지 않게
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { boneMaterial, jointMaterial };
        }

        static void LoadTemplates()
        {
            if (cylV != null) return;
            var c = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            var s = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            cylV = c.vertices; cylN = c.normals; cylT = c.triangles;
            sphV = s.vertices; sphN = s.normals; sphT = s.triangles;
            // 기본 도형의 크기를 믿지 않고 직접 맞춘다: 원통 = 반지름 0.5 · 높이 2, 공 = 지름 1
            float r = 0f, h = 0f, sr = 0f;
            foreach (var v in cylV) { r = Mathf.Max(r, new Vector2(v.x, v.z).magnitude); h = Mathf.Max(h, Mathf.Abs(v.y)); }
            foreach (var v in sphV) sr = Mathf.Max(sr, v.magnitude);
            for (int i = 0; i < cylV.Length; i++) cylV[i] = new Vector3(cylV[i].x * 0.5f / r, cylV[i].y / h, cylV[i].z * 0.5f / r);
            for (int i = 0; i < sphV.Length; i++) sphV[i] *= 0.5f / sr;
        }

        void AddChain(HumanBodyBones[] chain, float radius, bool withDots)
        {
            Transform prev = null;
            foreach (var bone in chain)
            {
                var t = source.GetBoneTransform(bone);
                if (t == null) continue;   // 없는 뼈(UpperChest, 발가락, 손가락)는 건너뛰고 다음 뼈와 잇는다
                if (prev != null) segs.Add(new Seg { a = prev, b = t, radius = radius });
                if (withDots && !HasDot(t)) dots.Add(new Dot { at = t, size = radius * 2.6f, up = 0f });
                prev = t;
            }
        }

        bool HasDot(Transform t)
        {
            foreach (var d in dots) if (d.at == t) return true;
            return false;
        }

        /// <summary>지금 뼈 위치로 꼭짓점을 다시 계산한다</summary>
        void Fill()
        {
            verts.Clear(); normals.Clear();
            for (int i = 0; i < segs.Count; i++)
            {
                var s = segs[i];
                Vector3 a = s.a.position, b = s.b.position, d = b - a;
                float len = d.magnitude;
                var rot = len > 1e-5f ? Quaternion.FromToRotation(Vector3.up, d / len) : Quaternion.identity;
                Append(cylV, cylN, (a + b) * 0.5f, rot, new Vector3(s.radius * 2f, Mathf.Max(len, 1e-4f) * 0.5f, s.radius * 2f));   // Unity 원통은 높이 2
            }
            for (int i = 0; i < dots.Count; i++)
            {
                var d = dots[i];
                Append(sphV, sphN, d.at.position + d.at.up * d.up, Quaternion.identity, Vector3.one * d.size);
            }
        }

        void Append(Vector3[] v, Vector3[] n, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var inv = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
            for (int k = 0; k < v.Length; k++)
            {
                verts.Add(pos + rot * Vector3.Scale(v[k], scale));
                normals.Add((rot * Vector3.Scale(n[k], inv)).normalized);
            }
        }

        /// <summary>지금 뼈 위치로 막대 인형을 다시 그린다</summary>
        public void Refresh()
        {
            if (mesh == null) return;
            Fill();
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.bounds = new Bounds(transform.position + Vector3.up, Vector3.one * 8f);
        }

        void LateUpdate()
        {
            if (mesh != null) Refresh();
        }
    }
}
