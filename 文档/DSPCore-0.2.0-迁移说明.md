# DSP Quality System v0.21.0 — DSPCore 0.2.0 迁移说明

日期：2026-12-18　｜　版本：`0.21.0`　｜　插件 GUID：`dsp.qualitysystem`

> **统一实机验证补记（2026-12-18/19）**：本文件下方“未实机”描述是子任务冻结时的状态。随后总迁移在隔离干净环境补做了真实启动/新档/存读档验收：仅加载 DSPCore 0.2.0、本模组 0.21.0（哈希 `D661D7A9EB4EFD8E60D642D52633CCDF6896A79A22207CF83ECCA67274737BD5`）与只读探针时，16 项 Options、各标签/提示键、Lifecycle Tick 启动轮询、72 个 Harmony 方法、66 条本地化与真实 ExportSidecar 53 B 均通过且日志无 Warning/Error；在加载四个迁移模组 + DSPCore 原生 MechanicalDawn 驱动的真实新档中，向真实星球103/实体1写入品质点7，`ExportSidecar` 写出158 B（planets=1/buildings=1），停游重启后 DSPCore 日志确认侧车块 used（planets=1 entries=1 buildings=1 bytes=158），`QualityData.GetBuildingInc(103,1)` 恢复为7，整个重启日志无 Error/Fatal、本模组归属 Warning 为空。长期玩法/UI/旧档迁移仍未验收，详见工作区 `_analysis/four-mods-dspcore-migration` 的最终报告与证据。

## 1. 结论与范围

本仓库已从「原始 BepInEx 手工接线」迁移为以 **DSPCore 0.2.0** 为底层框架的 DSPCore 原生模组：
`[BepInDependency(DSPCorePlugin.PluginGuid)]` + `DspCore.Bind(this)` 绑定 `ModContext`，配置走 `OptionsSection`/`OptionEntry`，生命周期走 `Lifecycle`，补丁装配走 `Mod.Patch`，诊断走 `DSPCore.Diagnostics`/`Errors`，本地化走 `ModContext.Text`/`Localization`，存档走 `ModContext.Save`（DSPCore `.dspcore` 侧车）。

游戏级 Harmony 补丁与品质数学保持不变（DSPCore 不提供原版 inc 数值表、装配机/矿机/分流器/分拣器/拆除/UI 绘制的等价 API）。本仓库原先就没有 CommonAPI / LDBTool / DSPModSave 的源码引用；本次新增 DSPCore 硬依赖并删掉旧 `.dsv` 尾块存档机制，属于框架层真实迁移，不只是改注释或重命名。

本次**没有启动游戏、没有写入游戏目录、没有运行任何实机存档测试**；验证范围为 Release 编译、离线纯逻辑/静态/PE 元数据审计以及 R2 manifest 打包校验。

## 2. 架构与 API 映射

