using System;
using System.Collections.Generic;
using HarmonyLib;

namespace EmergencyEvasion
{
    internal static class SettingsIntegration
    {
        public const string SettingName = "emergencyplaceanyway";
        public const string UseHostBlocksName = "emergencyusehostblocks";

        public static bool AllowWhenUnable
        {
            get
            {
                try
                {
                    SettingBool setting = Settings.Get<SettingBool>(SettingName);
                    return setting == null || setting.value;
                }
                catch
                {
                    return true;
                }
            }
        }

        /// <summary>Read the value without forcing Settings.LoadSettings() (safe during settings-menu construction).</summary>
        public static bool AllowWhenUnableIfLoaded
        {
            get
            {
                try
                {
                    if (Settings.settings == null) return true;
                    for (int i = 0; i < Settings.settings.Count; i++)
                    {
                        SettingBool setting = Settings.settings[i] as SettingBool;
                        if (setting != null && setting.name == SettingName) return setting.value;
                    }
                }
                catch
                {
                }
                return true;
            }
        }

        public static bool UseHostBlocks
        {
            get
            {
                try
                {
                    SettingBool setting = Settings.Get<SettingBool>(UseHostBlocksName);
                    return setting == null || setting.value;
                }
                catch
                {
                    return true;
                }
            }
        }

        public static bool UseHostBlocksIfLoaded
        {
            get
            {
                try
                {
                    if (Settings.settings == null) return true;
                    for (int i = 0; i < Settings.settings.Count; i++)
                    {
                        SettingBool setting = Settings.settings[i] as SettingBool;
                        if (setting != null && setting.name == UseHostBlocksName) return setting.value;
                    }
                }
                catch
                {
                }
                return true;
            }
        }

        internal static void AddSetting(List<Setting> list)
        {
            if (list == null) return;

            if (FindSetting(list, SettingName) == null)
            {
                SettingBool setting = new SettingBool();
                setting.name = SettingName;
                setting.category = Setting.SettingCategory.Game;
                setting.value = true;
                setting.apply = Settings.SaveSettings;
                // 插到最前面：游戏页很长，放末尾容易被折叠在下面看不到
                list.Insert(0, setting);
            }

            if (FindSetting(list, UseHostBlocksName) == null)
            {
                SettingBool hostBlocks = new SettingBool();
                hostBlocks.name = UseHostBlocksName;
                hostBlocks.category = Setting.SettingCategory.Game;
                hostBlocks.value = true;
                hostBlocks.apply = Settings.SaveSettings;
                list.Insert(Math.Min(1, list.Count), hostBlocks);
            }
        }

        private static Setting FindSetting(List<Setting> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].name == name) return list[i];
            }
            return null;
        }

        internal static void EnsureLocaleKeys()
        {
            if (Locale.currentLang == null) return;
            if (Locale.currentLang.other == null)
            {
                Locale.currentLang.other = new Dictionary<string, string>();
            }

            bool zh = !string.IsNullOrEmpty(Locale.currentLangName)
                && Locale.currentLangName.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

            Locale.currentLang.other["gameset" + SettingName] = zh
                ? "无法放置时仍执行避险"
                : "Evade even when unable to place";

            Locale.currentLang.other["gameset" + SettingName + "dsc"] = zh
                ? "处于布娃娃、昏迷、双手受伤等无法正常放置方块的状态时，是否仍允许模组代为放置方块。开启后可能在异常状态下强制放块。"
                : "Allow the mod to place blocks while ragdolled, unconscious, or otherwise unable to place normally.";

            Locale.currentLang.other["gameset" + UseHostBlocksName] = zh
                ? "队友没方块时用主机方块"
                : "Use host blocks for teammates";

            Locale.currentLang.other["gameset" + UseHostBlocksName + "dsc"] = zh
                ? "联机时队友背包里没有可用方块，是否允许主机拿自己的脚手架/废料替队友放块。会消耗主机物品。"
                : "When a teammate has no usable blocks, allow the host to use its own scaffolding/scrap for them. Consumes host items.";
        }

        internal static void SetUseHostBlocks(bool value)
        {
            try
            {
                SettingBool setting = Settings.Get<SettingBool>(UseHostBlocksName);
                if (setting == null) return;
                setting.value = value;
                Settings.SaveSettings();
            }
            catch
            {
            }
        }

        internal static void SetAllowWhenUnable(bool value)
        {
            try
            {
                SettingBool setting = Settings.Get<SettingBool>(SettingName);
                if (setting == null) return;
                setting.value = value;
                Settings.SaveSettings();
            }
            catch
            {
            }
        }
    }

    [HarmonyPatch(typeof(Settings), "DefaultSettings")]
    internal static class DefaultSettingsPatch
    {
        private static void Postfix(List<Setting> __result)
        {
            try
            {
                SettingsIntegration.AddSetting(__result);
            }
            catch (Exception e)
            {
                EmergencyEvasionPlugin.Warn("注入设置失败: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(Locale), "LoadLanguage")]
    internal static class LocaleLoadPatch
    {
        private static void Postfix()
        {
            try
            {
                SettingsIntegration.EnsureLocaleKeys();
            }
            catch
            {
            }
        }
    }

    [HarmonyPatch(typeof(SettingsMenu), "SelectTab", new Type[] { typeof(Setting.SettingCategory) })]
    internal static class SettingsTabPatch
    {
        private static void Prefix()
        {
            try
            {
                if (Locale.currentLang == null) Locale.LoadLanguage();
                SettingsIntegration.EnsureLocaleKeys();
            }
            catch
            {
            }
        }
    }
}
