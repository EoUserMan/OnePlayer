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
    public const string PluginVersion = "0.2.0-experimental";

    private Harmony _harmony;
    private static OnePlayerPlugin _plugin;
    private static bool _loggedSoloSuppression;

    public override void Load()
    {
        _plugin = this;
        _harmony = new Harmony(PluginGuid);

        int patchedLobby = PatchLobbyMinimum();
        int patchedEndChecks = PatchEndCriteriaMethods();

        Log.LogInfo(
            $"OnePlayer {PluginVersion} loaded. Lobby patches: {patchedLobby}; " +
            $"end-criteria patches: {patchedEndChecks}. Private testing only.");

        if (patchedEndChecks == 0)
            Log.LogWarning("No CheckEndCriteria method was patched. The solo-end prevention is inactive.");
    }

    private int PatchLobbyMinimum()
    {
        var startManager = AccessTools.TypeByName("GameStartManager");
        var update = startManager == null ? null : AccessTools.Method(startManager, "Update");

        if (update == null)
        {
            Log.LogWarning("GameStartManager.Update not found; lobby minimum was not changed.");
            return 0;
        }

        try
        {
            var prefix = AccessTools.Method(typeof(OnePlayerPlugin), nameof(LobbyUpdatePrefix));
            _harmony.Patch(update, prefix: new HarmonyMethod(prefix));
            Log.LogInfo("Patched GameStartManager.Update.");
            return 1;
        }
        catch (Exception ex)
        {
            Log.LogError($"Could not patch GameStartManager.Update: {ex}");
            return 0;
        }
    }

    // Search the game's Assembly-CSharp for every concrete CheckEndCriteria
    // implementation. The previous build only searched GameManager subclasses,
    // which can miss the actual game-flow implementation in some versions.
    private int PatchEndCriteriaMethods()
    {
        int count = 0;
        var gameManager = AccessTools.TypeByName("GameManager");
        var prefix = AccessTools.Method(typeof(OnePlayerPlugin), nameof(CheckEndCriteriaPrefix));

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!string.Equals(assembly.GetName().Name, "Assembly-CSharp", StringComparison.Ordinal))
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
                Log.LogWarning($"Could not enumerate {assembly.GetName().Name}: {ex.GetType().Name}");
                continue;
            }

            foreach (var type in types)
            {
                if (type == null) continue;

                MethodInfo[] methods;
                try
                {
                    methods = type.GetMethods(
                        BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.DeclaredOnly);
                }
                catch
                {
                    continue;
                }

                foreach (var method in methods)
                {
                    if (!string.Equals(method.Name, "CheckEndCriteria", StringComparison.Ordinal))
                        continue;
                    if (method.IsAbstract || method.ContainsGenericParameters)
                        continue;

                    // Prefer game-flow / GameManager methods. This also includes
                    // implementations whose declaring type is not a GameManager subclass.
                    bool relevant =
                        (gameManager != null && gameManager.IsAssignableFrom(type)) ||
                        type.Name.IndexOf("GameFlow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        type.Name.IndexOf("GameManager", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (!relevant) continue;

                    try
                    {
                        _harmony.Patch(method, prefix: new HarmonyMethod(prefix));
                        count++;
                        Log.LogInfo($"Patched end criteria: {type.FullName}.{method.Name}");
                    }
                    catch (Exception ex)
                    {
                        Log.LogWarning(
                            $"Could not patch {type.FullName}.{method.Name}: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }

        return count;
    }

    private static void LobbyUpdatePrefix(object __instance)
    {
        try
        {
            var property = AccessTools.Property(__instance.GetType(), "MinPlayers");
            if (property != null && property.CanWrite)
            {
                property.SetValue(__instance, 1);
                return;
            }

            var field = AccessTools.Field(__instance.GetType(), "MinPlayers");
            if (field != null)
                field.SetValue(__instance, 1);
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning($"Could not set lobby MinPlayers: {ex.GetType().Name}");
        }
    }

    // Returning false skips only the normal end-criteria check when this client
    // is the host of an active match with exactly one player. It does not change
    // the impostor count or the "0 impostors" intro text.
    private static bool CheckEndCriteriaPrefix(MethodBase __originalMethod)
    {
        try
        {
            if (!IsHostInStartedSoloMatch())
                return true;

            if (!_loggedSoloSuppression)
            {
                _loggedSoloSuppression = true;
                _plugin?.Log.LogWarning(
                    $"Suppressed solo end-criteria evaluation at {__originalMethod?.DeclaringType?.FullName}." +
                    $"{__originalMethod?.Name}. Impostor count and role display are not modified.");
            }

            return false;
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning($"Solo end-criteria check failed open: {ex.GetType().Name}: {ex.Message}");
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

        if (!ReadBool(client, "AmHost") || !ReadBool(client, "IsGameStarted"))
            return false;

        object players = ReadStaticMember(playerType, "AllPlayerControls");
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
            var property = AccessTools.Property(target.GetType(), name);
            object value = property != null
                ? property.GetValue(target)
                : AccessTools.Field(target.GetType(), name)?.GetValue(target);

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
