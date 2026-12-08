using System;
using System.Collections;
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
    public const string PluginVersion = "0.3.0-experimental";

    private Harmony _harmony;
    private static OnePlayerPlugin _plugin;

    private static bool _loggedSoloSuppression;
    private static bool _loggedExileRelease;
    private static bool _allowEndCriteriaAfterSoloExile;

    public override void Load()
    {
        _plugin = this;
        _harmony = new Harmony(PluginGuid);

        int patchedLobby = PatchLobbyMinimum();
        int patchedEndChecks = PatchEndCriteriaMethods();
        int patchedExile = PatchExileWrapUp();

        Log.LogInfo(
            $"OnePlayer {PluginVersion} loaded. " +
            $"Lobby patches: {patchedLobby}; " +
            $"end-criteria patches: {patchedEndChecks}; " +
            $"exile patches: {patchedExile}. Private testing only.");

        if (patchedEndChecks == 0)
            Log.LogWarning("No CheckEndCriteria method was patched.");

        if (patchedExile == 0)
            Log.LogWarning("ExileController.WrapUp was not patched. Exile release is inactive.");
    }

    private int PatchLobbyMinimum()
    {
        var startManager = AccessTools.TypeByName("GameStartManager");
        var update = startManager == null
            ? null
            : AccessTools.Method(startManager, "Update");

        if (update == null)
        {
            Log.LogWarning("GameStartManager.Update not found.");
            return 0;
        }

        try
        {
            var prefix = AccessTools.Method(
                typeof(OnePlayerPlugin),
                nameof(LobbyUpdatePrefix));

            _harmony.Patch(
                update,
                prefix: new HarmonyMethod(prefix));

            Log.LogInfo("Patched GameStartManager.Update.");
            return 1;
        }
        catch (Exception ex)
        {
            Log.LogError($"Could not patch lobby update: {ex}");
            return 0;
        }
    }

    private int PatchEndCriteriaMethods()
    {
        int count = 0;

        var gameManager = AccessTools.TypeByName("GameManager");
        var prefix = AccessTools.Method(
            typeof(OnePlayerPlugin),
            nameof(CheckEndCriteriaPrefix));

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!string.Equals(
                assembly.GetName().Name,
                "Assembly-CSharp",
                StringComparison.Ordinal))
                continue;

            Type[] types;

            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).ToArray();
            }
            catch (Exception ex)
            {
                Log.LogWarning(
                    $"Could not enumerate assembly: {ex.GetType().Name}");
                continue;
            }

            foreach (var type in types)
            {
                if (type == null)
                    continue;

                MethodInfo[] methods;

                try
                {
                    methods = type.GetMethods(
                        BindingFlags.Instance |
                        BindingFlags.Static |
                        BindingFlags.Public |
                        BindingFlags.NonPublic |
                        BindingFlags.DeclaredOnly);
                }
                catch
                {
                    continue;
                }

                foreach (var method in methods)
                {
                    if (!string.Equals(
                        method.Name,
                        "CheckEndCriteria",
                        StringComparison.Ordinal))
                        continue;

                    if (method.IsAbstract || method.ContainsGenericParameters)
                        continue;

                    bool relevant =
                        (gameManager != null &&
                         gameManager.IsAssignableFrom(type)) ||
                        type.Name.IndexOf(
                            "GameFlow",
                            StringComparison.OrdinalIgnoreCase) >= 0 ||
                        type.Name.IndexOf(
                            "GameManager",
                            StringComparison.OrdinalIgnoreCase) >= 0;

                    if (!relevant)
                        continue;

                    try
                    {
                        _harmony.Patch(
                            method,
                            prefix: new HarmonyMethod(prefix));

                        count++;

                        Log.LogInfo(
                            $"Patched end criteria: {type.FullName}.{method.Name}");
                    }
                    catch (Exception ex)
                    {
                        Log.LogWarning(
                            $"Could not patch {type.FullName}.{method.Name}: " +
                            $"{ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }

        return count;
    }

    private int PatchExileWrapUp()
    {
        var exileType = AccessTools.TypeByName("ExileController");

        var wrapUp = exileType == null
            ? null
            : AccessTools.Method(exileType, "WrapUp");

        if (wrapUp == null)
        {
            Log.LogWarning("ExileController.WrapUp not found.");
            return 0;
        }

        try
        {
            var postfix = AccessTools.Method(
                typeof(OnePlayerPlugin),
                nameof(ExileWrapUpPostfix));

            _harmony.Patch(
                wrapUp,
                postfix: new HarmonyMethod(postfix));

            Log.LogInfo("Patched ExileController.WrapUp.");
            return 1;
        }
        catch (Exception ex)
        {
            Log.LogError($"Could not patch ExileController.WrapUp: {ex}");
            return 0;
        }
    }

    private static void LobbyUpdatePrefix(object __instance)
    {
        try
        {
            // A new lobby resets the special post-exile permission.
            _allowEndCriteriaAfterSoloExile = false;
            _loggedSoloSuppression = false;
            _loggedExileRelease = false;

            var property = AccessTools.Property(
                __instance.GetType(),
                "MinPlayers");

            if (property != null && property.CanWrite)
            {
                property.SetValue(__instance, 1);
                return;
            }

            var field = AccessTools.Field(
                __instance.GetType(),
                "MinPlayers");

            if (field != null)
                field.SetValue(__instance, 1);
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning(
                $"Could not update lobby minimum: {ex.GetType().Name}");
        }
    }

    // Called after the exile animation's WrapUp method.
    // This allows the game's normal end checks to run after solo exile.
    private static void ExileWrapUpPostfix()
    {
        try
        {
            if (!IsHostInStartedSoloMatch())
                return;

            _allowEndCriteriaAfterSoloExile = true;

            if (!_loggedExileRelease)
            {
                _loggedExileRelease = true;

                _plugin?.Log.LogInfo(
                    "Solo exile completed. Normal end-criteria checks are now allowed.");
            }
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning(
                $"Could not release end criteria after exile: {ex.GetType().Name}");
        }
    }

    private static bool CheckEndCriteriaPrefix(MethodBase __originalMethod)
    {
        try
        {
            if (!IsHostInStartedSoloMatch())
                return true;

            // After the solo exile, let the game's original logic decide
            // whether to show the normal game-over screen.
            if (_allowEndCriteriaAfterSoloExile)
                return true;

            if (!_loggedSoloSuppression)
            {
                _loggedSoloSuppression = true;

                _plugin?.Log.LogWarning(
                    $"Suppressed solo end criteria at " +
                    $"{__originalMethod?.DeclaringType?.FullName}." +
                    $"{__originalMethod?.Name}.");
            }

            return false;
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning(
                $"End-criteria check failed open: {ex.GetType().Name}");

            return true;
        }
    }

    private static bool IsHostInStartedSoloMatch()
    {
        var clientType = AccessTools.TypeByName("AmongUsClient");
        var playerType = AccessTools.TypeByName("PlayerControl");

        if (clientType == null || playerType == null)
            return false;

        object client = ReadStaticMember(clientType, "Instance");

        if (client == null)
            return false;

        if (!ReadBool(client, "AmHost") ||
            !ReadBool(client, "IsGameStarted"))
            return false;

        object players = ReadStaticMember(
            playerType,
            "AllPlayerControls");

        if (players == null)
            return false;

        int? count = ReadCollectionCount(players);

        return count.HasValue && count.Value == 1;
    }

    private static object ReadStaticMember(Type type, string name)
    {
        try
        {
            var property = AccessTools.Property(type, name);

            if (property != null)
                return property.GetValue(null);

            var field = AccessTools.Field(type, name);

            if (field != null)
                return field.GetValue(null);
        }
        catch { }

        return null;
    }

    private static bool ReadBool(object target, string name)
    {
        try
        {
            var property = AccessTools.Property(
                target.GetType(),
                name);

            object value = property != null
                ? property.GetValue(target)
                : AccessTools.Field(
                    target.GetType(),
                    name)?.GetValue(target);

            return value != null && Convert.ToBoolean(value);
        }
        catch
        {
            return false;
        }
    }

    private static int? ReadCollectionCount(object collection)
    {
        try
        {
            Type type = collection.GetType();

            var countProperty = AccessTools.Property(type, "Count");

            if (countProperty != null)
                return Convert.ToInt32(countProperty.GetValue(collection));

            var countField = AccessTools.Field(type, "Count");

            if (countField != null)
                return Convert.ToInt32(countField.GetValue(collection));

            var lengthProperty = AccessTools.Property(type, "Length");

            if (lengthProperty != null)
                return Convert.ToInt32(lengthProperty.GetValue(collection));

            var lengthField = AccessTools.Field(type, "Length");

            if (lengthField != null)
                return Convert.ToInt32(lengthField.GetValue(collection));

            if (collection is ICollection systemCollection)
                return systemCollection.Count;

            if (collection is IEnumerable enumerable)
            {
                int count = 0;

                foreach (object ignored in enumerable)
                    count++;

                return count;
            }
        }
        catch { }

        return null;
    }
}
