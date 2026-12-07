using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class OnePlayerPlugin : BasePlugin
{
    public const string PluginGuid = "com.chatgpt.oneplayer";
    public const string PluginName = "OnePlayer";
    public const string PluginVersion = "0.1.0-experimental";

    private Harmony _harmony;

    public override void Load()
    {
        _harmony = new Harmony(PluginGuid);
        var patchCount = 0;

        // Lower the lobby minimum. Use reflection so the plugin does not bind
        // to a specific generated interop property signature at compile time.
        var startManager = AccessTools.TypeByName("GameStartManager");
        var update = startManager == null ? null : AccessTools.Method(startManager, "Update");
        if (update != null)
        {
            _harmony.Patch(update, prefix: new HarmonyMethod(
                typeof(OnePlayerPlugin).GetMethod(nameof(LobbyUpdatePrefix), BindingFlags.NonPublic | BindingFlags.Static)));
            patchCount++;
        }
        else Log.LogWarning("GameStartManager.Update not found; lobby minimum patch skipped.");

        // GameManager may be abstract; patch concrete overrides as well.
        var gameManager = AccessTools.TypeByName("GameManager");
        if (gameManager != null)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                catch { continue; }

                foreach (var type in types)
                {
                    if (type == null || !gameManager.IsAssignableFrom(type)) continue;
                    MethodInfo[] methods;
                    try
                    {
                        methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public |
                            BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                            .Where(m => m.Name == "CheckEndCriteria" && !m.IsAbstract).ToArray();
                    }
                    catch { continue; }

                    foreach (var method in methods)
                    {
                        try
                        {
                            _harmony.Patch(method, prefix: new HarmonyMethod(
                                typeof(OnePlayerPlugin).GetMethod(nameof(CheckEndCriteriaPrefix), BindingFlags.NonPublic | BindingFlags.Static)));
                            patchCount++;
                        }
                        catch (Exception ex)
                        {
                            Log.LogWarning($"Could not patch {type.FullName}.{method.Name}: {ex.GetType().Name}");
                        }
                    }
                }
            }
        }
        else Log.LogWarning("GameManager type not found; end-criteria patch skipped.");

        Log.LogInfo($"OnePlayer loaded. Installed {patchCount} patch(es). Private/solo testing only.");
    }

    private static void LobbyUpdatePrefix(object __instance)
    {
        try
        {
            var property = AccessTools.Property(__instance.GetType(), "MinPlayers");
            if (property != null && property.CanWrite)
                property.SetValue(__instance, 1);
        }
        catch { /* fail open: do not interfere with the game's normal update */ }
    }

    // Returning false skips the game's normal end-criteria evaluation only
    // for a host's active one-player match. All other cases run vanilla logic.
    private static bool CheckEndCriteriaPrefix()
    {
        try
        {
            var clientType = AccessTools.TypeByName("AmongUsClient");
            var playerType = AccessTools.TypeByName("PlayerControl");
            if (clientType == null || playerType == null) return true;

            var instance = AccessTools.Property(clientType, "Instance")?.GetValue(null)
                ?? AccessTools.Field(clientType, "Instance")?.GetValue(null);
            if (instance == null) return true;

            var host = ReadBool(instance, "AmHost");
            var started = ReadBool(instance, "IsGameStarted");
            if (!host || !started) return true;

            var players = AccessTools.Property(playerType, "AllPlayerControls")?.GetValue(null)
                ?? AccessTools.Field(playerType, "AllPlayerControls")?.GetValue(null);
            if (players == null) return true;

            var countValue = AccessTools.Property(players.GetType(), "Count")?.GetValue(players)
                ?? AccessTools.Field(players.GetType(), "Count")?.GetValue(players)
                ?? AccessTools.Property(players.GetType(), "Length")?.GetValue(players)
                ?? AccessTools.Field(players.GetType(), "Length")?.GetValue(players);
            if (countValue == null) return true;

            return Convert.ToInt32(countValue) != 1;
        }
        catch { return true; }
    }

    private static bool ReadBool(object target, string name)
    {
        var property = AccessTools.Property(target.GetType(), name);
        var value = property != null ? property.GetValue(target) : AccessTools.Field(target.GetType(), name)?.GetValue(target);
        return value != null && Convert.ToBoolean(value);
    }
}
