using UnityEngine;

namespace com.github.lhervier.ksp.fix.dockingsnap
{
    /// <summary>A rigid transform, a position and a rotation, composed like Unity's transforms.</summary>
    internal struct Pose
    {
        public Vector3 Pos;
        public Quaternion Rot;

        public Pose(Vector3 pos, Quaternion rot)
        {
            Pos = pos;
            Rot = rot;
        }

        /// <summary>The pose of a transform, in world space.</summary>
        public static Pose Of(Transform t)
        {
            return new Pose(t.position, t.rotation);
        }

        /// <summary>The pose of a part in its vessel's geometry (orgPos, orgRot).</summary>
        public static Pose Geometry(Part p)
        {
            return new Pose(p.orgPos, p.orgRot);
        }

        /// <summary>The inverse transform. Exact for a unit rotation only: Unity's Quaternion.Inverse is the
        /// conjugate.</summary>
        public Pose Inverse()
        {
            Quaternion inv = Quaternion.Inverse(Rot);
            return new Pose(inv * -Pos, inv);
        }

        /// <summary>The same pose with its rotation brought back to unit length.</summary>
        public Pose Normalized()
        {
            return new Pose(Pos, Rot.normalized);
        }

        public static Pose operator *(Pose a, Pose b)
        {
            return new Pose(a.Pos + a.Rot * b.Pos, a.Rot * b.Rot);
        }

        /// <summary>The pose a share <paramref name="t"/> of the way from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public static Pose Lerp(Pose a, Pose b, float t)
        {
            return new Pose(Vector3.Lerp(a.Pos, b.Pos, t), Quaternion.Slerp(a.Rot, b.Rot, t));
        }

        /// <summary>Whether neither the position nor the rotation holds a NaN or an infinity.</summary>
        public bool IsFinite()
        {
            float s = Pos.x + Pos.y + Pos.z + Rot.x + Rot.y + Rot.z + Rot.w;
            return !float.IsNaN(s) && !float.IsInfinity(s);
        }

        /// <summary>The pose as text, read back by <see cref="Read"/>.</summary>
        public string Write()
        {
            return ConfigNode.WriteVector(Pos) + ";" + ConfigNode.WriteQuaternion(Rot);
        }

        /// <summary>Reads a pose written by <see cref="Write"/>. Returns false on any other text.</summary>
        public static bool TryRead(string s, out Pose pose)
        {
            pose = new Pose(Vector3.zero, Quaternion.identity);
            if (string.IsNullOrEmpty(s))
            {
                return false;
            }
            string[] p = s.Split(';');
            if (p.Length != 2)
            {
                return false;
            }
            pose = new Pose(ConfigNode.ParseVector3(p[0]), ConfigNode.ParseQuaternion(p[1]).normalized);
            return pose.IsFinite();
        }

        /// <summary>The angle between two rotations, in degrees, exact down to small angles (Quaternion.Angle returns 0
        /// for any angle under about 0.16 degree).</summary>
        public static float Angle(Quaternion a, Quaternion b)
        {
            Quaternion d = Quaternion.Inverse(a) * b;
            float v = Mathf.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
            return 2f * Mathf.Atan2(v, Mathf.Abs(d.w)) * Mathf.Rad2Deg;
        }
    }
}
