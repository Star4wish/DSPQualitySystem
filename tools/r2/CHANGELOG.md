# Changelog

## 0.24.0

- **方案 1 — 增产剂品质抬高喷涂上限**（新增 `QualityData.SprayerTank.cs`、`Patches/P6_SprayerCatalyst.cs`）：
  - 喷涂机记录罐内增产剂的平均品质并随 `.dspcore` 侧车持久化（`sprayerTanks`）；高品增产剂可抬高喷涂上限（Mk.I `1→4`、Mk.II `2→6`、Mk.III `4→9`），叠加 10 点喷涂机额外 +1 后最高可达 10 点。
  - `incAbility` 仅在喷涂计算期间临时生效，在 `Finalizer` 中还原为原版 `1/2/4`，不会污染 `.dsv`。
- **方案 2 — 喷涂机 25% 原料拆解返料**（重构 `QualityData.Recycler.cs`、`Patches/P7_Recycler.cs`）：
  - 非增产剂可合成物品从喷涂机上方催化剂带（`incBeltId`）送入，按主配方 25% 拆解返还等品质原料（不额外 +1 品质，液体等同普通物品），从下方货物带（`cargoBeltId`）吐出。
  - 新增持久化输出队列 `q` 与满带背压机制；纯原矿与 0 点物品安全跳过。
- **采集系原矿附点上限抬至 7 点**（`QualityMath.MinerRollsOf`）：
  - 公式调整为 `floor(品质/2) + (≥8 ? 1 : 0) + (≥10 ? 1 : 0)`，上限 7（`0–1→0, 2–3→1, 4–5→2, 6–7→3, 8–9→5, 10→7`），覆盖采矿机、大型采矿机、抽水机、原油萃取站与轨道采集器。
- **全建筑职阶差异化品质词条**（新增 `Patches/P9_ClassBonuses.cs`，更新 `QualityMath.ExtraBonuses.cs`、`P3_Speed.cs`、`P5_PowerGen.cs`、`P5_TurretFireRate.cs`、`P0_OrbitalCollector.cs`）：
  - 矿机/大矿机/油井：速度 + 矿脉损耗降低（10 点 -50%）。
  - 轨道采集器：采集速度 + 0..7 产物附点。
  - 物流塔：充电 + 航速（2.00×）+ 曲速/运力（半曲线 1.50×）。
  - 防御塔（6 类）：射速（2.00×）+ 伤害（半曲线 1.50×，`Finalizer` 还原）。
  - 发电机：出力 + 燃料热效率（2.00×）+ 射线接收站暖机加速与透镜省耗（10 点 50%）。
  - 能量枢纽：充/放电功率（2.00×）。
  - 战场分析基站：工作/维修速度（2.00×）+ 建造/拾取范围（半曲线 1.50×）。
- **四处盲区修复**：
  - 补全研究站矩阵合成模式（新增 `Patches/P0_LabAssemble.cs`，更新 `P0_Env.cs`、`P0_PickFrom.cs`、`P5_SorterFilter.cs`、`QualityEnv.cs`）。
  - 修复行星护盾平均品质分母遗漏 0 点护盾发生器的 bug（`P9_RemainingBonuses.cs`）。
  - 更新 7 类已有窗口品质条并新增弹射器、发射井、能量枢纽、战场分析基站 4 类窗口品质条（`P9_WindowQualityBadges.cs`）。
  - 补全轨道采集器采集速度加成（`P0_OrbitalCollector.cs`）。
- **临时兼容层（待回滚）**：
  - 新增 `DspCoreCompat.cs` 双 ABI 兼容层：因 DSPCore 开发者尚未将最新 `0.3.0`（`ModContext.Save.Register`）上传至 R2，临时兼容 R2 现行版 `DSPModding-DSPCore-0.3.0`（`AssemblyVersion 0.0.0.0`，`ModExtensions.Save`）。待 R2 更新 DSPCore 后将移除该兼容层。
- **测试与文档**：离线测试增至 **101 checks**（新增 `Checks.V0240.cs`）；版本号升至 **0.24.0**；重写 R2 `manifest.template.json` 与 `README.md`；保持 20 项玩家配置键不变。

## 0.23.0

