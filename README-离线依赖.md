# 离线依赖说明（历史包，v0.21.0 更新）

> **v0.21.0（DSPCore 0.2.0 迁移）**：当前工程不再引用 `BepInEx.Core 5.4.21` / `HarmonyX 2.7` NuGet 包。`DSPQualitySystem.csproj` 直接引用游戏目录的 `BepInEx\core\BepInEx.dll`（5.4.17.0）与 `BepInEx\core\0Harmony.dll`（2.5.5.0），并引用仓库内 `refs\DSPCore.dll`（官方 DSPCore 0.2.0，SHA256 `C012B06B72F70F653664C62D83BAD51D5BDFA228CE8E560ACE36D8FB9052BCB2`，`<Private>false</Private>`，只编译不随包发布）。因此构建机需要游戏安装目录（`-p:GameDir=...` 或 `DSP_GAME_DIR`），或至少有对应的 `BepInEx\core` 与 UnityEngine 引用。运行时由玩家安装的 `DSPModding-DSPCore 0.2.0` 提供 `DSPCore.dll`。NuGet 现在只需要 `DysonSphereProgram.GameLibs 0.10.35.29088-r.0` 与 `Microsoft.NETFramework.ReferenceAssemblies 1.0.2`（离线缓存仍可用）。以下为旧离线包内容说明。

本包是从 `DSPQualitySystem-0.17.1-src.zip` 里单独拆出来的第三方离线依赖：

- `tools\nuget-local\` —— 11 个离线 NuGet 包（BepInEx.Core / GameLibs / HarmonyX / MonoMod / net472 参考程序集等），约 23 MB
- `tools\unity-refs\` —— 69 个 UnityEngine 引用 DLL，约 5 MB

**用途**：没装游戏、或没有可用外网 NuGet 源时，让 `build.ps1` 能编译出 `DSPQualitySystem.dll`。

**用法**：把本包的 `tools\` 目录解压 / 合并到仓库根目录（与 `DSPQualitySystem.csproj` 同级），然后正常执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

**注意**：仓库根目录的 `.gitignore` 已经忽略 `tools/nuget-local/` 与 `tools/unity-refs/`，解压后不会被误提交。
这些文件不是本项目版权，请勿上传、勿再分发。
