using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace EmergencyEvasion
{
    [BepInPlugin(Guid, "Emergency Evasion", "0.6.3")]
    public class EmergencyEvasionPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.lead.emergencyevasion";

        internal static EmergencyEvasionPlugin Instance;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> Verbose;

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Enabled = Config.Bind("General", "Enabled", true, "自动放置方块拦截炮塔和音波炮。");
            Verbose = Config.Bind("General", "VerboseLog", true, "记录每次放置的详细信息。");

            _harmony = new Harmony(Guid);
            _harmony.PatchAll(typeof(EmergencyEvasionPlugin).Assembly);

            // 如果别的插件已经提前加载了 Settings，这里补一次，避免设置页看不到本模组的开关
            try
            {
                if (Settings.settings != null)
                {
                    SettingsIntegration.AddSetting(Settings.settings);
                }
            }
            catch
            {
            }

            Logger.LogInfo("紧急避险 v0.6.3 已加载");

            // 联机主机端：扫描音波炮，替所有被看到的玩家放块（单人时没有 Tracker，自动空转）
            StartCoroutine(EmergencyPlacement.CannonScanner());
            // 联机主机端：提前扫描炮塔，替远程队友预判放块（避免最后一瞬来不及）
            StartCoroutine(EmergencyPlacement.HostTurretScanner());
            // 联机客机端：扫描炮塔后用 Together 请求主机替自己放块
            StartCoroutine(EmergencyPlacement.ClientTurretScanner());
        }

        private void OnDestroy()
        {
            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
            }
        }

        internal static void Log(string msg)
        {
            if (Instance != null && Verbose != null && Verbose.Value)
            {
                Instance.Logger.LogInfo(msg);
            }
        }

        internal static void Warn(string msg)
        {
            if (Instance != null)
            {
                Instance.Logger.LogWarning(msg);
            }
        }
    }
}
