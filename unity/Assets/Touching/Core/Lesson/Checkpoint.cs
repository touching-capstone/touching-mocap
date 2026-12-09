// 체크포인트와 핀 (결정 0023). 순수 C#
//
// 체크포인트 = 강사가 "시작"을 누른 때부터 "정지"를 누른 때까지. 수업 기록(PoseLog)의 구간만 가리킨다.
// 핀 = 체크포인트 안의 한 순간에 강사가 수강생의 관절을 잡아 옮겨 보여 준 "바른 자세". 옮긴 관절만 담는다.
//
// 핀 패킷 (리틀 엔디언, LiveKit 토픽 `lesson`, 확실히 도착하는 전송). 레슨 신호('S') · 자세('T')와 첫 바이트로 구분된다
//   [0]      'P' (0x50)
//   [1]      Version
//   [2..3]   체크포인트 번호 ushort
//   [4]      Flags   bit0 = 이 순간의 핀을 지운다 (그러면 관절 값은 없다)
//   [5]      관절 수 (0~17)
//   [6..7]   0
//   [8..11]  AtSec float   체크포인트 시작부터의 시각 (초)
//   [12..15] JointMask uint   비트 j = 관절 j를 옮겼다
//   [16..]   옮긴 관절마다 x,y,z float (관절 번호가 작은 것부터)
using System;
using System.Collections.Generic;

namespace Touching.Core
{
    public sealed class Pin
    {
        /// <summary>체크포인트 시작부터의 시각 (초)</summary>
        public float AtSec;
        /// <summary>비트 j = 관절 j를 옮겼다</summary>
        public uint JointMask;
        /// <summary>옮긴 관절의 자리 (관절과 같은 좌표, 미터). JointMask에 없는 관절의 값은 뜻이 없다</summary>
        public readonly float[] Xyz = new float[Joints17.Count * 3];

        public bool Has(int joint) => (JointMask & (1u << joint)) != 0;
        public int Count { get { int n = 0; for (int j = 0; j < Joints17.Count; j++) if (Has(j)) n++; return n; } }

        public void Set(int joint, float x, float y, float z)
        {
            if (joint < 0 || joint >= Joints17.Count) return;
            JointMask |= 1u << joint;
            Xyz[joint * 3] = x; Xyz[joint * 3 + 1] = y; Xyz[joint * 3 + 2] = z;
        }

        public void CopyFrom(Pin o)
        {
            AtSec = o.AtSec; JointMask = o.JointMask;
            Array.Copy(o.Xyz, Xyz, Xyz.Length);
        }

        /// <summary>자세에 핀을 입힌다: 옮긴 관절만 핀의 자리로 바꾼다 (into와 pose는 같은 배열이어도 된다)</summary>
        public void ApplyTo(float[] pose, float[] into)
        {
            if (!ReferenceEquals(pose, into)) Array.Copy(pose, into, Xyz.Length);
            for (int j = 0; j < Joints17.Count; j++)
                if (Has(j)) { into[j * 3] = Xyz[j * 3]; into[j * 3 + 1] = Xyz[j * 3 + 1]; into[j * 3 + 2] = Xyz[j * 3 + 2]; }
        }

        /// <summary>
        /// 관절 하나를 (x,y,z) 쪽으로 옮긴다. 뼈 길이는 그대로 두고 부모 관절 둘레로 돌린다. 딸린 관절(팔꿈치를 옮기면 손목)도 같은 만큼 따라간다.
        /// pose = 그 순간 수강생의 자세. 옮길 수 있는 것은 팔꿈치 · 손목 · 무릎 · 발목. 못 옮기면 false
        /// </summary>
        /// <summary>핀으로 옮길 수 있는 관절인가: 팔꿈치 · 손목 · 무릎 · 발목</summary>
        public static bool Movable(int joint) =>
            joint == Joints17.LElbow || joint == Joints17.LWrist || joint == Joints17.RElbow || joint == Joints17.RWrist
            || joint == Joints17.LKnee || joint == Joints17.LAnkle || joint == Joints17.RKnee || joint == Joints17.RAnkle;

        public bool Move(float[] pose, int joint, float x, float y, float z)
        {
            if (pose == null || joint < 0 || joint >= Joints17.Count) return false;
            if (!Movable(joint)) return false;
            int parent = Joints17.Parent[joint];
            float px = At(pose, parent, 0), py = At(pose, parent, 1), pz = At(pose, parent, 2);
            float cx = At(pose, joint, 0), cy = At(pose, joint, 1), cz = At(pose, joint, 2);
            // 뼈 길이는 원래 자세에서 잰다 (핀을 여러 번 고쳐도 늘어나지 않게)
            float bx = pose[joint * 3] - pose[parent * 3], by = pose[joint * 3 + 1] - pose[parent * 3 + 1], bz = pose[joint * 3 + 2] - pose[parent * 3 + 2];
            double len = Math.Sqrt(bx * bx + by * by + bz * bz);
            float dx = x - px, dy = y - py, dz = z - pz;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len < 1e-5 || d < 1e-5) return false;
            float nx = px + (float)(dx / d * len), ny = py + (float)(dy / d * len), nz = pz + (float)(dz / d * len);
            float mx = nx - cx, my = ny - cy, mz = nz - cz;
            Set(joint, nx, ny, nz);
            for (int k = joint + 1; k < Joints17.Count; k++)          // 딸린 관절: 부모를 따라 올라가면 joint가 나오는 것
            {
                int a = k; bool under = false;
                while (a != 0) { a = Joints17.Parent[a]; if (a == joint) { under = true; break; } }
                if (under) Set(k, At(pose, k, 0) + mx, At(pose, k, 1) + my, At(pose, k, 2) + mz);
            }
            return true;
        }

