using System.Collections.Generic;
using UnityEngine;

namespace com.github.lhervier.ksp.fix.dockingsnap
{
    /// <summary>
    /// The geometry of a pair of docking ports: where their nodes stand from one another, in the world and in the
    /// vessel's geometry, and how to move the joint and the geometry between them. A gap is always the docker's node
    /// in the frame of the dockee's node.
    /// </summary>
    internal static class PortGeometry
    {
        /// <summary>The docking node of a port, in the frame of the port's part.</summary>
        public static Pose Local(ModuleDockingNode n)
        {
            return Pose.Of(n.part.transform).Inverse() * Pose.Of(n.nodeTransform);
        }

        /// <summary>The docking node of a port, in its vessel's geometry.</summary>
        public static Pose InGeometry(ModuleDockingNode n)
        {
            return Pose.Geometry(n.part) * Local(n);
        }

        /// <summary>The gap between two ports as they stand now.</summary>
        public static Pose LiveGap(ModuleDockingNode docker, ModuleDockingNode dockee)
        {
            return Pose.Of(dockee.nodeTransform).Inverse() * Pose.Of(docker.nodeTransform);
        }

        /// <summary>The gap of two ports perfectly docked, from <paramref name="gap"/>: both nodes at the same place,
        /// the docker's axis opposite the dockee's, the roll left as it is.</summary>
        public static Pose Closed(Pose gap)
        {
            Quaternion turn = Quaternion.FromToRotation(gap.Rot * Vector3.forward, Vector3.back);
            return new Pose(Vector3.zero, (turn * gap.Rot).normalized);
        }

        /// <summary>
        /// The port of the pair that hangs from the other in the vessel's hierarchy, the other one, and the gap of the
        /// first one's node in the frame of the second one's. Returns false when neither port is the parent of the
        /// other: they are no longer docked to each other.
        /// </summary>
        public static bool Hierarchy(ModuleDockingNode docker, ModuleDockingNode dockee, Pose gap,
            out ModuleDockingNode child, out ModuleDockingNode parent, out Pose childGap)
        {
            if (docker.part.parent == dockee.part)
            {
                child = docker;
                parent = dockee;
                childGap = gap;
                return true;
            }
            if (dockee.part.parent == docker.part)
            {
                // The vessel was given a root on the docker's side: the dockee's side hangs from the docker.
                child = dockee;
                parent = docker;
                childGap = gap.Inverse().Normalized();
                return true;
            }
            child = null;
            parent = null;
            childGap = gap;
            return false;
        }

        /// <summary>Whether a part is the given part or hangs from it in the hierarchy.</summary>
        public static bool HangsFrom(Part p, Part from)
        {
            for (Part q = p; q != null; q = q.parent)
            {
                if (q == from)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Moves the vessel's geometry of the side that hangs from the child port, so that the two nodes stand at
        /// <paramref name="gap"/> from each other in it.</summary>
        public static void SetGeometry(ModuleDockingNode docker, ModuleDockingNode dockee, Pose gap)
        {
            if (!Hierarchy(docker, dockee, gap, out ModuleDockingNode child, out ModuleDockingNode parent,
                out Pose childGap))
            {
                return;
            }
            // Every rotation written is normalized: Quaternion.Inverse is the conjugate, and a rotation composed with it
            // again and again sees its norm squared at each update, until orgPos and orgRot turn NaN, and the internal
            // models with them, which crashes Unity's shadow culling as a Kerbal's portrait renders.
            Pose move = (InGeometry(parent) * childGap * InGeometry(child).Inverse()).Normalized();
            Stack<Part> todo = new Stack<Part>();
            todo.Push(child.part);
            while (todo.Count > 0)
            {
                Part p = todo.Pop();
                Pose g = move * Pose.Geometry(p);
                p.orgPos = g.Pos;
                p.orgRot = g.Rot.normalized;
                foreach (Part c in p.children)
                {
                    todo.Push(c);
                }
            }
        }

        /// <summary>
        /// Moves the rest of the joint between the two ports to <paramref name="gap"/>, without rebuilding it. Returns
        /// false, changing nothing, when the ports are no longer docked to each other, the joint is missing, or the
        /// pose aimed at is not a number.
        /// </summary>
        public static bool SetJointRest(ModuleDockingNode docker, ModuleDockingNode dockee, Pose gap)
        {
            if (!Hierarchy(docker, dockee, gap, out ModuleDockingNode child, out ModuleDockingNode parent,
                out Pose childGap))
            {
                return false;
            }
            Part p = child.part;
            if (p.attachJoint == null || p.attachJoint.joints == null)
            {
                return false;
            }
            Pose live = Pose.Of(p.transform);
            Pose target = Pose.Of(parent.nodeTransform) * childGap * Local(child).Inverse();
            if (!target.IsFinite())
            {
                return false;
            }
            // Rebuilding the joint would fire onPartJointBreak and leave the old joint until the end of the frame.
            // Instead, the child port is put where the new rest would hold it, the joint's connected anchor is read
            // again there and its axis set again, which makes Unity take its rotation at rest from the poses of the
            // moment; then the port goes back where it was.
            Place(p, target.Normalized());
            foreach (ConfigurableJoint j in p.attachJoint.joints)
            {
                if (j == null || j.connectedBody == null)
                {
                    continue;
                }
                j.connectedAnchor = j.connectedBody.transform.InverseTransformPoint(j.transform.TransformPoint(j.anchor));
                j.axis = j.axis;
            }
            Place(p, live);
            return true;
        }

        /// <summary>Puts a part, and its rigidbody if it has one, at a pose.</summary>
        public static void Place(Part p, Pose pose)
        {
            p.transform.SetPositionAndRotation(pose.Pos, pose.Rot);
            if (p.rb != null)
            {
                p.rb.position = pose.Pos;
                p.rb.rotation = pose.Rot;
            }
        }
    }
}
