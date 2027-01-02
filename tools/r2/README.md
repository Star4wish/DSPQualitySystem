# DSP 品质系统 · DSP Quality System

> **把戴森球计划的增产剂点数，重构成一套 0–10 级的品质经济：高品增产剂抬高喷涂上限，采集建筑最高保底 +7 点，生产升品与全职阶词条联动，废品可拆解返料。**

适用于 **Dyson Sphere Program 0.10.35 + BepInEx 5.4.17** ｜ 当前版本 **v0.24.0** ｜ 前置依赖 **DSPCore 0.3.0**

不新增物品、不新增配方、不需要新建筑。品质点数随你的物品、建筑和产线一路流动，保存在 DSPCore 管理的 `<存档名>.dspcore` 侧车中。

> **关于 DSPCore 0.3.0 兼容性的临时说明**：DSPCore 开发者尚未将最新 `0.3.0`（`ModContext.Save.Register`）上传至 R2。本版本内置了一个**临时双 ABI 兼容层**，可同时运行在 **R2 现行版 DSPCore 0.3.0** 与**最新开发版 DSPCore 0.3.0** 上；待 R2 上 DSPCore 更新至新版后该兼容层将按计划回滚。

---

## 一、核心亮点

- **两条品质线互相咬合**：原料／货物自带品质点数，建筑物品也带品质点数；用高品建筑物品落成的机器本身就是高品质建筑。
- **高品增产剂突破喷涂上限**：增产剂自身品质会进入喷涂罐账本并抬高喷涂上限（Mk.I `1→4`、Mk.II `2→6`、Mk.III `4→9`），满 10 点喷涂机还可概率再 +1，最高直达 10 点。
- **采集系保底附点抬至 7 点**：采矿机、大型采矿机、抽水机、原油萃取站与轨道采集器按 `向下取整(建筑品质/2)` 附点，并在 **8 级与 10 级各额外 +1**，满 10 点保底 **+7**。
- **按建筑职阶差异化品质词条**：不再只是单纯提速——矿脉节矿、物流塔航速/运力、防御塔伤害、燃料热效率、射线接收站省透镜、能量枢纽功率、战场分析基站建造/拾取范围全部参与品质成长。
- **喷涂机 25% 原料拆解回收**：不想留的可合成物品可从喷涂机**上方催化剂带**送入，按主配方 **25% 返还等品质原料**（无额外 +1，液体等同普通物品），从**下方货物带**吐出，满带自动背压暂停并跨读档保留队列。
- **全流程分流筛选与可视化**：四向分流器逐口规则过滤、分拣器品质阈值过滤（含研究站矩阵模式取货），规则随复制/粘贴与蓝图携带；11 类建筑窗口标题品质条、物流塔槽位角标、物品品质角标与满品金色光环齐全。

---

## 二、品质点数从哪来

### 1. 增产剂与喷涂上限（高品增产剂可抬帽）

喷涂机给物品设定品质点数时**只升不降**。**投入的增产剂瓶自身品质**会写入该喷涂机的罐内平均品质账本（跨读档保留），直接抬高该档增产剂能喷出的上限：

| 增产剂 | 0 品常规喷涂上限 | 投入高品质增产剂后最高上限 | 叠加 10 点喷涂机额外 +1 后 |
|---|---:|---:|---:|
| 增产剂 Mk.I | **1 点** | 最高 **4 点** | 最高 **5 点** |
| 增产剂 Mk.II | **2 点** | 最高 **6 点** | 最高 **7 点** |
| 增产剂 Mk.III | **4 点** | 最高 **9 点** | 最高 **10 点** |

- 默认喷涂次数档位为 `balanced`（Mk.I / II / III = **4 / 8 / 16 次**），可在配置 `sprayUsesPreset` 中切换为 `vanilla`（12 / 24 / 60 次）或 `hardcore`（1 / 1 / 1 次）。
- 高品质喷涂机按自身品质曲线提供额外 **+1 点** 概率（10 点必 +1，结果封顶 10 点，不额外消耗喷涂次数）。

### 2. 采集系建筑：保底附点上限 7 点

采矿机、大型采矿机、抽水机、原油萃取站与轨道采集器，产出的原矿按**建筑自身品质**确定性附点（非概率，保底发放）：

公式：`floor(建筑品质 / 2) + (建筑品质 ≥ 8 ? 1 : 0) + (建筑品质 ≥ 10 ? 1 : 0)`，上限 **7**。

| 采集建筑品质 | 每件原矿附点 |
|---:|---:|
| 0–1 | 0 |
| 2–3 | **+1** |
| 4–5 | **+2** |
| 6–7 | **+3** |
| 8–9 | **+5**（基础 4 + 8 级奖励 1） |
| **10** | **+7**（基础 5 + 8 级奖励 1 + 10 级奖励 1） |