        // 이미 옮긴 관절이면 옮긴 자리, 아니면 원래 자세
        float At(float[] pose, int joint, int axis) => Has(joint) ? Xyz[joint * 3 + axis] : pose[joint * 3 + axis];
    }

    public sealed class Checkpoint
    {
        /// <summary>수업 안에서 1부터 차례로</summary>
        public int Number;
        /// <summary>수업 시작부터의 시각 (초). 내 컴퓨터의 수업 시계 기준 — 상대 컴퓨터의 값과 네트워크 지연만큼 다를 수 있다</summary>
        public float StartSec, EndSec;
        /// <summary>이 체크포인트를 녹화할 때 음악이 몇 초 자리에서 시작했나 (수정안 5: 볼 때 같은 자리의 음악을 같이 튼다)</summary>
        public float MusicStart;
        public readonly List<Pin> Pins = new List<Pin>();

        public float Length => EndSec > StartSec ? EndSec - StartSec : 0f;

        /// <summary>그 순간(체크포인트 안의 시각) 앞뒤 within초 안에서 가장 가까운 핀. 없으면 null</summary>
        public Pin PinNear(float atSec, float within)
        {
            Pin best = null; float bd = within;
            for (int i = 0; i < Pins.Count; i++)
            {
                float d = Math.Abs(Pins[i].AtSec - atSec);
                if (d <= bd) { bd = d; best = Pins[i]; }
            }
            return best;
        }

        /// <summary>핀을 넣는다. 같은 순간(within초 안)의 핀이 있으면 바꾼다</summary>
        public Pin PutPin(Pin p, float within = 0.05f)
        {
            var old = PinNear(p.AtSec, within);
            if (old != null) { old.CopyFrom(p); return old; }
            var c = new Pin(); c.CopyFrom(p);
            Pins.Add(c);
            return c;
        }

        public bool RemovePinNear(float atSec, float within)
        {
            var p = PinNear(atSec, within);
            return p != null && Pins.Remove(p);
        }
    }

    public static class PinCodec
    {
        public const byte Magic = 0x50;
        public const byte Version = 1;
        const int Header = 16;
        public const int MaxSize = Header + Joints17.Count * 12;

        public static byte[] Encode(int checkpoint, Pin p, bool remove = false)
        {
            int n = remove ? 0 : p.Count;
            var b = new byte[Header + n * 12];
            b[0] = Magic; b[1] = Version;
            b[2] = (byte)checkpoint; b[3] = (byte)(checkpoint >> 8);
            b[4] = (byte)(remove ? 1 : 0);
            b[5] = (byte)n;
            PoseLog.PutFloat(b, 8, p.AtSec);
            uint mask = remove ? 0u : p.JointMask;
            for (int k = 0; k < 4; k++) b[12 + k] = (byte)(mask >> (8 * k));
            int o = Header;
            for (int j = 0; j < Joints17.Count && !remove; j++)
            {
                if (!p.Has(j)) continue;
                for (int ax = 0; ax < 3; ax++) PoseLog.PutFloat(b, o + ax * 4, p.Xyz[j * 3 + ax]);
                o += 12;
            }
            return b;
        }

        /// <summary>핀 패킷이 아니거나 값이 이상하면 false</summary>
        public static bool TryDecode(byte[] b, int length, out int checkpoint, Pin into, out bool remove)
        {
            checkpoint = 0; remove = false;
            if (b == null || into == null || length < Header || b[0] != Magic || b[1] != Version) return false;
            int n = b[5];
            uint mask = 0;
            for (int k = 0; k < 4; k++) mask |= (uint)b[12 + k] << (8 * k);
            if (n > Joints17.Count || length < Header + n * 12 || (mask >> Joints17.Count) != 0) return false;
            int bits = 0;
            for (int j = 0; j < Joints17.Count; j++) if ((mask & (1u << j)) != 0) bits++;
            if (bits != n) return false;
            float at = PoseLog.GetFloat(b, 8);
            if (float.IsNaN(at) || at < 0f || at > 3600f) return false;
            checkpoint = b[2] | (b[3] << 8);
            remove = (b[4] & 1) != 0;
            into.AtSec = at; into.JointMask = 0;
            int o = Header;
            for (int j = 0; j < Joints17.Count; j++)
            {
                if ((mask & (1u << j)) == 0) continue;
                float x = PoseLog.GetFloat(b, o), y = PoseLog.GetFloat(b, o + 4), z = PoseLog.GetFloat(b, o + 8);
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z)) return false;
                into.Set(j, x, y, z);
                o += 12;
            }
            return true;
        }
    }
}