| 关注点 | 迁移前（v0.20.1） | 迁移后（v0.21.0，DSPCore 0.2.0） | 说明 / 保留内容 |
|---|---|---|---|
| 插件入口 | `[BepInPlugin]`，`Plugin : BaseUnityPlugin` | 增加 `[BepInDependency(DSPCorePlugin.PluginGuid)]`、`[BepInProcess("DSPGAME.exe")]`；`Awake` 调用 `Mod = DspCore.Bind(this)` | GUID `dsp.qualitysystem`、显示名、版本不变（版本升至 `0.21.0`） |
| 显示名 / 成就策略 | 无（未调用任何框架声明） | `Mod.SetDisplayName("qualitysystem.title")`；`Mod.BlockCompetitiveUpload()` | 注册表标题词条；按 DSPCore 建议仅阻断银河系/排行榜竞争上传，保留本地/平台成就 |
| 配置 | `QualityConfig.Init(Config)` 手写 16 个 `cfg.Bind` → `BepInEx.Configuration.ConfigEntry<T>`；仅 `.cfg` 文件 | `QualityConfig.Init(Mod)`：`mod.OptionsSection("quality").ForSettingsPage()` → `OptionEntry<bool/string/int/float>`（`BindBool`/`BindString`/`BindInt`/`BindFloat`） | `[quality]` 段、16 个键名、类型、默认值、`BepInEx\config\dsp.qualitysystem.cfg` 路径不变；`.cfg` 中文描述继续来自 `QualityConfigText.DescriptionOf`；通过 `.ShowInSettings(displayNameKey, order, true)` + `.Tooltip = tipKey` 投影到原版「模组设置」页 |
| 旧 cfg 清理 | `QualityConfig.MigrateCfgLayout(cfg)` 反射清理 `OrphanedEntries`，写 `BoxedValue` | 同一清理逻辑保留，通过 `OptionEntry<T>.Value` 写入（`SaveOnConfigSet=false` 期间），再从 `OptionEntry<T>.Value` 格式化重写 16 键中文布局；`OrphanedEntries` 反射清理保留 | `mod.Config` 仍是插件自己的 BepInEx `ConfigFile`；DSPCore `OptionRuntime` 绑定后经 `ConfigFile.SettingChanged` 更新 `OptionEntry` 缓存 |
| 配置热更新事件 | `QualityConfig.ItemQualityBadges.SettingChanged += OnSettingChanged`（`EventHandler`） | `QualityConfig.ItemQualityBadges.Changed += OnSettingChanged`（DSPCore `OptionEntry<bool>.Changed`，`Action<bool>`）；`Lifecycle.OnDestroyed` 时退订 | 角标开关运行时显隐逻辑保留；其余开关原本即启动时读取/武装，设置页提示注明修改后重启 |
| 本地化 | 无本地化框架（UI 文本直接硬编码中文） | 新增 `QualityLocalization.cs`：`mod.Localization.SetDefaultLanguage("zh-CN")`，`mod.Text(key, "zh-CN"/"en-US", ...)` 注册模组标题、16 项开关的页面标签与提示 | 不改动原补丁里的中文 UI 文案；不新增资源 DLL/Icons（本模组没有 PNG/资源 DLL 需求）。`.cfg` 仍保留完整中文注释 |
| 生命周期 / 每帧逻辑 | `MonoBehaviour.Update()`；无显式 `OnDestroy` | `Lifecycle.OnUpdate(Tick)`（`DspCore.Bind` 后注册）；`Lifecycle.OnDestroyed(OnDestroyed)` | `Tick()` 原样执行：队列告警刷新 → 启动轮询 → 开发热键 → 光环刷新 → `StorageGrids.Tick()`。销毁回调：`P5_TenPointHalo.Shutdown()`、`P6_ItemQualityBadges.Shutdown()`、`Harmony.UnpatchSelf()` |
| Harmony 装配 | `Awake` 内 `new Harmony(GUID); harmony.PatchAll(...)` + 直接调用各 `Apply(harmony)` | 新增 `Patches/PatchRegistry.cs`：`mod.Patch(id: GUID + ":game-hooks", apply: () => InstallGameHooks(harness, host), description: ...)`；回调内部保留原 `harmony.PatchAll(typeof(Plugin).Assembly)` 与全部手工 `Apply(harmony)` 顺序、日志 | DSPCore `PatchRuntime` 在注册时立即执行（DSPCore 已初始化）；补丁异常经 `DSPCore.Errors.ReportException` 上报。所有 `P*.cs` 玩法/UI 补丁仍使用 Harmony |
| 诊断 / 日志 | BepInEx `ManualLogSource`；`QualityEnv.WarnOnce` 只写 BepInEx 日志 | 普通信息日志仍用 BepInEx `Plugin.Log`（DSPCore 未提供通用 info logger）；`WarnOnce` 写日志同时入 `ConcurrentQueue`，由主线程 `Tick` 调用 `DSPCore.Diagnostics.Warn(GUID, "qualitysystem."+key, msg)`；启动/保存/补丁致命异常经 `DSPCore.Errors.ReportException(GUID, e, new ErrorDiagnosticContext(context))` | 工作线程告警不直接写 DSPCore 非线程安全的诊断 `List`；队列在主线程 drain，避免并发写 |
| 存档 | 自研 `.dsv` 尾部内嵌块：`P1_SaveHooks` 挂 `GameData.Export/Import`、`GameSave.SaveCurrentGame/LoadCurrentGame`、`GameData.NewGame`；`QualityBlobCodec` 编解码 | `Mod.Save(QualitySave.ExportSidecar, QualitySave.ImportSidecar, QualitySave.IntoOtherSave)`（默认 `CoreLoadOrder.Postload`）；DSPCore 管理 `<存档名>.dspcore`，本模组拥有自己的块；块内 `QualitySidecarCodec` 写 `[int32 UTF-8 字节长度][UTF-8 JSON]` | `QualitySave.BuildDocument/ApplyDocument` 保留原 JSON 文档 schema 1 与全部节点（`buildings/pools/inputs/storages/splittersV2/sorters/recyclers`）及存档名/银河种子校验；`QualityBlobCodec.cs` 与 `P1_SaveHooks.cs` 已删除。旧 `.dsv` 尾块和旧 `BepInEx\config\DSPQualitySystem` 侧文件**不读取、不迁移** |
| 新档 / 缺失块清理 | `GameData.NewGame` / `Import` postfix 手动 `QualityData.ClearAll()` + patch `ResetState()` | DSPCore 在新游戏、缺块或导入失败时调用 `IntoOtherSave()`：`QualityData.ClearAll()` + `ResetRuntimeState()`（原 resets + 各模块 `ResetState`） | 读档 `ImportSidecar` 先 `ResetRuntimeState()` 再清空并应用文档；`ExportSidecar` 构建文档后由 `BuildDocument` 清空容器保存快照（与旧行为一致） |
| 构建引用 | `BepInEx.Core 5.4.21` NuGet（`PrivateAssets=all`）+ GameLibs 0.10.35.29088 | 移除 `BepInEx.Core`；`<Reference Include="DSPCore">` 指向仓库 `refs\DSPCore.dll`，`<Private>false</Private>`；直接引用 `$(GameDir)\BepInEx\core\BepInEx.dll`（5.4.17.0）与 `0Harmony.dll`（2.5.5.0），均 `Private=false`；GameLibs 保留 | 对齐 DSPCore 0.2.0 二进制基线（AssemblyRef：BepInEx 5.4.17.0 / 0Harmony 2.5.5.0），并防止把参考 DLL 复制进输出/包 |
| 打包元数据 | `tools\r2\manifest.template.json` 依赖 `CommonAPI-CommonAPI-1.6.7` | 依赖 `xiaoye97-BepInEx-5.4.17` + `DSPModding-DSPCore-0.2.0`；描述更新，无 CommonAPI/LDBTool/DSPModSave | R2 README/CHANGELOG 同步更新；`refs\DSPCore.dll` 不进 R2 包 |

