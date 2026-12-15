#region

using System;
using System.IO;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using NebulaModel.Logger;

#endregion

namespace NebulaPatcher;

internal static class DspCoreBridgeLoader
{
    internal const string DspCoreGuid = "org.dspmodding.dspcore";
    private const string StandaloneAdapterGuid = "org.dspmodding.dspcore.nebula-adapter";
    private const string BridgeRelativePath = "bridges/DSPCore.NebulaAdapter.bridge";
    private const string EntryTypeName = "DSPCore.NebulaAdapter.DSPCoreNebulaAdapterPlugin";
    private const string EntryMethodName = "TryActivateEmbeddedBridge";

    private static bool attempted;

    internal static void TryActivate(ManualLogSource logger)
    {
        if (attempted)
        {
            return;
        }
        attempted = true;

        if (!Chainloader.PluginInfos.ContainsKey(DspCoreGuid))
        {
            return;
        }
        if (Chainloader.PluginInfos.ContainsKey(StandaloneAdapterGuid))
        {
            Log.Info("Standalone DSPCore Nebula adapter plugin is already loaded; skipping embedded bridge.");
            return;
        }

        try
        {
            var baseDir = Path.GetDirectoryName(typeof(DspCoreBridgeLoader).Assembly.Location);
            if (string.IsNullOrEmpty(baseDir))
            {
                return;
            }
            var bridgePath = Path.Combine(baseDir, BridgeRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(bridgePath))
            {
                return;
            }

            var assembly = Assembly.Load(File.ReadAllBytes(bridgePath));
            var entryType = assembly.GetType(EntryTypeName, throwOnError: false);
            var activateMethod = entryType?.GetMethod(
                EntryMethodName,
                BindingFlags.Public | BindingFlags.Static,
                null,
                [typeof(ManualLogSource)],
                null);
            if (activateMethod == null)
            {
                Log.Warn($"Embedded DSPCore bridge at '{bridgePath}' does not expose {EntryTypeName}.{EntryMethodName}.");
                return;
            }

            activateMethod.Invoke(null, [logger]);
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to activate embedded DSPCore Nebula bridge: {ex}");
        }
    }
}
