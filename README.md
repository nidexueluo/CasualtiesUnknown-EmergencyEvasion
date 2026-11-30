# 紧急避险 / Emergency Evasion

《未知伤亡》（Casualties: Unknown）的 BepInEx 模组：炮塔/天花板炮塔/音波炮即将命中你时，自动从背包找可放置方块，替你在射线前放块挡下攻击。

> 联机支持为实验性：主机端提前预判 + 客机端请求主机放块，需要 Together。

## 功能

- **炮塔 / 天花板炮塔**：炮塔进入 beep（天花板炮塔 Seeing）时，在命中你的射线前放 1 格方块。
- **音波炮**：充能到 4 秒多时，按站/蹲放 4/3 格，盖住身体碰撞体积。
- **自动换手**：主手不是方块时，先塞进空物品栏；没空位才丢弃；脚手架包永远不会被丢。
- **背包容器**：脚手架包/金属废料放在背包里也能识别（直接消耗，不强行换手）。
- **设置页**：QoL 的「紧急避险」页签（总开关 / 无法放置时仍执行 / 详细日志 / 队友没方块时用主机方块）。
- **联机**：
  - 主机端提前扫描所有玩家，替远程队友放块；
  - 客机端通过 Together 的 `SERVER_ItemPlaceBlock` 请求主机替自己放块；
  - 队友没方块时，主机可拿自己的方块兜底（可关）。

## 支持物品

| 物品 | 方块 | 消耗 |
| --- | --- | --- |
| `scaffoldingpack` 脚手架包 | 脚手架（200 HP） | 0.01 耐久 |
| `scrapmetal` 金属废料 | 废料堆（60 HP） | 0.25 耐久（单块需 ≥0.25） |

其他物品（攀爬绳等）不放方块。

## 安装

需要 BepInEx 5.4.23.5（Mono）。

1. 完全退出游戏。
2. 把 `BepInEx/plugins/EmergencyEvasion.dll` 放进游戏目录的 `BepInEx/plugins/`。
3. 启动游戏。

整合包（自带 BepInEx）解压到游戏根目录覆盖即可。

## 设置

- **紧急避险总开关**：QoL 设置页「紧急避险」。
- **无法放置时仍执行**：布娃娃/昏迷/双手受伤时是否仍强制放块。
- **队友没方块时用主机方块**：联机时队友背包没有可用方块，主机是否拿自己的方块替队友放（消耗主机物品）。
- **详细日志**：记录每次放置位置。

没有 QoL 时，设置会退回到游戏设置页的两个 `SettingBool`。

## 联机说明

- 主机装模组：提前扫描炮塔/音波炮，替所有玩家放块；方块由主机 `SetBlock` 并立即同步。
- 客机装模组：本地判断威胁，向主机发 `SERVER_ItemPlaceBlock` 请求；主机不需要装本模组也能处理。
- 客机请求受 Together 服务端校验：主机认为客机昏迷时会拒绝。
- 队友的方块会翻背包容器；如果主机侧没有同步到该物品，则无法替队友放。
- 金属废料 60 HP，挡炮塔会被一枪打碎，但那一枪会被吃掉。

## 从源码构建

源码在仓库根目录（`*.cs`）。需要 .NET Framework 4.7.2 或 Roslyn `csc`，并引用游戏目录下的 BepInEx/Unity 程序集：

```powershell
dotnet build EmergencyEvasion.csproj -p:GameDir="E:\SteamLibrary\steamapps\common\Casualties Unknown"
```

产物：`src/bin/Debug/net472/EmergencyEvasion.dll`。

也可以直接用 Roslyn：

```powershell
csc /target:library /langversion:7.3 /out:EmergencyEvasion.dll `
  /reference:"<GameDir>\BepInEx\core\BepInEx.dll" `
  /reference:"<GameDir>\BepInEx\core\0Harmony.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\Assembly-CSharp.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\UnityEngine.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\UnityEngine.CoreModule.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\UnityEngine.Physics2DModule.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\UnityEngine.AnimationModule.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\UnityEngine.AudioModule.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\UnityEngine.TilemapModule.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\UnityEngine.GridModule.dll" `
  /reference:"<GameDir>\CasualtiesUnknown_Data\Managed\netstandard.dll" `
  src\*.cs
```

## 目录

```
根目录                       C# 源码
  EmergencyEvasionPlugin.cs  插件入口/配置
  EmergencyPlacement.cs      核心：炮塔/音波炮判定与放块
  MpCompat.cs                Together 联机兼容
  SettingsIntegration.cs     游戏设置注入
  ModOptionsIntegration.cs   QoL 设置页注册
  Patches.cs                 Harmony 补丁
dist/                      发布包
```

## 许可

MIT。整合包内的 BepInEx 遵循 LGPL-2.1。

## 免责声明

模组会消耗背包里的脚手架/金属废料，并可能在异常状态下放块。联机行为依赖 Together 版本，使用前请备份存档。