- **升级到 DSPCore 0.3.0**（前置依赖改为 `DSPModding-DSPCore-0.3.0`，编译引用 `refs\DSPCore.dll` 更新为官方 0.3.0，SHA256 `6C438A30…CF906E`）：
  - 入口 API 适配：`Mod.SetCompetitiveUploadBlocked()`（原 `BlockCompetitiveUpload`）、`Mod.Save.Register(load, save)`（原 `Mod.Save(...)`）、`Mod.Patch(id, apply, p => p.Description = ...)`、`Mod.ReportException` / `Mod.Warn`（原 `DSPCore.Errors` / `DSPCore.Diagnostics`）、`Mod.Localization.SetText`（原 `mod.Text`）。
  - 配置页 API 适配：`OptionSection.ShowInSettings()`、`OptionEntry.DisplayName/Tooltip/Order/CanReset/ShowInSettings()`；16 个开关的键名、默认值与 cfg 文本不变。
- **消耗优先级 HUD 修复**（左上角「优先高品」提示）：
  - 主菜单不再显示，进入游戏后才创建；打开科技树（T）时不再压住「科技 / 升级」页签。
  - 提示下移到 (16,-64)，CanvasScaler 跟随 `UICanvasScalerHandler.uiLayoutHeight`，与游戏 UI 同坐标/缩放单位。
- 版本号统一为 0.23.0（`Plugin.VERSION`、csproj `Version/AssemblyVersion/FileVersion`、R2 manifest）。

## 0.21.0

- **DSPCore 0.2.0 原生迁移**：
  - 入口声明 `[BepInDependency(DSPCorePlugin.PluginGuid)]`，`Awake` 通过 `DspCore.Bind(this)` 获取 `ModContext`；不再依赖 CommonAPI / LDBTool / DSPModSave；按 DSPCore 建议调用 `Mod.BlockCompetitiveUpload()`（只阻断银河系/排行榜竞争上传，保留本地/平台成就）。
  - 16 个玩家配置键改为 DSPCore `OptionsSection("quality").ForSettingsPage()` + `OptionEntry<T>`（原 `[quality]` 段、键名、默认值与 cfg 中文注释/旧键清理逻辑保留），新增中英文本地化标签/提示并显示在原版「设置 → 模组设置」页。
  - 每帧轮询/热键/光环刷新/容器泵改由 `Lifecycle.OnUpdate` 驱动；销毁清理改由 `Lifecycle.OnDestroyed` 驱动（解除 Harmony、释放光环对象、退订角标事件）。
  - Harmony 游戏补丁原样保留（品质数表、采集/生产/建造/过滤/角标/光环等业务没有 DSPCore 等价 API），安装入口收敛到 DSPCore `Mod.Patch("dsp.qualitysystem:game-hooks", ...)`，纳入 DSPCore 补丁清单与错误诊断。
  - 告警/启动异常改走 DSPCore `Diagnostics` / `Errors`；工作线程告警先入线程安全队列、由主线程 tick 刷新，避免并发写 DSPCore 诊断表。
  - **存档切换为 DSPCore Saves 侧车**：`Mod.Save(QualitySave.ExportSidecar, ImportSidecar, IntoOtherSave)`，品质数据写入 `<存档名>.dspcore` 的独立块（保留原 JSON schema 1 的全部字段、存档名/种子校验；块内帧为 `[int32 UTF-8 字节长度][UTF-8 JSON]`）。删除旧 `.dsv` 尾部内嵌块读写器 `QualityBlobCodec` 与 `P1_SaveHooks`（`GameData.Export/Import`、`GameSave.Save/LoadCurrentGame`、`GameData.NewGame` 钩子）。**不迁移 v0.20.1 及更早存档的品质数据**。
  - 工程改为引用 `refs\DSPCore.dll`（官方 0.2.0，SHA256 `C012B06B…2BCB2`，`Private=false`，不入包）及游戏内 `BepInEx 5.4.17` / `0Harmony 2.5.5` 运行时程序集；移除 `BepInEx.Core` NuGet 引用。R2 manifest 依赖改为 `xiaoye97-BepInEx-5.4.17` + `DSPModding-DSPCore-0.2.0`。
  - 离线测试更新为侧车 codec 测试 + DSPCore 迁移静态/PE 元数据审计（共 89 checks 全部通过）。
  - 未执行游戏内运行验证；详见仓库 `文档\DSPCore-0.2.0-迁移说明.md` 的已知风险与未验证项。