### 3. 生产建筑与研究站矩阵模式：继承原料 + 概率升品

熔炉、制造台、化工厂、研究站（矩阵合成模式）在生产一批产物时按两步结算：

1. **继承原料品质**：各输入槽按整批总点数四舍五入求每件平均品质，多路原料**取最低的一路**。
2. **建筑自身升品判定**：
   - 0 点：不升品，仅继承原料。
   - 1–9 点：按当前品质曲线的概率整批 +1；**7–9 点每批两次独立判定**（最多 +2）。
   - **10 点：整批必定 +2**（封顶 10 点）。

- **分馏塔特例**：产物继承输入液体品质，只做**一次**基础概率判定，不享受 7 点以上双判或 10 点必 +2。

---

## 三、品质曲线与全职阶建筑加成

### 1. 共享品质曲线（默认 `smooth`）

所有建筑品质词条与生产升品概率共用同一张曲线，可在配置 `qualityCurve` 中切换：

| 品质点数 | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | **10** |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **`smooth`（默认）** | 0% | 5% | 10% | 15% | 22% | 30% | 40% | 52% | 65% | 80% | **100%** |
| `classic`（经典） | 0% | 2.5% | 5% | 7.5% | 10% | 15% | 20% | 30% | 40% | 60% | **100%** |

> 曲线值即「相对 0 点的加成比例」和「单次升品判定概率」。例如 `smooth` 下 10 点 = **2.00×**（副词条使用半曲线 `HalfCurveFactor`，10 点 = **1.50×**）。

### 2. 按建筑职阶差异化品质词条

| 建筑职阶 | 主词条（全曲线，10 点最高 2.00×） | 副词条 / 额外效果 |
|---|---|---|
| **制造台 / 熔炉 / 化工 / 等** | 工作速度 `×factor` | 升品概率（7–9 点双判，10 点必 +2） |
| **采矿机 / 大型采矿机 / 原油萃取站** | 采集速度 `×factor` | 矿脉消耗降低 `1/factor`（10 点 **节矿 -50%**）+ 原矿附点 `0..7` |
| **抽水机** | 采集速度 `×factor` | 原矿附点 `0..7`（无矿脉损耗） |
| **轨道采集器** | 采集速度 `×factor` | 产物附点 `0..7` |
| **行星 / 星际物流塔** | 充电上限 `×factor`、运输机/飞船航速 `×factor` | 曲速速度 / 运载量 `HalfCurveFactor`（10 点 **1.50×**） |
| **研究站** | 科研速度 `×factor`（研究模式）/ 合成速度 `×factor`（矩阵模式） | 矩阵模式支持继承与升品，叠层产物质量正确传递 |
| **防御塔（6 类）** | 开火射速 `×factor` | 伤害 `HalfCurveFactor`（10 点 **1.50×**） |
| **燃料发电机 / 风光地热** | 发电功率 `×factor` | 燃料发电机热效率 `×factor`（同等燃料发更多电，10 点燃料消耗减半） |
| **射线接收站** | 功率 `×factor` | 暖机加速 + 引力透镜省耗（10 点 **50% 概率不扣透镜**） |
| **能量枢纽** | 充/放电功率 `×factor` | — |
| **电磁轨道弹射器 / 垂直发射井** | 发射速度 `×factor` | 飞行轨道与弹药不变 |
| **喷涂机** | 额外 +1 品质概率（10 点 100%） | 罐内高品增产剂抬高喷涂上限；兼职 25% 原料拆解 |
| **战场分析基站** | 工作/维修速度 `×factor` | 建造范围 / 拾取范围 `HalfCurveFactor`（10 点 **1.50×**） |
| **电力节点（感应塔/无线塔/配电站）** | 连接距离与覆盖半径 `×factor`（常开） | — |
| **分拣器 / 配送器** | 运行速度提升 | — |
| **行星护盾** | 按全星有效护盾发生器（含 0 品）平均品质提升充能与上限 | — |

### 3. 别把建筑品质和原料品质混在一起

- **建筑自身品质**：提供上表中的速度、节矿、航速、伤害、热效率、范围等加成，不额外按 3.5× 扣电。
- **原料品质（沿用原版增产机制）**：增产模式每点原料提供 +10% 额外产出（10 点 = +100%），加速模式每点 +25% 工作速度（10 点 = 3.5×），同时工作耗电每点 +25%（10 点 = **3.5×**）。两层加成彼此乘算。

---

## 四、喷涂机 25% 原料拆解回收

复用原版喷涂机（2313），无需新机器：

