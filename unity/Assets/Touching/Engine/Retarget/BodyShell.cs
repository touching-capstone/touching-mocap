// 몸통 겉면 (12/17): 팔이 몸통을 뚫지 않게, 점이 몸통 안에 있으면 겉면까지 얼마나 밀어야 하는지 알려 준다.
// 사람과 캐릭터는 몸 두께가 달라서, 관절 방향을 그대로 옮기면 배 · 가슴 앞을 지나는 손이 캐릭터 몸속으로 들어간다.
// 휴식 자세의 메시에서 높이별 몸통 폭 · 앞 두께 · 뒤 두께를 한 번 재 둔다 (골반 아래 ~ 어깨). 움직일 때는 골반 · 가슴 회전을 높이에 따라 섞는다
using System.Collections.Generic;
using UnityEngine;

namespace Touching.Retarget
{
    public class BodyShell
    {
        const int Slices = 14;
        readonly float[] cx = new float[Slices], cz = new float[Slices], half = new float[Slices], front = new float[Slices], back = new float[Slices];
        float y0, y1;
        Vector3 restHips, restChest;
        Quaternion basis, basisInv;      // 휴식 자세에서 몸이 보는 쪽 (z = 앞)
        Quaternion dHips, dChest;
        Vector3 hips, chest;
        Transform lThigh, rThigh, lKnee, rKnee;
        // 허벅지: 골반 쪽 → 무릎 쪽 6칸, 칸마다 가운데가 뼈에서 벗어난 만큼(휴식 자세)과 굵기
        const int Legs = 6;
        readonly Vector3[,] legOff = new Vector3[2, Legs]; readonly float[,] legR = new float[2, Legs];
        Quaternion lRest, rRest;

        /// <summary>휴식 자세일 때 부른다. 메시를 읽을 수 없는 캐릭터면 null (밀어내기를 하지 않는다)</summary>
        public static BodyShell Make(Animator anim, Transform hips, Transform chest, Transform lUpperArm, Transform rUpperArm, Quaternion restBasis)
        {
            var torso = new HashSet<Transform>();
            foreach (var b in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
            { var t = anim.GetBoneTransform(b); if (t != null) torso.Add(t); }
            var s = new BodyShell { restHips = hips.position, restChest = chest.position, basis = restBasis, basisInv = Quaternion.Inverse(restBasis) };
            float shoulder = Mathf.Min(lUpperArm.position.y, rUpperArm.position.y), tall = shoulder - hips.position.y;
            if (tall < 0.1f) return null;
            s.y0 = -0.15f * tall; s.y1 = tall;
            s.lThigh = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg); s.rThigh = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            s.lKnee = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg); s.rKnee = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            torso.Add(s.lThigh); torso.Add(s.rThigh);      // 엉덩이는 허벅지 뼈에 붙은 점이 많다 (아래로는 y0까지만 쓴다)
            s.lRest = Quaternion.Inverse(s.lThigh.rotation); s.rRest = Quaternion.Inverse(s.rThigh.rotation);
            var leg = new List<Vector3>[2, Legs];
            for (int i = 0; i < 2 * Legs; i++) leg[i / Legs, i % Legs] = new List<Vector3>();

            var pts = new List<Vector3>();
            foreach (var r in anim.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var mesh = r.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var v = mesh.vertices; var w = mesh.boneWeights; var bind = mesh.bindposes; var bones = r.bones;
                if (w.Length != v.Length) continue;
                var m = new Matrix4x4[bones.Length];
                for (int i = 0; i < m.Length; i++) m[i] = bones[i] != null ? bones[i].localToWorldMatrix * bind[i] : Matrix4x4.identity;
                for (int i = 0; i < v.Length; i++)
                {
                    int b = w[i].boneIndex0;
                    if (b >= bones.Length || w[i].weight0 < 0.5f || bones[b] == null || !torso.Contains(bones[b])) continue;
                    Vector3 p = m[b].MultiplyPoint3x4(v[i]) * w[i].weight0;
                    float sum = w[i].weight0;
                    if (w[i].weight1 > 0f) { p += m[w[i].boneIndex1].MultiplyPoint3x4(v[i]) * w[i].weight1; sum += w[i].weight1; }
                    if (w[i].weight2 > 0f) { p += m[w[i].boneIndex2].MultiplyPoint3x4(v[i]) * w[i].weight2; sum += w[i].weight2; }
                    if (w[i].weight3 > 0f) { p += m[w[i].boneIndex3].MultiplyPoint3x4(v[i]) * w[i].weight3; sum += w[i].weight3; }
                    p /= sum;
                    pts.Add(s.basisInv * (p - s.restHips));
                    if (bones[b] != s.lThigh && bones[b] != s.rThigh) continue;
                    Vector3 h = bones[b].position, kn = (bones[b] == s.lThigh ? s.lKnee : s.rKnee).position, ax = kn - h;
                    float at = Vector3.Dot(p - h, ax) / ax.sqrMagnitude;
                    int cell = Mathf.FloorToInt(at * Legs);
                    if (cell >= 0 && cell < Legs) leg[bones[b] == s.lThigh ? 0 : 1, cell].Add(p - (h + ax * at));
                }
            }
            if (pts.Count < 100) return null;
            for (int side = 0; side < 2; side++)
                for (int c = 0; c < Legs; c++)
                {
                    var l = leg[side, c];
                    if (l.Count < 8) continue;
                    Vector3 lo = l[0], hi = l[0];
                    foreach (var p in l) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
                    s.legOff[side, c] = (lo + hi) * 0.5f;
                    s.legR[side, c] = ((hi - lo).x + (hi - lo).z) * 0.25f;
                }

