using HarmonyLib;
using UnityEngine;

namespace EmergencyEvasion
{
    [HarmonyPatch(typeof(SettingsMenu), "Start")]
    internal static class SettingsMenuStartPatch
    {
        private static void Prefix()
        {
            try
            {
                ModOptionsIntegration.TryRegister();
            }
            catch (System.Exception e)
            {
                EmergencyEvasionPlugin.Warn("注册设置页失败: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(TurretScript), "Shoot")]
    internal static class TurretShootPatch
    {
        private static void Prefix(FireInfo info)
        {
            try
            {
                EmergencyPlacement.OnShoot(info);
            }
            catch (System.Exception e)
            {
                EmergencyEvasionPlugin.Warn("炮塔处理异常: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerCamera), "WarnSoundCannon")]
    internal static class SoundCannonWarnPatch
    {
        private static void Postfix(Vector2 pos)
        {
            try
            {
                EmergencyPlacement.OnSoundCannonWarn(pos);
            }
            catch (System.Exception e)
            {
                EmergencyEvasionPlugin.Warn("音波炮处理异常: " + e.Message);
            }
        }
    }
}