- **怎么进料**：将**非增产剂的可合成物品**送入喷涂机的**上方催化剂带（`incBeltId`）**。
- **怎么返还**：按该物品**主配方原料的 25%** 拆解返还（**不额外 +1 品质**，保留原本每件品质点数；液体与常规物品一视同仁）。
- **从哪吐出**：拆解出来的原料直接从喷涂机的**下方货物带（`cargoBeltId`）**依次吐出；下方传送带满时自动背压暂停，未吐完的输出队列写入存档并在读档后继续吐料。
- **安全边界**：0 点或无合成配方的纯原矿不会被吞掉。

---

## 五、品质筛选、UI 与建造细节

- **四向分流器**：点击输出口过滤圆圈，在原版物品选取器底部设置「物品 + 最低品质 ≥N」。一旦任意口设了品质规则，整台分流器即由品质规则接管（命中规则只走规则口，未命中只走无规则空口）。
- **分拣器**：打开面板设阈值，或用 `Shift + 右键` 循环 0–10、`Ctrl + Shift + 右键` 清零；已完整支持研究站矩阵模式取货、传送带、储物仓、机器产物口、弹射器与发射井。
- **复制与蓝图**：`Shift` 复制、`Ctrl+C/V` 与蓝图均保留品质筛选规则；**蓝图不保存建筑自身品质**，落成品质取决于粘贴时实际消耗的建筑物品。
- **全职阶窗口品质条与角标**：覆盖装配台、矿机、研究站、发电机、防御塔、物流塔、喷涂机、弹射器、发射井、能量枢纽、战场分析基站共 11 类窗口及悬停简讯，物流塔槽位显示平均品质角标；物品角标覆盖背包、储物仓与手持提示，10 点建筑显示金色光环。
- **建造消耗优先级**：默认优先消耗手里/背包里品质最高的同类建筑物品；游戏内可用 `LeftAlt + Q` 循环切换（`auto` / `high` / `low` / `zero`）。白色虚影补付、立即建造、拆除返还均保留原品质点数。
- **建筑物品分格**：默认在背包与通用储物容器中按品质分格存放（非建筑物品始终按原版合并），容器格数保持原版不变。

---

## 六、安装、存档与卸载

### 安装