## 0.20.1

- **星环（OrbitalRing）兼容修复（仅检测到该 Mod 时启用，全反射不硬依赖）**：
  - `ShareStorageForOrbitalStation` 把共享空间库存并入站点仓储时，对整栈总点数做了 `(short)` 强转，几万点会溢出成负数（表现为「共享空间取货点数为负、下游产物不带点数」）；transpiler 把该方法内两处 `conv.i2` 放宽为 `conv.i4`。
  - 太空船坞（6257）直送太空电梯的勘探船（6280）点数丢失：共享存储里该物品的键往往在调用前已被上一次同步删除，而兼容补丁只登记「已存在的键」；现在对不存在的键也登记 `CountBefore=0` 占位，调用后新建的键即可正常补点。
  - 修复回收机探针/账本被并行喷涂 tick 并发写普通字典导致的 `non-concurrent collections … corrupted`：探针改 `ConcurrentDictionary`、账本加统一锁。
- **调试输出收口（release 默认静默）**：所有周期性的 `effective=` 计数、光环统计、回收机探针、星环搬运明细、立即建造绑定、品质角标刷新、分拣器诊断等改为仅在 `DSPQS_DEV=1` 时输出；普通游玩只保留启动 `armed` 行、一次性 `[Audit]` 自检与必要的 `[save]` 行。
- 修复 `powerrange.tick` 在星球卸载/加载瞬间的空引用告警（补 `factory.planet == null` 守卫）。
- 离线测试 89 checks 全过。

## 0.20.0

- **战场分析基站建造崩溃修复**：反编译确认崩溃点为 `ConstructionModuleComponent.PreLaunchDrone` 对 `prebuildPool[buildTargets[0].objectId]` 的无界索引；新增 `P1_ConstructionGuard`，在原版方法前校验并整理 build/repair 目标表（丢弃已回收/已摧毁/未付清的失效目标、压缩目标组、重算计数），健康目标表行为不变。
- **星环新增生产建筑产物带点数**：星环把 `produced[]` 搬进共享空间/电梯仓储时只给熔炼配方补固定 4 点；新增 `P8_OrbitalRingCompat`（仅检测到 `ProjectOrbitalRing` 时安装），按实际搬运件数从本 Mod 品质池取点写回，熔炼只补高于 4 点的部分、封顶 10 点/件。
- **轨道采集器产物带点数**：`StationComponent.UpdateCollection` 只写 `count` 不写 `inc`；新增 `P0_OrbitalCollector` 按转移量补 `storage[i].inc`。
- **品质数据线程安全**：单槽静态星球缓存被并行工厂 tick 写坏后整颗星球点数读成 0、读档才恢复；改为线程局部缓存 + 代际失效 + `ConcurrentDictionary` + 每星球锁，并新增 `QualityMath.TakeStackAbove` 整叠取点纯函数。
- 补回仓库缺失的 `Save\QualityBlobCodec.cs`（否则工程无法编译），修正 `.gitignore` 的 `save/` 规则误吞源码目录。

## 0.19.2