            var xs = new List<float>(); var zs = new List<float>();
            float step = (s.y1 - s.y0) / (Slices - 1);
            int filled = 0;
            for (int k = 0; k < Slices; k++)
            {
                float y = s.y0 + step * k;
                xs.Clear(); zs.Clear();
                foreach (var p in pts) if (Mathf.Abs(p.y - y) < step * 0.75f) { xs.Add(p.x); zs.Add(p.z); }
                if (xs.Count < 12) { s.half[k] = -1f; continue; }
                xs.Sort(); zs.Sort();
                float x0 = At(xs, 0.03f), x1 = At(xs, 0.97f), z0 = At(zs, 0.03f), z1 = At(zs, 0.97f);
                s.cx[k] = (x0 + x1) * 0.5f; s.cz[k] = (z0 + z1) * 0.5f;
                s.half[k] = (x1 - x0) * 0.5f; s.front[k] = z1 - s.cz[k]; s.back[k] = s.cz[k] - z0;
                filled++;
            }
            if (filled < 4) return null;
            for (int k = 0; k < Slices; k++)      // 점이 모자란 높이는 가까운 칸을 쓴다
                if (s.half[k] < 0f)
                    for (int d = 1; d < Slices; d++)
                    {
                        int n = k - d >= 0 && s.half[k - d] > 0f ? k - d : k + d < Slices && s.half[k + d] > 0f ? k + d : -1;
                        if (n < 0) continue;
                        s.cx[k] = s.cx[n]; s.cz[k] = s.cz[n]; s.half[k] = s.half[n]; s.front[k] = s.front[n]; s.back[k] = s.back[n];
                        break;
                    }
            return s;
        }

        public string Describe()
        {
            var b = new System.Text.StringBuilder("앞뒤는 가운데에서 잰 cm: ");
            for (int k = 0; k < Slices; k++) b.Append($"[{100 * (y0 + (y1 - y0) * k / (Slices - 1)):0}: 폭 {100 * half[k]:0.0} 앞 {100 * (cz[k] + front[k]):0.0} 뒤 {100 * (cz[k] - back[k]):0.0}] ");
            for (int k = 0; k < Legs; k++) b.Append($"허벅지 {100 * legR[0, k]:0.0}/{100 * legR[1, k]:0.0} ");
            return b.ToString();
        }

        static float At(List<float> v, float q) => v[Mathf.Clamp(Mathf.RoundToInt((v.Count - 1) * q), 0, v.Count - 1)];

        /// <summary>이번 자세의 골반 · 가슴 (dHips · dChest = 휴식 자세에서 돈 만큼)</summary>
        public void Pose(Vector3 hipsPos, Quaternion dHips, Vector3 chestPos, Quaternion dChest)
        { hips = hipsPos; chest = chestPos; this.dHips = dHips; this.dChest = dChest; }

        /// <summary>점 q(굵기 r)를 몸통 · 허벅지 밖으로 내보내려면 옮겨야 하는 만큼. 밖이면 0 (다리 뼈를 먼저 움직여 둔다)</summary>
        /// <param name="side">+1 = 몸 앞쪽으로, -1 = 뒤쪽으로 내보낸다 (팔이 들어온 쪽). 0 = 가까운 쪽</param>
        public Vector3 Push(Vector3 q, float r, float max, float side = 0f)
        {
            Vector3 t = Torso(q, r, max, side), a = Thigh(0, lThigh, lKnee, lRest, q, r, max), b = Thigh(1, rThigh, rKnee, rRest, q, r, max);
            if (a.sqrMagnitude > t.sqrMagnitude) t = a;
            return b.sqrMagnitude > t.sqrMagnitude ? b : t;
        }

