using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace com.github.lhervier.ksp.fix.dockingsnap
{
    /// <summary>
    /// Docks two vessels where they stand: neither moves, the joint between the ports is born on the gap the capture
    /// left, and the vessel's geometry keeps that gap. The two ports are then handed to their
    /// <see cref="ModuleDockingSnap"/>, which closes the gap when the player asks.
    ///
    /// A docking is left to the game when either vessel is packed, when either port has no
    /// <see cref="ModuleDockingSnap"/> or has one already busy with another docking, or when anything fails.
    /// </summary>
    internal static class DockInPlace
    {
        /// <summary>True between the moment both vessels are placed and the stock Part.Couple: the game's own snap of the
        /// two vessels, which comes in between, is skipped.</summary>
        private static bool skipSnap;

        // One docking at a time: DockToVessel does not nest.
        private static Dictionary<Part, Pose> livePoses;
        private static Dictionary<Part, Pose> liveServoPoses;
        private static Pose gap;
        private static ModuleDockingNode dockerNode;
        private static ModuleDockingNode dockeeNode;

        /// <summary>Applies the patches. Throws when they cannot all be applied, none being applied then.</summary>
        public static void Install(Harmony harmony)
        {
            var setRotation = AccessTools.Method(typeof(Vessel), nameof(Vessel.SetRotation),
                new[] { typeof(Quaternion), typeof(bool) });
            var setPosition = AccessTools.Method(typeof(Vessel), nameof(Vessel.SetPosition),
                new[] { typeof(Vector3d), typeof(bool) });
            var couple = AccessTools.Method(typeof(Part), nameof(Part.Couple));
            var dockToVessel = AccessTools.Method(typeof(ModuleDockingNode), nameof(ModuleDockingNode.DockToVessel));
            if (setRotation == null || setPosition == null || couple == null || dockToVessel == null)
            {
                throw new MissingMethodException("Vessel.SetRotation, Vessel.SetPosition, Part.Couple or " +
                    "ModuleDockingNode.DockToVessel not found");
            }
            HarmonyMethod skip = new HarmonyMethod(typeof(DockInPlace), nameof(SkipWhileDocking));
            harmony.Patch(setRotation, prefix: skip);
            harmony.Patch(setPosition, prefix: skip);
            harmony.Patch(couple, prefix: new HarmonyMethod(typeof(DockInPlace), nameof(CouplePrefix)));
            harmony.Patch(dockToVessel,
                prefix: new HarmonyMethod(typeof(DockInPlace), nameof(DockToVesselPrefix)),
                postfix: new HarmonyMethod(typeof(DockInPlace), nameof(DockToVesselPostfix)),
                finalizer: new HarmonyMethod(typeof(DockInPlace), nameof(DockToVesselFinalizer)));
        }

        private static bool SkipWhileDocking()
        {
            return !skipSnap;
        }

        private static void CouplePrefix()
        {
            // The game's snap comes before Couple: nothing is skipped from here on.
            skipSnap = false;
        }

        private static void DockToVesselPrefix(ModuleDockingNode __instance, ModuleDockingNode node)
        {
            livePoses = null;
            skipSnap = false;
            Vessel docker = __instance.vessel;
            Vessel dockee = node != null ? node.vessel : null;
            if (docker == null || dockee == null || docker.packed || dockee.packed)
            {
                Log.Info($"{Name(docker)} docks to {Name(dockee)} as in the stock game: a vessel is packed");
                return;
            }
            ModuleDockingSnap a = __instance.part.FindModuleImplementing<ModuleDockingSnap>();
            ModuleDockingSnap b = node.part.FindModuleImplementing<ModuleDockingSnap>();
            if (a == null || b == null || a.active || b.active)
            {
                Log.Info($"{Name(docker)} docks to {Name(dockee)} as in the stock game: " +
                    (a == null || b == null ? "a port has no ModuleDockingSnap" : "a port is still aligning another docking"));
                return;
            }
            try
            {
                PlaceVessels(__instance, node, docker, dockee);
                skipSnap = true;
            }
            catch (Exception e)
            {
                Log.Error($"{Name(docker)} docks to {Name(dockee)} as in the stock game, could not dock in place: {e}");
                livePoses = null;
                skipSnap = false;
            }
        }

        /// <summary>Notes where every part of both vessels stands, then places both vessels on their geometry, the
        /// docker's node at the gap the capture left from the dockee's: Part.Couple builds the joints there.</summary>
        private static void PlaceVessels(ModuleDockingNode dn, ModuleDockingNode en, Vessel docker, Vessel dockee)
        {
            livePoses = new Dictionary<Part, Pose>();
            liveServoPoses = new Dictionary<Part, Pose>();
            foreach (Vessel v in new[] { docker, dockee })
            {
                foreach (Part p in v.parts)
                {
                    livePoses[p] = Pose.Of(p.transform);
                    if (p.servoRb != null)
                    {
                        liveServoPoses[p] = Pose.Of(p.servoRb.transform);
                    }
                }
            }
            gap = PortGeometry.LiveGap(dn, en).Normalized();
            dockerNode = dn;
            dockeeNode = en;

            // As the game does, the dockee is put back on its geometry around its root; the docker is then put on its
            // own so that its node stands at that gap from the dockee's, instead of against it.
            dockee.SetRotation(dockee.transform.rotation);
            Pose target = Pose.Of(en.nodeTransform) * gap;
            Pose nodeInGeometry = PortGeometry.InGeometry(dn);
            Quaternion rotation = (target.Rot * Quaternion.Inverse(nodeInGeometry.Rot)).normalized;
            Vector3 position = target.Pos - rotation * nodeInGeometry.Pos;
            docker.SetRotation(rotation, false);
            docker.SetPosition(position, true);
        }

        private static void DockToVesselPostfix()
        {
            if (livePoses == null)
            {
                return;
            }
            try
            {
                PutBackAndHandOver();
            }
            catch (Exception e)
            {
                Log.Error($"Could not finish docking {Name(dockerNode.vessel)} in place: {e}");
            }
            finally
            {
                livePoses = null;
                liveServoPoses = null;
            }
        }

        /// <summary>Puts every part back where it stood before the docking, and hands the two ports to their
        /// <see cref="ModuleDockingSnap"/>.</summary>
        private static void PutBackAndHandOver()
        {
            // Every part back where it stood before the docking: the rigidbodies first, then the parts without one,
            // which hang from them.
            foreach (bool physical in new[] { true, false })
            {
                foreach (KeyValuePair<Part, Pose> kv in livePoses)
                {
                    Part p = kv.Key;
                    if (p == null || (p.rb != null) != physical)
                    {
                        continue;
                    }
                    PortGeometry.Place(p, kv.Value);
                    if (p.servoRb != null && liveServoPoses.TryGetValue(p, out Pose s))
                    {
                        p.servoRb.transform.SetPositionAndRotation(s.Pos, s.Rot);
                        p.servoRb.position = s.Pos;
                        p.servoRb.rotation = s.Rot;
                    }
                }
            }

            Vessel merged = dockerNode.vessel;
            ModuleDockingSnap a = dockerNode.part.FindModuleImplementing<ModuleDockingSnap>();
            ModuleDockingSnap b = dockeeNode.part.FindModuleImplementing<ModuleDockingSnap>();
            a.Begin(dockerNode, b, dockeeNode, gap, true);
            b.Begin(dockeeNode, a, dockerNode, gap, false);
            Log.Info(string.Format(CultureInfo.InvariantCulture,
                "{0} docked in place, nothing moved: ports {1:F1} mm and {2:F2} degree(s) apart",
                Name(merged), gap.Pos.magnitude * 1000f, Pose.Angle(gap.Rot, PortGeometry.Closed(gap).Rot)));
        }

        private static Exception DockToVesselFinalizer(Exception __exception)
        {
            // Whatever happened in the game's DockToVessel, the snap of later vessels is no longer skipped.
            skipSnap = false;
            if (__exception != null && livePoses != null)
            {
                Log.Error($"The game's docking failed once the vessels were placed: {__exception}");
                livePoses = null;
                liveServoPoses = null;
            }
            return __exception;
        }

        private static string Name(Vessel v)
        {
            return v != null ? v.GetDisplayName() : "?";
        }
    }
}