- **品质筛选设置随「复制/粘贴」与蓝图一起走**：四向分流器的每口规则、分拣器的品质阈值，现在在 Shift 复制、Ctrl+C / Ctrl+V 与蓝图复制粘贴时都会各自保留（此前只有建筑本身的品质点数会跟随，筛选规则永远回到默认）。新增补丁 `Patches\P6_FilterCopy.cs`（11 个 Harmony 挂点）：建筑设置走 `BuildingParameters.CopyFromFactoryObject` / `PasteToFactoryObject` 与 `PlanetFactory.CopyBuildingSetting` / `PasteBuildingSetting`；蓝图走**两段式**通道——`BuildTool_BlueprintPaste.CreatePrebuilds()` prefix 先从 `BlueprintBuilding.parameters` 解出筛选块（日志 `bp-stage queued=N buildings=M`），再在 `PlanetFactory.AddPrebuildDataWithComponents` postfix 按 protoId 绑到 prebuildId（`bp-stage prebuild id=.. proto=.. kind=.. min=..`），最后由 `AddEntityDataWithComponents` postfix 写到落地实体；筛选块本身由 `BuildingParameters.ToParamsArray` / `FromParamsArray` / `GenerateBlueprintData` 三处挂点写成 `parameters` 尾部的魔数块（magic `0x51465042` 即 `QFPB`、version 1、kind 1=四向分流器 / 2=分拣器、protoId、rule0..3、min），随 `.bp` 文件持久化。
- 修复**分拣器从储物仓抓货会丢品质点数**：真根因是储物仓分支把「实体 id」当成 `storagePool` 的下标用了（原版要先 `entityPool[entityId].storageId` 映射再取 `storagePool[storageId]`），命中空组件导致读到 `grids=0`、按 0 点放行。同时删掉 `lastEmptyItem` 缓存门控（阈值或物品过滤一改立即生效，「只设品质阈值、不选物品」也能生效）、补 `NotifyStorageChange()` 让仓库界面立刻刷新（此前取走货后界面残留旧货、要重开才消失）。
- **关闭「储物舱随品质扩容」**：`QualityConfig.StorageQualityGridsValue` 改为 `false`，行为等同删除该功能（代码与旧存档兼容逻辑保留），修掉打开仓库界面时的 `System.IndexOutOfRangeException at UIStorageGrid._OnUpdate()` 崩溃；启动日志改为 `[QSystem][storage] NOT ARMED (storageQualityGrids=false; vanilla containers)`，旧存档尾部残留的 overflow 数据读档时静默忽略（只 WarnOnce），不再写回。
- 新增 DEV 诊断探针（仅 `DSPQS_DEV=1` 输出，正常游戏静默）：`storage-pick`、`pick-return`、`inserter-hold`、`stack-insert2`、`cargo-insert`、`insert-into`、`bp-stage`、`blueprint block written (save)` / `blueprint block read` 等，用于定位取货点数与蓝图块读写。
- 离线测试 94 → **88 checks**（撤回 v0.19.1「喷涂次数按品质分级」那组 6 条 checks）。
- 构建：`DSPQualitySystem.dll` **298,496** 字节 / SHA256 `A0BE6EBF3EEF1BB587C7EB6BA0FD32FEEFFDD8F7C98DC58C2B5308298775A8C7` / `2026-10-31 21:46:49`；启动自检 `[QSystem][filtercopy] armed=True reason=patched 11/11 (BuildingParameters copy/paste/apply + Copy/PasteBuildingSetting + blueprint params/save/load + prebuild stage)`。

- **诊断输出默认关闭（v0.19.2 整理）**：所有 `[Probe][…]` 与 DEV 调试探针（`storage-probe` / `storage-pick` / `pick-return` / `inserter-hold` / `stack-insert*` / `insert-into` / `cargo-insert` / `bp-stage` / `blueprint block read|written`）改为**只在 `DSPQS_DEV=1` 时输出**；普通游玩只剩启动 `armed` 行、一次性 `[Audit]` 自检、`effective=` 每 200 次与 `[save]` 行。

## 0.19.1

