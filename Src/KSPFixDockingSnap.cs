using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace com.github.lhervier.ksp.fix.dockingsnap
{
    /// <summary>
    /// Reads the settings and installs the patches, once, when KSP starts: from then on, two vessels dock where they
    /// stand, and nothing goes through their ports until the player has aligned them. Lives until KSP quits.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class KSPFixDockingSnap : MonoBehaviour
    {
        private const string HarmonyId = "com.github.lhervier.ksp.fix.dockingsnap";

        private void Start()
        {
            // A once-only addon is destroyed with the main menu otherwise, and its GameEvents subscription with it.
            DontDestroyOnLoad(gameObject);
            Settings.Load();
            string version = typeof(KSPFixDockingSnap).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            Log.Info($"Version {version}, log level {Log.Level}");

            Harmony harmony = new Harmony(HarmonyId);
            // Nothing is docked in place unless the transfers through the ports can be held back until they are aligned.
            try
            {
                TransferBlock.Install(harmony);
                GameEvents.onCrewTransferPartListCreated.Add(OnCrewTransferPartListCreated);
                DockInPlace.Install(harmony);
                Log.Info("Vessels docked where they stand, ports aligned by the player");
            }
            catch (Exception e)
            {
                harmony.UnpatchAll(HarmonyId);
                GameEvents.onCrewTransferPartListCreated.Remove(OnCrewTransferPartListCreated);
                Log.Error($"Could not install the patches, vessels dock as in the stock game: {e}");
            }
        }

        private void OnDestroy()
        {
            GameEvents.onCrewTransferPartListCreated.Remove(OnCrewTransferPartListCreated);
        }

        // GameEvents take no static handler.
        private void OnCrewTransferPartListCreated(GameEvents.HostedFromToAction<Part, List<Part>> lists)
        {
            TransferBlock.FilterCrewTransfer(lists);
        }
    }
}