1. 准备 **Dyson Sphere Program 0.10.35** 与 **BepInEx 5.4.17**。
2. 安装前置 **DSPModding-DSPCore 0.3.0**（无需 CommonAPI、LDBTool、DSPModSave）。
3. 通过 r2modman／Thunderstore 安装 **DSPQualitySystem**，或将 `DSPQualitySystem.dll` 放入 `BepInEx\plugins\DSPQualitySystem\`。

### 存档提醒

> **v0.21.0 起，品质数据存储在 `<存档名>.dspcore` 侧车中（与 `.dsv` 同目录）。**
>
> - 备份、复制或分享存档时，请务必同时带上 **`.dsv` 与同名 `.dspcore`**。
> - **v0.20.1 及更早版本的旧品质存档不迁移**。

### 卸载

删除 `DSPQualitySystem.dll` 即可；原版 `.dsv` 存档仍可正常读取，建筑回归普通属性，无丢物或坏档风险。

---

## 七、配置项（共 20 项）

可在「**设置 → 模组设置 → DSP Quality System**」或 `BepInEx\config\dsp.qualitysystem.cfg` 的 `[quality]` 段调整（热键与部分开关即时生效，其余**重启游戏生效**）：

| 配置键 | 默认值 | 说明 |
|---|---|---|
| `isolateBuildingStacks` | `true` | 背包里的建筑物品按每件品质分格 |
| `isolateStorageContainers` | `true` | 通用储物容器里的建筑物品按品质分格（需上一项开启） |
| `speedBonus` | `true` | 制造与采集速度加成 |
| `chargeBonus` | `true` | 物流塔充电上限加成 |
| `labSpeedBonus` | `true` | 研究站研究速度加成 |
| `turretFireRateBonus` | `true` | 防御塔射速加成 |
| `powerGenBonus` | `true` | 发电机功率加成 |
| `launcherSpeedBonus` | `true` | 弹射器与发射井速度加成 |
| `sprayerIncBonus` | `true` | 高品喷涂机概率额外 +1 点 |
| `sprayUsesPreset` | `balanced` | 喷涂次数档位：`balanced`（4/8/16）/ `vanilla`（12/24/60）/ `hardcore`（1/1/1） |
| `qualityCurve` | `smooth` | 品质曲线：`smooth`（默认平滑）/ `classic`（经典） |
| `consumePriorityMode` | `auto` | 建造消耗优先级：`auto` / `high` / `low` / `zero` |
| `consumePriorityHotkey` | `LeftAlt+Q` | 切换消耗优先级的热键 |
| `itemQualityBadges` | `true` | 显示物品品质角标 |
| `itemQualityBadgeStyle` | `number` | 角标样式：`number` / `dot` / `both` |
| `itemQualityBadgeMinPoints` | `1` | 角标最低显示阈值（1–10） |
| `tenPointMarkerStyle` | `auto` | 满品建筑标记：`auto` / `halo` / `none` |
| `tenPointHaloSize` | `0.3` | 光环大小倍率（0.3–3.0） |
| `tenPointHaloPulse` | `true` | 光环呼吸动画 |
| `tenPointHaloSpin` | `1` | 光环自转速度倍率（0–5） |

---

## 八、常见问题

**Q：为什么 R2 上的 DSPCore 版本号也是 0.3.0，却需要临时兼容？**
A：DSPCore 开发者尚未将最新 `0.3.0`（`ModContext.Save.Register`）上传到 R2；R2 现行版使用的是 `ModExtensions.Save`。本版临时内置双 ABI 兼容层，待 R2 更新后移除。

**Q：喷涂机 25% 拆解返还的原料从哪里出来？**
A：待拆解物品从**上方催化剂带（`incBeltId`）**送入，返还的 25% 等品质原料从**下方货物带（`cargoBeltId`）**吐出，不额外 +1 品质，满带自动暂停并跨读档保存输出队列。

**Q：为什么高品原料会让机器耗电大幅升高？**
A：原料品质沿用原版增产机制，10 点原料对应 3.5× 工作耗电；建筑自身品质带来的加成不会按 3.5× 扣电。

**Q：蓝图会复制建筑品质吗？**
A：不会。蓝图仅保留布局和分流器/分拣器的品质筛选规则，落成品质来自粘贴时实际消耗的建筑物品。

---

## English Quick Guide

**DSP Quality System v0.24.0** turns vanilla proliferator points into a **0–10 quality economy** for Dyson Sphere Program 0.10.35. No new items, recipes or buildings. Requires **BepInEx 5.4.17** and **DSPCore 0.3.0** (includes a temporary dual-ABI shim for the current R2 build of DSPCore 0.3.0 until the latest DSPCore release is uploaded to R2).

- **Proliferator quality raises spray cap:** Proliferators fed into a spray coater carry their own quality into a persisted tank ledger, raising effective spray caps (Mk.I `1→4`, Mk.II `2→6`, Mk.III `4→9`, plus coater bonus `+1` up to `10`). Default spray uses preset is `balanced` (`4/8/16`; `vanilla` `12/24/60`, `hardcore` `1/1/1`).
- **Extractor ore quality cap raised to 7:** Miners, large miners, water pumps, oil extractors and orbital collectors add `floor(quality / 2) + (≥8 ? 1 : 0) + (≥10 ? 1 : 0)` (capped at `7`: `0, 1, 2, 3, 5, 7`).
- **Differentiated building-class bonuses** (shared `smooth` curve default: `0/5/10/15/22/30/40/52/65/80/100%`, `classic` option available; secondary stats use half-curve up to `1.50×`):
  - Assemblers / smelters / labs (including matrix-assemble mode): speed + upgrade rolls (double roll at 7–9, guaranteed +2 at 10; fractionators roll once).
  - Miners / large miners / oil extractors: speed + vein depletion reduction (up to `-50%` at 10). Orbital collectors: speed + `0..7` output quality.
  - Logistics stations: charge cap + drone/ship speed (`2.00×`) + warp speed / carry capacity (`1.50×`).
  - Turrets (6 types): fire rate (`2.00×`) + damage (`1.50×`).
  - Power generators: output + fuel efficiency (`2.00×`); ray receivers gain warmup speed and up to `50%` lens-save chance.
  - Energy exchangers (`2.00×` charge/discharge), battle bases (`2.00×` speed, `1.50×` construct/pick range), ejectors/silos (`2.00×`), power nodes (`2.00×` range), sorters/dispensers, and planetary shields (true average including 0-point generators).
- **25% material disassembly recycler:** Feed non-catalyst craftable items into a spray coater's upper catalyst belt (`incBeltId`); they are disassembled into 25% of their main recipe ingredients (exact original quality, no `+1`; fluids treated identically to items) and emitted onto the lower belt (`cargoBeltId`) with persisted output queues and backpressure.
- **Logistics, UI & saves:** Per-port splitter rules, sorter quality thresholds (including lab-assemble picks), blueprint/copy-paste filter persistence (blueprints do not carry building quality), 11 building window quality strips, station slot & item corner badges, golden halos, and `LeftAlt+Q` build consume priority. 20 configurable keys in Mod Settings or `dsp.qualitysystem.cfg`. Quality data is stored in `<save>.dspcore` — back up `.dsv` and `.dspcore` together.

*Source repository: [Star4wish/DSPQualitySystem](https://github.com/Star4wish/DSPQualitySystem)*