- 修复**读档后制造台首批产物点数偏低**：制造台的「本批原料点数」（`inputLevel`）以前只存在内存里，存档再读回就丢了 —— 读档后该值回落为 `-1`，首批产物按「0 点原料」算（日志 `in=0`）。现在写进行星节点 `"inputs":[{"e":entityId,"l":level}]`，读档时 `SetInputLevel` 恢复（修后 `in=6`）；旧档没有该节点直接跳过，存档 schema 仍是 1。
- 制造台每批原料点数由原版**整除截断改为四舍五入**（`QualityMath.BatchInputLevel`）：用户报的「10 点制造台喂 6 点原料却出 7 点产物」是 5 件共 29 点、`int(29/5)=5` 再 +2 得 7；改成 half-up 后 `31/5=6`，产物 8 点。取各输入槽最小值的规则不变。
- **增产剂可用次数按每件品质点数分级**（原来恒为 1）：0–2 点 → 1 次、3–4 → 2、5–6 → 4、7–8 → 5、9 → 7、10 → 10。`ItemProto.HpMax` 仍固定为 1（罐内单位 = 次数），由新的 `P6_SprayUses` 在插入的四个路径上「插前快照 + 插后补差」把每件净增补到表值；Mk.I/II/III 每次喷涂加的点数（`ItemProto.Ability` = 1/2/4）**不变**，此版只动「可用次数」。
- 修复**取回喷涂剂会凭空复制**：取回改由 prefix 接管，按每台喷涂机的账本 `"sprayuses":[{"e","i","u"}]` 反推件数，取回件数夹到 **≤ 投入件数**；旧档没有账本时按 `uses/10` 保守回退。清空喷涂机（`ClearItems_Spraycoater`）同时清账本。
- 分拣器品质阈值过滤**覆盖范围补齐**：0.18.0 只拦传送带取货，储物仓 / 机器产物口 / 弹射器 / 发射井里的低品质货仍会被抓走。现在传送带拦 `CargoPath.TryPickItem` 的两个带 filter 重载，其余来源由 `PlanetFactory.PickFrom(uint,…)` prefix 覆盖（storage / assembler / ejector / silo），机器产物口只做「下一件点数不够就拦」、不消耗产物池点数；物流塔 / 研究站 / 电站明确跳过并在 `bySource=` 里可见。与 `P0_PickFrom` 互斥（来源=assembler 时原样放行给它）。
- 无新增 cfg 键（仍 16 个）、存档 schema 向后兼容（行星节点仅新增可选 `inputs` / `sprayuses`）；离线测试 86 → 94 条。

## 0.19.0

- **三种增产剂的可用喷涂次数统一改为 1 次**（原版 12 / 24 / 60）：改写在 `ItemProto.HpMax`，插入 / 取出 / tooltip 三条原版路径自动一致；旧档罐内旧「次数」读档时按 `ceil(次数 ÷ 原版次数)` 折算成件数（日志如 `604 vanilla spray times (60/item) -> 11 items`），不会读档后喷出巨量；存档哈希校验期间临时还原原版值，避免误报「数据异常」弹窗。
- 新增**品质回收机**（复用原版喷涂机 2313）：回收通道是喷涂机的**催化剂（增产剂）进料带**（原版放 1141/1142/1143 的那一侧）——喷涂机通电时，进料带上单件点数 ≥1 的非增产剂物品（即任意带点数的货物）被**整叠消耗销毁**，点数记入该机账号，**每 4 点 = 1 次喷涂次数**灌进原版喷槽（1143，容量 600 次），超出容量的点数留在账号；未喷涂的 0 点货物整叠原样放行。默认阈值 1（`QualityRecyclerMath.DefaultMinPerItem`，内部开关 `P7_Recycler.MinPerItemValue`、非 cfg 键）——兑换本身亏损（4 点只换 1 次喷涂次数、1 次最多值 3 点），无需用阈值防套利；改成 3 即回到「只收 Mk.III 喷过的」。物品带侧照常喷涂、互不影响；喷槽满 600 次时暂停回收（耗尽后自动恢复）。账号写进存档尾部的 `"recyclers"` 节点（`{"e","p","c"}`）、跨读档保留；拆机后 1200 tick 清理。
- 无新增 cfg 键（仍 16 个）、存档 schema 向后兼容（行星节点仅新增可选 `recyclers`，旧档无此键照常读、早期 `"o"` 字段读档忽略）；离线测试 82 → 86 条。

## 0.18.0

- 修复**发电功率没变化**：旧安装包里的 DLL 实际是 v0.11.10（其中没有任何发电补丁，v0.12.0 才加入），本版重新构建；风力/光伏/地热/火力/射线接收站在 10 点时真实达到 2.00× 功率。
- 新增**供电范围加成**：电力塔类建筑（感应塔 / 无线输电塔 / 配电站，按 `PrefabDesc.isPowerNode` 判定）的连接距离与覆盖半径随同一条品质曲线放大（10 点 = 2.00×），构建落成与读档后都生效、按 prefab 原值幂等重算。
- **制造台升品概率改用速度/充电/发电那张每点曲线**：1/4/7/10 点 = 2.5%/10%/30%/100%，7–9 点额外再判一次、10 点必 +2，掷骰结构不变（分馏塔仍单掷）。
- **矿机产出点数改为确定性**：判定次数 = 点数 ÷ 2 且每次必定成功 —— 2 点固定 +1、4 点固定 +2、10 点固定 +5；大型采矿机同规则。
- 修复**材料不足时的白色虚影补付后按 0 点落成**：新增补付观察，建成时按实际被扣材料物品的品质点数落成（与材料当场充足一致）。
- 无新增 cfg 键（仍 16 个）、存档 schema 不变；离线测试 78 → 82 条。

