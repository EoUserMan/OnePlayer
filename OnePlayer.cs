using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class OnePlayerPlugin : BasePlugin
{
    public const string PluginGuid = "com.chatgpt.oneplayer";
    public const string PluginName = "OnePlayer: Unlimited";
    public const string PluginVersion = "0.1.0-experimental";

    private Harmony _harmony;
    private static OnePlayerPlugin _plugin;

    private static ConfigEntry<int> MaxPlayers;
    private static ConfigEntry<int> Impostors;
    private static ConfigEntry<float> KillCooldown;
    private static ConfigEntry<float> PlayerSpeed;
    private static ConfigEntry<int> DiscussionTime;
    private static ConfigEntry<int> VotingTime;

    private static bool _loggedSoloSuppression;
    private static bool _allowEndCriteriaAfterSoloExile;

    public override void Load()
    {
        _plugin = this;
        _harmony = new Harmony(PluginGuid);

        LoadConfiguration();

        int lobby = PatchLobbyMinimum();
        int endChecks = PatchEndCriteriaMethods();
        int exile = PatchExileWrapUp();
        int options = PatchGameOptions();

        Log.LogInfo(
            $"OnePlayer: Unlimited {PluginVersion} loaded. " +
            $"Lobby: {lobby}; End checks: {endChecks}; " +
            $"Exile: {exile}; Options: {options}.");

        Log.LogInfo("Configuration loaded from BepInEx config.");
    }

    private void LoadConfiguration()
    {
        MaxPlayers = Config.Bind(
            "Unlimited",
            "MaxPlayers",
            15,
            "Desired lobby player count.");

        Impostors = Config.Bind(
            "Unlimited",
            "Impostors",
            3,
            "Desired impostor count.");

        KillCooldown = Config.Bind(
            "Gameplay",
            "KillCooldown",
            30f,
            "Desired kill cooldown in seconds.");

        PlayerSpeed = Config.Bind(
            "Gameplay",
            "PlayerSpeed",
            1f,
            "Desired player speed multiplier.");

        DiscussionTime = Config.Bind(
            "Gameplay",
            "DiscussionTime",
            15,
            "Desired discussion time in seconds.");

        VotingTime = Config.Bind(
            "Gameplay",
            "VotingTime",
            120,
            "Desired voting time in seconds.");
    }

    private int PatchLobbyMinimum()
    {
        var type = AccessTools.TypeByName("GameStartManager");
        var method = type == null ? null : AccessTools.Method(type, "Update");

        if (method == null)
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
                method,
                prefix: new HarmonyMethod(prefix));

            return 1;
        }
        catch (Exception ex)
        {
            Log.LogError($"Lobby patch failed: {ex}");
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
            if (assembly.GetName().Name != "Assembly-CSharp")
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
            catch
            {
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
                    if (method.Name != "CheckEndCriteria" ||
                        method.IsAbstract ||
                        method.ContainsGenericParameters)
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
                    }
                    catch (Exception ex)
                    {
                        Log.LogWarning(
                            $"Could not patch {type.FullName}: {ex.Message}");
                    }
                }
            }
        }

        return count;
    }

    private int PatchExileWrapUp()
    {
        var type = AccessTools.TypeByName("ExileController");
        var method = type == null ? null : AccessTools.Method(type, "WrapUp");

        if (method == null)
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
                method,
                postfix: new HarmonyMethod(postfix));

            return 1;
        }
        catch (Exception ex)
        {
            Log.LogError($"Exile patch failed: {ex}");
            return 0;
        }
    }

    private int PatchGameOptions()
    {
        int count = 0;
        var manager = AccessTools.TypeByName("GameOptionsManager");

        if (manager == null)
        {
            Log.LogWarning("GameOptionsManager not found.");
            return 0;
        }

        try
        {
            var property = AccessTools.Property(
                manager,
                "CurrentGameOptions");

            var setter = property?.GetSetMethod(true);

            if (setter != null)
            {
                var postfix = AccessTools.Method(
                    typeof(OnePlayerPlugin),
                    nameof(OptionsSetterPostfix));

                _harmony.Patch(
                    setter,
                    postfix: new HarmonyMethod(postfix));

                count++;
                Log.LogInfo("Patched CurrentGameOptions setter.");
            }
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Could not patch options setter: {ex.Message}");
        }

        try
        {
            var method = AccessTools.Method(manager, "SetGameOptions");

            if (method != null)
            {
                var postfix = AccessTools.Method(
                    typeof(OnePlayerPlugin),
                    nameof(OptionsSetterPostfix));

                _harmony.Patch(
                    method,
                    postfix: new HarmonyMethod(postfix));

                count++;
                Log.LogInfo("Patched SetGameOptions.");
            }
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Could not patch SetGameOptions: {ex.Message}");
        }

        return count;
    }

    private static void OptionsSetterPostfix(object __0)
    {
        if (__0 == null)
            return;

        ApplyConfiguredOptions(__0);
    }

    private static void ApplyConfiguredOptions(object options)
    {
        SetMember(options, "MaxPlayers", MaxPlayers.Value);
        SetMember(options, "NumImpostors", Impostors.Value);
        SetMember(options, "KillCooldown", KillCooldown.Value);
        SetMember(options, "PlayerSpeedMod", PlayerSpeed.Value);
        SetMember(options, "DiscussionTime", DiscussionTime.Value);
        SetMember(options, "VotingTime", VotingTime.Value);
    }

    private static bool SetMember(object target, string name, object value)
    {
        try
        {
            Type type = target.GetType();

            var property = AccessTools.Property(type, name);

            if (property != null && property.CanWrite)
            {
                object converted = Convert.ChangeType(
                    value,
                    Nullable.GetUnderlyingType(property.PropertyType)
                    ?? property.PropertyType);

                property.SetValue(target, converted);
                return true;
            }

            var field = AccessTools.Field(type, name);

            if (field == null)
                field = AccessTools.Field(type, "<" + name + ">k__BackingField");

            if (field != null)
            {
                object converted = Convert.ChangeType(
                    value,
                    Nullable.GetUnderlyingType(field.FieldType)
                    ?? field.FieldType);

                field.SetValue(target, converted);
                return true;
            }
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning(
                $"Could not set {name}: {ex.GetType().Name}");
        }

        return false;
    }

    private static void LobbyUpdatePrefix(object __instance)
    {
        try
        {
            var property = AccessTools.Property(
                __instance.GetType(),
                "MinPlayers");

            if (property != null && property.CanWrite)
                property.SetValue(__instance, 1);
            else
                AccessTools.Field(
                    __instance.GetType(),
                    "MinPlayers")?.SetValue(__instance, 1);
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning($"Lobby update: {ex.Message}");
        }
    }

    private static void ExileWrapUpPostfix()
    {
        try
        {
            if (IsHostInStartedSoloMatch())
                _allowEndCriteriaAfterSoloExile = true;
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning($"Exile postfix: {ex.Message}");
        }
    }

    private static bool CheckEndCriteriaPrefix()
    {
        try
        {
            if (!IsHostInStartedSoloMatch())
                return true;

            if (_allowEndCriteriaAfterSoloExile)
                return true;

            if (!_loggedSoloSuppression)
            {
                _loggedSoloSuppression = true;
                _plugin?.Log.LogInfo("Solo end criteria temporarily suppressed.");
            }

            return false;
        }
        catch
        {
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

        if (client == null ||
            !ReadBool(client, "AmHost") ||
            !ReadBool(client, "IsGameStarted"))
            return false;

        object players = ReadStaticMember(
            playerType,
            "AllPlayerControls");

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

            return AccessTools.Field(type, name)?.GetValue(null);
        }
        catch
        {
            return null;
        }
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
        if (collection == null)
            return null;

        try
        {
            Type type = collection.GetType();

            var property = AccessTools.Property(type, "Count");

            if (property != null)
                return Convert.ToInt32(property.GetValue(collection));

            var field = AccessTools.Field(type, "Count");

            if (field != null)
                return Convert.ToInt32(field.GetValue(collection));

            if (collection is ICollection systemCollection)
                return systemCollection.Count;

            if (collection is IEnumerable enumerable)
            {
                int count = 0;

                foreach (object item in enumerable)
                    count++;

                return count;
            }
        }
        catch { }

        return null;
    }
}