        Vector3 Thigh(int side, Transform hip, Transform knee, Quaternion rest, Vector3 q, float r, float max)
        {
            if (hip == null || knee == null) return Vector3.zero;
            Vector3 h = hip.position, ax = knee.position - h;
            float at = Vector3.Dot(q - h, ax) / ax.sqrMagnitude;
            if (at <= 0f || at >= 1f) return Vector3.zero;
            float c = Mathf.Clamp(at * Legs - 0.5f, 0f, Legs - 1.001f); int k = (int)c;
            if (legR[side, k] <= 0f || legR[side, k + 1] <= 0f) return Vector3.zero;
            Vector3 d = q - (h + ax * at + hip.rotation * (rest * Vector3.Lerp(legOff[side, k], legOff[side, k + 1], c - k)));
            float far = d.magnitude, full = Mathf.Lerp(legR[side, k], legR[side, k + 1], c - k) + r;
            if (far >= full || far < 1e-4f) return Vector3.zero;
            float edge = Mathf.Clamp01(Mathf.Min(at, 1f - at) / 0.12f);
            return d / far * (Mathf.Min(full - far, max) * edge);
        }

        /// <summary>점이 몸통 가운데보다 앞(+1)인가 뒤(-1)인가</summary>
        public float SideOf(Vector3 q) => Local(q, out _).z >= cz[Slices / 2] ? 1f : -1f;

        Vector3 Local(Vector3 q, out float w)
        {
            // 골반 기준 자리와 가슴 기준 자리를 높이에 따라 섞어 휴식 자세 좌표로 되돌린다
            Vector3 a = basisInv * (Quaternion.Inverse(dHips) * (q - hips));
            Vector3 b = basisInv * (Quaternion.Inverse(dChest) * (q - chest) + restChest - restHips);
            float top = (basisInv * (restChest - restHips)).y;
            w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((a.y + b.y) * 0.5f / Mathf.Max(0.05f, top)));
            return Vector3.Lerp(a, b, w);
        }

        Vector3 Torso(Vector3 q, float r, float max, float side)
        {
            Vector3 p = Local(q, out float w);
            float f = (p.y - y0) / (y1 - y0) * (Slices - 1);
            if (f <= 0f || f >= Slices - 1) return Vector3.zero;
            int k = (int)f; float t = f - k;
            float x = p.x - Mathf.Lerp(cx[k], cx[k + 1], t), z = p.z - Mathf.Lerp(cz[k], cz[k + 1], t);
            float hx = Mathf.Lerp(half[k], half[k + 1], t) + r;
            float hz = (z >= 0f ? Mathf.Lerp(front[k], front[k + 1], t) : Mathf.Lerp(back[k], back[k + 1], t)) + r;
            float u = x / hx, v = z / hz, inside = u * u + v * v;
            if (inside >= 1f) return Vector3.zero;
            if (side != 0f)     // 팔이 들어온 쪽(앞 · 뒤)으로만 내보낸다: 몸 가운데를 넘어가도 반대쪽으로 튀지 않게
            {
                hz = (side > 0f ? Mathf.Lerp(front[k], front[k + 1], t) : Mathf.Lerp(back[k], back[k + 1], t)) + r;
                v = side * Mathf.Max(v * side, 0.5f);
            }
            // 겉면에 수직인 쪽으로 타원에 닿을 때까지
            float nx = u / hx, nz = v / hz, len = Mathf.Sqrt(nx * nx + nz * nz);
            if (len < 1e-4f) { nx = 0f; nz = 1f; } else { nx /= len; nz /= len; }
            float A = nx * nx / (hx * hx) + nz * nz / (hz * hz), B = x * nx / (hx * hx) + z * nz / (hz * hz);
            float d = (-B + Mathf.Sqrt(Mathf.Max(0f, B * B + A * (1f - x * x / (hx * hx) - z * z / (hz * hz))))) / A;
            float edge = Mathf.Clamp01(Mathf.Min(f, Slices - 1 - f));     // 위 · 아래 끝 한 칸은 서서히 (뚝 튀지 않게)
            d = Mathf.Min(d, max) * edge;
            return Quaternion.Slerp(dHips, dChest, w) * (basis * new Vector3(nx * d, 0f, nz * d));
        }
    }
}