## 0.17.1

- 修复**四向分流器品质过滤仍会放过无品质物品**：品质判据改为「每件点数 = 栈总 inc ÷ 栈件数」（原版 `Cargo.inc` 是整栈总点数，旧版直接拿它比阈值，多件低品栈被误放行）。
- 修复分流器**规则口泄漏**：有规则即完全接管（不再因输入优先级/优先级预设/上方储物仓/`input0==0` 让路给原版）；命中规则只进规则口、口满原地等待；未命中规则只去**没有设规则**的口，原版 `outFilter` 彻底不参与路由（v0.17.0 的 first-fit 兜底路径已删除）。
- 修复**在物品选取器里点物品却不写规则**（旧版只在开关已开时才写，导致只留下原版被写脏的 `outFilter`）；现在点物品即按该物品写入规则。
- 修复**分拣器品质阈值形同虚设**：同样改为按每件点数比较；整栈取货与原版 `filter` 语义不变，`min=0` 时原版等价。
- 无新 cfg 键、存档 schema 仍为 1（`splittersV2` / `sorters` 不变）；离线测试 72 → 78 条。

## 0.17.0

- 品质过滤编辑器迁入**原版「物品选取」窗口**：点分流器的过滤圆 / 分拣器的过滤按钮打开选取器后，底部出现品质设置行（分流器：`口A 品质分流 [开/关] 物品: xxx [-] ≥N [+]`；分拣器：`品质阈值 [-] ≥N [+]`），网格里点物品仍走原版流程。
- 修复分流器窗口里旧品质过滤面板「点不到」的问题：旧面板整份删除，改用真按钮控件。
- 修复**大型采矿机放置后品质点数丢失**（背包分支建造现在也能拿到实际消耗物品的点数）。
- 修复 **Shift+左键「立即建造」仍造出 0 点建筑**（瞬时消费窗口 + 落成时按物品匹配绑定点数）。
- 离线测试 66 → 72 条。

## 0.16.1

- 四向分流器改为**逐输出口规则**（物品 + 品质 ≥N），替代 0.13 的「品质优先」；分拣器新增品质阈值。
- 旧「品质优先」勾选框、标题后缀与 F3 热键退役。
- 过滤 UI 实际未接线的问题修复（补丁注册 + 面板布局）。

## 0.16.0

- 修复大型采矿机（采集站型建筑）不给矿加品质。
- 修复 Shift+左键立即建造丢品质点数。
- 修复增产模式的额外产物品质被取货抵消。

## 0.15.0

- cfg 精简为 16 个玩家开关，全部中文注释；其余平衡参数改为内置常量。
- 新增 cfg 自愈：旧版本残留键会被整份重写清掉，只留 16 键并保留玩家当前值。
- 删除「屏幕描边」与「蓝图携带品质」两个功能（后者经用户判定为错误方向）。
- 调试热键移出 cfg，改为环境变量 `DSPQS_DEV=1` 开启。
- 开发文档重写为纯净版（功能/配置/实现/兼容性）。

## 0.14.0

- 新增物品品质角标（储物仓/背包/手持提示），支持数字/圆点/两者与显示阈值。
- 角标配色压暗，避免 10 点金色在泛光下发白。

## 0.13.2

- 四向分流器面板内新增「品质优先」勾选框，位置与遮挡问题修复。
- A 类五件套（研究站/防御塔/发电机/弹射器/发射井）逐项实机数值验证。

## 0.13.0

- 新增储物仓「品质质变格数」（按点数扩容，溢出物品存存档尾部）。
- 新增四向分流器「品质优先」（输入槽按品质重排）。

## 0.11.11

- 品质数据从侧文件改为内嵌 `.dsv` 尾部，不再产生额外存档文件。