### 2.1 仍然保留的 Harmony / 自定义子系统

- **游戏级 Harmony 补丁全部保留**：`Patches\` 下 41 个原有功能补丁文件均在（仅 `P5_TenPointHalo` 新增销毁方法、`P6_ItemQualityBadges` 适配事件并新增销毁退订，另新增 `PatchRegistry.cs`；存档专用的 `P1_SaveHooks.cs` 已移除）：
  - P0：原型表数值改写、矿机/矿脉采集、轨道采集器、装配机品质池、`PickFrom`。
  - P1：建造捕获/优先消耗配套、建造品质绑定、立即建造捕获、施工守卫、未付款预建补付、清理。
  - P3：制造/采集速度、物流塔充电上限、拆除返还。
  - P4：背包/容器隔离与整理、优先消耗、容器格数（已停用的 `P4_StorageGrids` 仍为安全 no-op）。
  - P5：A 类加成（研究站、防御塔、发电机、电力塔范围、弹射器/发射井、喷涂机）、分流器过滤、物品选取器过滤 UI、分拣器过滤/UI、金色光环。
  - P6/P7/P8：筛选设置复制、物品品质角标、喷涂次数、品质回收机、OrbitalRing 条件兼容（反射安装）。
- **自定义业务子系统**：`QualityMath*` 纯数学/曲线/过滤/角标/光环计算、`QualityData*` 每星球并行数组与品质池/过滤侧表/回收机账本、`StorageGrids` 运行时容器扩容与保存收回、`QualitySave` JSON 文档构建/应用、`Diag` 启动自检/开发探针、`QualityEnv` 回合作用域与告警。它们没有 DSPCore 的直接等价 API，刻意保留。
- **未采用 DSPCore 其他能力的理由**：本模组不新增物品/配方/科技 → 不用 Builders/Data/Tabs；品质状态是跨任意原版建筑的并行数组/侧表而非每实体组件 → 不用 Components/PlanetSystems/Stacks/Proliferators；存档是自有复杂状态 → 用 `Mod.Save` 委托保留原 JSON 编解码而非硬套 `SaveAuto<TState>`；开发热键仅在 `DSPQS_DEV=1` 生效、非玩家键位 → 不注册 KeyBinds；无新游戏开局设置 → 不用 NewGameOptions。

## 3. 改动文件清单（相对基线）

**新增**

- `refs\DSPCore.dll`：官方 `DSPModding-DSPCore-0.2.0` 包的 `plugins\DSPCore\DSPCore.dll` 开发期副本，1,425,920 B，SHA256 `C012B06B72F70F653664C62D83BAD51D5BDFA228CE8E560ACE36D8FB9052BCB2`；仅编译引用，不打包。
- `QualityLocalization.cs`：DSPCore `mod.Text` 本地化（标题 + 16 开关标签/提示，zh-CN/en-US）。
- `Patches\PatchRegistry.cs`：DSPCore `Mod.Patch` 托管 Harmony 装配。
- `Save\QualitySidecarCodec.cs`：纯逻辑侧车帧编解码（`[int32 字节长度][UTF-8 JSON]`）。
- `tests\OfflineTests\Checks.SidecarCodec.cs`、`tests\OfflineTests\Checks.MigrationAudit.cs`：新离线测试/审计。
- `文档\DSPCore-0.2.0-迁移说明.md`：本文件。

**修改**

- `Plugin.cs`：DSPCore 绑定、本地化/配置初始化、存档注册、`Lifecycle`、`Mod.BlockCompetitiveUpload`、错误上报；移除 `MonoBehaviour.Update`。
- `QualityConfig.cs`：16 项改为 `OptionEntry<T>` + `OptionsSection("quality").ForSettingsPage()`，保留默认值、中文 cfg 文本与旧键清理。
- `QualityEnv.cs`：告警队列 + `DSPCore.Diagnostics.Warn` 转发。
- `Save\QualitySave.cs`：改为 `ExportSidecar/ImportSidecar/IntoOtherSave` 适配器，保留原文档构建/应用实现。
- `Patches\P5_TenPointHalo.cs`：新增 `Shutdown()` 供 DSPCore 生命周期销毁清理。
- `Patches\P6_ItemQualityBadges.cs`：`SettingChanged` → `OptionEntry.Changed`，新增 `Shutdown()` 退订。
- `DSPQualitySystem.csproj`：版本/描述、直接引用 DSPCore 与 BepInEx 5.4.17/0Harmony，移除 BepInEx.Core 包。
- `tests\OfflineTests\OfflineTests.csproj`、`Program.cs`：替换存档测试为侧车 + 迁移审计（仍 89 checks）。
- `tools\r2\manifest.template.json`、`tools\r2\README.md`、`tools\r2\CHANGELOG.md`、`README.md`、`README-离线依赖.md`、`README-打包说明.md`、`文档\DSP品质系统-MOD说明.md`、`文档\DSP品质系统-MOD开发文档.md`、`.gitignore`：版本/依赖/存档行为/迁移说明更新。

**删除**

- `Save\QualityBlobCodec.cs`（旧 `.dsv` 尾块编解码）。
- `Patches\P1_SaveHooks.cs`（旧存读档/新游戏 Harmony 钩子）。
- `tests\OfflineTests\Checks.SaveBlob.cs`（被侧车 codec 测试替代）。

## 4. 验证结果（无实机运行）

### 4.1 构建

命令：

```powershell
dotnet build DSPQualitySystem.csproj -c Release -p:GameDir="C:\Games\Steam\steamapps\common\Dyson Sphere Program"
```

- 迁移前基线：**0 警告 / 0 错误**。
- 迁移后（执行 `dotnet clean` 后干净重建）：**0 警告 / 0 错误**。
- 产物：`bin\Release\DSPQualitySystem.dll`，**331,264 字节**，SHA256 **`D661D7A9EB4EFD8E60D642D52633CCDF6896A79A22207CF83ECCA67274737BD5`**；`bin\Release` 只有这一个文件（无 `DSPCore.dll` / `BepInEx.dll` / `0Harmony.dll` / `DSPCore.Preloader.dll`）。
- 产物 AssemblyRef（由离线 PE 元数据审计读取）：`mscorlib, BepInEx, DSPCore, 0Harmony, Assembly-CSharp, System.Core, UnityEngine.CoreModule, UnityEngine.UIModule, UnityEngine.UI, UnityEngine.TextRenderingModule, UnityEngine.InputLegacyModule`；无 CommonAPI / LDBTool / DSPModSave / DSPCore.Preloader。
- `refs\DSPCore.dll` SHA256：`C012B06B72F70F653664C62D83BAD51D5BDFA228CE8E560ACE36D8FB9052BCB2`（与官方包一致）。

### 4.2 离线测试

命令：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests\run-tests.ps1
```

