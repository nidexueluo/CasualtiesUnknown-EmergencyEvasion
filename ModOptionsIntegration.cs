using System;
using System.Reflection;

namespace EmergencyEvasion
{
    /// <summary>
    /// Optional integration with QoL's mod options menu (the same tab system
    /// that QoL Item Search uses). Reflection keeps QoL an optional dependency.
    /// </summary>
    internal static class ModOptionsIntegration
    {
        private const string Category = "紧急避险";

        private static bool _registered;
        private static bool _failed;

        public static void TryRegister()
        {
            if (_registered || _failed) return;

            try
            {
                Type menuType = FindType("QoL_Unknown.ModOptionsMenu");
                Type definitionType = FindType("QoL_Unknown.ModOptionDefinition");
                if (menuType == null || definitionType == null) return; // QoL not loaded; retry later

                MethodInfo boolFactory = definitionType.GetMethod(
                    "Bool",
                    new Type[]
                    {
                        typeof(string), typeof(string), typeof(string),
                        typeof(string), typeof(bool), typeof(Action<bool>)
                    });

                MethodInfo register = menuType.GetMethod("Register", new Type[] { definitionType });
                if (boolFactory == null || register == null)
                {
                    _failed = true;
                    EmergencyEvasionPlugin.Warn("QoL 设置页 API 不匹配，改用游戏页开关");
                    return;
                }

                RegisterBool(boolFactory, register,
                    "emergencyevasion.enabled",
                    "启用紧急避险",
                    "总开关。关闭后炮塔、天花板炮塔、音波炮都不会自动放方块。",
                    EmergencyEvasionPlugin.Enabled.Value,
                    SetEnabled);

                RegisterBool(boolFactory, register,
                    "emergencyevasion.placeanyway",
                    "无法放置时仍执行避险",
                    "处于布娃娃、昏迷、双手受伤等无法正常放置方块的状态时，是否仍允许模组代为放置方块。",
                    SettingsIntegration.AllowWhenUnableIfLoaded,
                    SetAllowWhenUnable);

                RegisterBool(boolFactory, register,
                    "emergencyevasion.verbose",
                    "记录详细日志",
                    "在 BepInEx 日志里记录每次放置的方块位置，排障用。",
                    EmergencyEvasionPlugin.Verbose.Value,
                    SetVerbose);

                RegisterBool(boolFactory, register,
                    "emergencyevasion.hostblocks",
                    "队友没方块时用主机方块",
                    "联机时队友背包里没有可用方块，是否允许主机拿自己的脚手架/废料替队友放块。会消耗主机物品。",
                    SettingsIntegration.UseHostBlocksIfLoaded,
                    SetUseHostBlocks);

                _registered = true;
                EmergencyEvasionPlugin.Log("紧急避险设置页已注册");
            }
            catch (Exception e)
            {
                EmergencyEvasionPlugin.Warn("注册紧急避险设置页失败: " + e.Message);
            }
        }

        private static void RegisterBool(
            MethodInfo factory,
            MethodInfo register,
            string id,
            string label,
            string description,
            bool defaultValue,
            Action<bool> apply)
        {
            object option = factory.Invoke(null, new object[]
            {
                id, label, description, Category, defaultValue, apply
            });
            if (option == null) return;
            register.Invoke(null, new object[] { option });
        }

        private static void SetEnabled(bool value)
        {
            if (EmergencyEvasionPlugin.Enabled != null) EmergencyEvasionPlugin.Enabled.Value = value;
        }

        private static void SetAllowWhenUnable(bool value)
        {
            SettingsIntegration.SetAllowWhenUnable(value);
        }

        private static void SetUseHostBlocks(bool value)
        {
            SettingsIntegration.SetUseHostBlocks(value);
        }

        private static void SetVerbose(bool value)
        {
            if (EmergencyEvasionPlugin.Verbose != null) EmergencyEvasionPlugin.Verbose.Value = value;
        }

        private static Type FindType(string fullName)
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type type = assemblies[i].GetType(fullName);
                if (type != null) return type;
            }
            return null;
        }
    }
}
