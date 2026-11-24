using System.Collections.Generic;
using HarmonyLib;

namespace com.github.lhervier.ksp.fix.dockingsnap
{
    /// <summary>
    /// Keeps resources and Kerbals from going through a pair of ports docked in place until the ports are aligned: the
    /// docking is not complete before.
    ///
    /// The transfer buttons of the part menus are hidden when the open menus are on either side of such ports, as the
    /// game hides them for parts that do not share the resource. The parts on the other side of such ports are left out
    /// of a crew transfer.
    /// </summary>
    internal static class TransferBlock
    {
        /// <summary>Applies the patch. Throws when it cannot be applied.</summary>
        public static void Install(Harmony harmony)
        {
            var showTransfers = AccessTools.Method(typeof(UIPartActionController), nameof(UIPartActionController.ShowTransfers));
            if (showTransfers == null)
            {
                throw new System.MissingMethodException("UIPartActionController.ShowTransfers not found");
            }
            harmony.Patch(showTransfers, postfix: new HarmonyMethod(typeof(TransferBlock), nameof(ShowTransfersPostfix)));
        }

        /// <summary>Whether two parts stand on either side of a pair of ports docked in place and not aligned yet.</summary>
        public static bool Separated(Part a, Part b)
        {
            foreach (ModuleDockingSnap d in ModuleDockingSnap.Drivers)
            {
                if (d != null && d.Separates(a, b))
                {
                    return true;
                }
            }
            return false;
        }

        private static void ShowTransfersPostfix(UIPartActionController __instance, PartResource res, ref bool __result)
        {
            if (!__result || res == null || res.part == null)
            {
                return;
            }
            List<UIPartActionWindow> windows = __instance.windows;
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] != null && Separated(res.part, windows[i].part))
                {
                    __result = false;
                    return;
                }
            }
        }

        /// <summary>Leaves out of the parts a crew transfer offers (GameEvents.onCrewTransferPartListCreated) those on the
        /// other side of a pair of ports docked in place from the Kerbal's part.</summary>
        public static void FilterCrewTransfer(GameEvents.HostedFromToAction<Part, List<Part>> lists)
        {
            Part source = lists.host;
            int removed = 0;
            foreach (List<Part> list in new[] { lists.from, lists.to })
            {
                if (list != null)
                {
                    removed += list.RemoveAll(p => Separated(source, p));
                }
            }
            if (removed > 0)
            {
                ScreenMessages.PostScreenMessage("Kerbals cannot go through ports that are not aligned yet", 5f);
            }
        }
    }
}