- 迁移前基线：**ALL PASS (89 checks)**。
- 迁移后：**ALL PASS (89 checks)**，`TEST PASS`，exit 0。
- 其中保留了 83 条原有品质数学/JSON/SaveGuard/过滤/曲线/角标等检查；替换 6 条旧尾块检查为：
  - 3 条侧车 codec 检查：往返（1 B–200 KB、多字节 UTF-8 字节长度）、拒绝（空/截断/非法长度/超大/非法 UTF-8/位置恢复）、参数校验。
  - 3 条迁移审计：DSPCore 绑定/生命周期/`Mod.Patch`/旧存档钩子已清除；16 个 `OptionsSection` 绑定字面默认值与本地化标签/提示注册；csproj `Private=false`、官方 DLL 哈希、manifest 依赖、已构建 DLL 的 PE 元数据与输出目录无参考 DLL 复制。

### 4.3 打包元数据校验

命令：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\pack-r2modman.ps1`

- `R2 PACKAGE OK`：`dist\DSPQualitySystem-0.21.0-r2modman.zip`，`version=0.21.0`，description 138 chars（≤250），zip 191,111 B，SHA256 `61B023F598EBA5B1F548785FC824A9E0F4DD6A70478E3C6151C4B92A8E248FA1`。
- 包内仅 `manifest.json` / `icon.png` / `README.md` / `CHANGELOG.md` / `BepInEx\plugins\DSPQualitySystem\DSPQualitySystem.dll`；**不含 `DSPCore.dll`**。manifest 依赖 `xiaoye97-BepInEx-5.4.17`、`DSPModding-DSPCore-0.2.0`。

## 5. 已知风险 / 未验证项

1. **未做游戏内验证**：未启动游戏、未写游戏目录。以下均待实机/冒烟验证：DSPCore 0.2.0 下插件加载顺序、Harmony 2.5.5 实际补丁绑定（尤其依赖运行时 API 的补丁）、`.dspcore` 新档保存/读档/自动存档轮转/删档/新游戏清零、旧 `.dsv` 被忽略后原版行为、模组设置页渲染与中英文本地化显示、生命周期回调时序。
2. **存档语义切换的风险**：`ExportSidecar` 由 DSPCore 在 `GameSave.SaveCurrentGame` 成功返回后调用（旧版是在 `GameData.Export` 写流过程中追加尾块）；依赖此时 `GameMain.data` 与内存品质/容器快照仍有效且无其他 Mod 在间隙修改。`ImportSidecar` 在 DSPCore `Postload`（`GameSave.LoadCurrentGame` 成功后）调用而非 `GameData.Import` postfix；依赖此时 `GameMain.data`、工厂/实体池已就绪。`BuildDocument/ApplyDocument` 代码保留但存储宿主/时序已变，需实机回归。
3. **旧存档不兼容（按需求允许）**：v0.20.1 及更早的 `.dsv` 尾块品质点数、旧 `BepInEx\config\DSPQualitySystem\saves\*.json` 全部不会被导入；玩家升级后旧档即使原版可读也不带品质数据。复制新档需 `.dsv` + `.dspcore` 成对携带。
4. **配置迁移边角**：`MigrateCfgLayout` 在 `SaveOnConfigSet=false` 下通过 `OptionEntry<T>.Value` 重放旧 cfg 值并重写文本；依赖 BepInEx `SetSerializedValue`/`SettingChanged` 同步 DSPCore 缓存。静态审计验证了字面默认值与接线，但未在运行时用真实旧版 47 键 cfg 走一遍；`OrphanedEntries` 反射清理沿用旧实现，仍可能受 BepInEx 内部字段更名影响。
5. **设置页与热更新**：16 项从仅 `.cfg` 变为同时出现在原版模组设置页；部分功能仅在启动时决定是否武装补丁（描述已标「重启游戏生效」），玩家若不重启切换，个别开关可能不会立即获得/撤销补丁（`itemQualityBadges` 已订阅 `OptionEntry.Changed` 做运行时隐藏/恢复）。DSPCore 设置页样式/排序/本地化回退未实机目视验证。
6. **诊断边界**：`QualityEnv.WarnOnce` 的 BepInEx 日志仍立即输出；DSPCore 诊断条目只在主线程 `Tick`（`Lifecycle.OnUpdate`）刷新后出现，若 Tick 未运行则该条只留日志。`_warned` 去重集合为迁移前已有的非线程安全 `HashSet`（告警在并行工厂线程上可能竞争），本次未扩大改造范围。
7. **成就策略变化**：调用 `Mod.BlockCompetitiveUpload()` 会按 DSPCore 策略阻断竞争性银河系/排行榜上传（本地/平台成就保留），与其它声明上传策略的模组之间行为未实机验证。
8. **二进制基线**：工程按游戏内 BepInEx 5.4.17.0 / 0Harmony 2.5.5.0 与 DSPCore 0.2.0 编译；若玩家实际运行时更换了 BepInEx/Harmony 版本，仅离线编译与元数据检查覆盖，未测试运行时绑定差异。
9. **打包脚本**：已用 PowerShell 版 `tools\pack-r2modman.ps1` 验证 manifest/zip；未运行需要游戏目录部署的 `build.ps1 -Deploy`、`tools\package.ps1` 默认部署路径（避免写游戏目录），也未运行 `tools\pack-r2modman.py`（本机无可用 Python）。
