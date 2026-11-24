using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace com.github.lhervier.ksp.fix.dockingsnap
{
    /// <summary>
    /// The alignment of a pair of ports docked in place, on each port: added by ModuleManager to every part with a
    /// <see cref="ModuleDockingNode"/>, saved with the vessel.
    ///
    /// Until the alignment is done, both ports are highlighted in yellow and show an "Align ports" switch, like the
    /// release valve's. While it is on, the gap between the ports shrinks at the speed the player sets, one way only:
    /// the rest of the joint between the ports, and the vessel's geometry with it, move from the gap the capture left
    /// to ports against each other, and the physics brings the vessels after it. At 100 %, the docking is the game's
    /// own. The switch turns itself off when the vessels can no longer follow. Undocking at any point is the game's own
    /// undocking.
    ///
    /// The docker's module drives the alignment; the other one shows the same state.
    /// </summary>
    public class ModuleDockingSnap : PartModule
    {
        /// <summary>The switch that closes the gap while on.</summary>
        [KSPField(isPersistant = true, guiActive = false, guiName = "Align ports")]
        [UI_Toggle(enabledText = "Aligning", disabledText = "Stopped", affectSymCounterparts = UI_Scene.None)]
        public bool aligning;

        /// <summary>How fast the gap closes, in percent of the gap the capture left per second.</summary>
        [KSPField(isPersistant = true, guiActive = false, guiName = "Alignment speed", guiUnits = " %/s")]
        [UI_FloatRange(minValue = 1f, maxValue = 100f, stepIncrement = 1f, affectSymCounterparts = UI_Scene.None)]
        public float speed = 10f;

        /// <summary>How much of the gap the capture left is closed, in percent.</summary>
        [KSPField(isPersistant = true, guiActive = false, guiName = "Alignment", guiUnits = " %", guiFormat = "F0")]
        public float progress;

        /// <summary>Whether the port is docked in place and not aligned yet.</summary>
        [KSPField(isPersistant = true)]
        public bool active;

        /// <summary>Whether this port was the docker, whose module drives the alignment.</summary>
        [KSPField(isPersistant = true)]
        public bool driver;

        /// <summary>The persistent id of the other port's part.</summary>
        [KSPField(isPersistant = true)]
        public uint partner;

        /// <summary>The index, among the part's modules, of the docking node docked in place.</summary>
        [KSPField(isPersistant = true)]
        public int nodeIndex = -1;

        /// <summary>The gap the capture left, the docker's node in the frame of the dockee's (see <see cref="Pose.Write"/>).</summary>
        [KSPField(isPersistant = true)]
        public string gap = "";

        // The vessels can no longer follow when the live gap lags this much behind the aimed one for this long.
        private const float StallDistance = 0.02f;
        private const float StallAngle = 1.5f;
        private const float StallTime = 1f;

        // Physics steps between two moves of the joint's rest.
        private const int RestEvery = 5;

        /// <summary>The driving modules of the pairs docked in place and not aligned yet, among the loaded vessels.</summary>
        private static readonly HashSet<ModuleDockingSnap> drivers = new HashSet<ModuleDockingSnap>();

        private float lagTime;
        private int steps;
        private int loggedTenth;

        /// <summary>The driving modules of the pairs docked in place and not aligned yet, among the loaded vessels.</summary>
        internal static IEnumerable<ModuleDockingSnap> Drivers => drivers;

        /// <summary>The docking node docked in place, or null.</summary>
        internal ModuleDockingNode Node
        {
            get
            {
                if (nodeIndex >= 0 && nodeIndex < part.Modules.Count)
                {
                    return part.Modules[nodeIndex] as ModuleDockingNode;
                }
                return null;
            }
        }

        /// <summary>
        /// Whether two parts of this pair's vessel stand on either side of its ports: a resource or a Kerbal would go
        /// through the ports from one to the other. False when the pair is no longer docked.
        /// </summary>
        internal bool Separates(Part a, Part b)
        {
            if (!active || a == null || b == null || a.vessel != vessel || b.vessel != vessel ||
                !TryPartner(out ModuleDockingSnap other))
            {
                return false;
            }
            // The side that hangs from the other port's side in the hierarchy.
            Part child = part.parent == other.part ? part : other.part;
            return PortGeometry.HangsFrom(a, child) != PortGeometry.HangsFrom(b, child);
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            Fields[nameof(aligning)].OnValueModified += _ => SetAligning(aligning);
            Fields[nameof(speed)].OnValueModified += _ =>
            {
                if (TryPartner(out ModuleDockingSnap other))
                {
                    other.speed = speed;
                }
            };
            Show();
            if (active && HighLogic.LoadedSceneIsFlight)
            {
                Log.Debug(string.Format(CultureInfo.InvariantCulture, "{0} ({1}) loaded docked in place, {2:F0} % aligned",
                    part.partInfo.title, part.persistentId, progress));
            }
        }

        private void OnDestroy()
        {
            drivers.Remove(this);
        }

        /// <summary>Makes this port one of a pair just docked in place, <paramref name="g"/> apart, aligned at 0 %.</summary>
        internal void Begin(ModuleDockingNode own, ModuleDockingSnap other, ModuleDockingNode otherNode, Pose g, bool isDriver)
        {
            active = true;
            driver = isDriver;
            partner = other.part.persistentId;
            nodeIndex = part.Modules.IndexOf(own);
            gap = g.Write();
            progress = 0f;
            aligning = false;
            lagTime = 0f;
            steps = 0;
            loggedTenth = 0;
            Show();
        }

        [KSPAction("Start aligning ports")]
        public void StartAligningAction(KSPActionParam param)
        {
            SetAligning(true);
        }

        [KSPAction("Stop aligning ports")]
        public void StopAligningAction(KSPActionParam param)
        {
            SetAligning(false);
        }

        [KSPAction("Toggle aligning ports")]
        public void ToggleAligningAction(KSPActionParam param)
        {
            SetAligning(!aligning);
        }

        /// <summary>Sets the switch on this port and on its partner, which show and drive one state.</summary>
        private void SetAligning(bool on)
        {
            if (!active)
            {
                aligning = false;
                return;
            }
            aligning = on;
            lagTime = 0f;
            if (TryPartner(out ModuleDockingSnap other))
            {
                other.aligning = on;
                other.lagTime = 0f;
            }
        }

        /// <summary>Shows the fields and the yellow highlight while the port is docked in place, and registers the
        /// driving module; hides and unregisters them otherwise.</summary>
        private void Show()
        {
            Fields[nameof(aligning)].guiActive = active;
            Fields[nameof(speed)].guiActive = active;
            Fields[nameof(progress)].guiActive = active;
            Actions[nameof(StartAligningAction)].active = active;
            Actions[nameof(StopAligningAction)].active = active;
            Actions[nameof(ToggleAligningAction)].active = active;
            if (active && driver)
            {
                drivers.Add(this);
            }
            else
            {
                drivers.Remove(this);
            }
            if (!HighLogic.LoadedSceneIsFlight)
            {
                return;
            }
            if (active)
            {
                part.SetHighlightType(Part.HighlightType.AlwaysOn);
                part.SetHighlightColor(Color.yellow);
            }
            else if (part.highlightType == Part.HighlightType.AlwaysOn && part.highlightColor == Color.yellow)
            {
                part.SetHighlightDefault();
            }
        }

        /// <summary>Ends the docking in place of this port: aligned, or no longer docked.</summary>
        private void End()
        {
            active = false;
            aligning = false;
            gap = "";
            nodeIndex = -1;
            Show();
        }

        /// <summary>The partner port's module, when the two ports are still docked to each other.</summary>
        private bool TryPartner(out ModuleDockingSnap other)
        {
            other = null;
            if (!FlightGlobals.PersistentLoadedPartIds.TryGetValue(partner, out Part q) || q == null)
            {
                return false;
            }
            if (part.parent != q && q.parent != part)
            {
                return false;
            }
            other = q.FindModuleImplementing<ModuleDockingSnap>();
            return other != null && other.active;
        }

        private void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || !active || vessel == null || vessel.packed)
            {
                return;
            }
            if (!TryPartner(out ModuleDockingSnap other))
            {
                Log.Info($"{part.partInfo.title} ({part.persistentId}) no longer docked to its partner, alignment dropped " +
                    $"at {progress:F0} %");
                End();
                return;
            }
            // Other uses of the highlight (the mouse, a selection) may have changed it.
            if (part.highlightType != Part.HighlightType.AlwaysOn)
            {
                Show();
            }
            if (!driver || !aligning)
            {
                return;
            }
            ModuleDockingNode dn = Node;
            ModuleDockingNode en = other.Node;
            if (dn == null || en == null || !Pose.TryRead(gap, out Pose g0))
            {
                Log.Error($"{part.partInfo.title} ({part.persistentId}): docking node or gap lost, alignment dropped");
                other.End();
                End();
                return;
            }
            Step(other, dn, en, g0);
        }

        /// <summary>Moves the alignment one physics step on, stopping it when the vessels can no longer follow, ending
        /// the docking in place at 100 %.</summary>
        private void Step(ModuleDockingSnap other, ModuleDockingNode dn, ModuleDockingNode en, Pose g0)
        {
            Pose closed = PortGeometry.Closed(g0);
            float before = progress / 100f;
            float now = Mathf.Min(1f, before + speed / 100f * TimeWarp.fixedDeltaTime);
            Pose aimed = Pose.Lerp(g0, closed, now).Normalized();

            // The live gap lagging behind the one aimed at so far: the vessels cannot follow, the switch goes off
            // instead of tearing the joints.
            Pose liveGap = PortGeometry.LiveGap(dn, en);
            Pose lastAimed = Pose.Lerp(g0, closed, before);
            float lagDistance = (liveGap.Pos - lastAimed.Pos).magnitude;
            float lagAngle = Pose.Angle(liveGap.Rot, lastAimed.Rot);
            lagTime = lagDistance > StallDistance || lagAngle > StallAngle ? lagTime + TimeWarp.fixedDeltaTime : 0f;
            if (lagTime > StallTime)
            {
                SetAligning(false);
                ScreenMessages.PostScreenMessage("Port alignment stopped: the vessels cannot follow", 5f);
                Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "{0}: alignment stopped at {1:F1} %, the ports {2:F1} mm and {3:F2} degree(s) off the aimed gap",
                    vessel.GetDisplayName(), progress, lagDistance * 1000f, lagAngle));
                return;
            }

            // The joint's rest moves every few steps only, and at the end.
            steps++;
            if (steps % RestEvery != 0 && now < 1f)
            {
                SetProgress(other, now);
                return;
            }
            if (!PortGeometry.SetJointRest(dn, en, aimed))
            {
                SetAligning(false);
                Log.Warning($"{vessel.GetDisplayName()}: alignment stopped at {progress:F1} %, joint between the ports " +
                    "missing or pose not a number");
                return;
            }
            PortGeometry.SetGeometry(dn, en, aimed);
            // The progress moves at every step, the joint's rest every few steps only: logged at the first move of the
            // rest in each tenth.
            if (Log.IsDebugEnabled && Mathf.FloorToInt(now * 10f) > loggedTenth)
            {
                loggedTenth = Mathf.FloorToInt(now * 10f);
                Log.Debug(string.Format(CultureInfo.InvariantCulture,
                    "{0}: alignment {1:F0} %, ports {2:F1} mm off the aimed gap", vessel.GetDisplayName(), now * 100f,
                    lagDistance * 1000f));
            }
            SetProgress(other, now);
            if (now >= 1f)
            {
                other.End();
                End();
                // The autostruts across the ports were built on the gap the capture left: built again on the
                // aligned ports.
                vessel.CycleAllAutoStrut();
                ScreenMessages.PostScreenMessage("Ports aligned: docking complete", 3f);
                Log.Info(string.Format(CultureInfo.InvariantCulture, "{0}: ports aligned, {1:F1} mm and {2:F2} degree(s) " +
                    "from the docked pose", vessel.GetDisplayName(), liveGap.Pos.magnitude * 1000f,
                    Pose.Angle(liveGap.Rot, closed.Rot)));
            }
        }

        private void SetProgress(ModuleDockingSnap other, float share)
        {
            progress = share * 100f;
            other.progress = progress;
        }
    }
}
