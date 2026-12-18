# DSP 品质系统 · DSP Quality System

> **给戴森球计划加一套 0–10 级的品质玩法：喷涂是起点，采矿是保底，生产能升品；好料造出好建筑，好建筑再造出更好的货。**

适用于 **Dyson Sphere Program 0.10.35 + BepInEx 5** ｜ 当前版本 **v0.21.0** ｜ 需要前置 **DSPCore 0.2.0**

不新增物品、不新增配方、不需要新建筑。品质点数保存在存档里，跟着你的物品、建筑和产线一路流动。

---

## 一、这个 MOD 有什么不一样

原版里，喷涂机给物品加的是「增产点数」，让机器多产出一点。这个 MOD 把同一套点数重构成一套 **0–10 点品质系统**，并且让点数真正有来处、有去处、有取舍：

- **物品有品质**：每件货物、每种建筑材料都可以带 1–10 点品质。喷涂机给起步点数，矿机把自身品质传给原矿，生产建筑再把点数抬上去。
- **原料品质会遗传**：产物的起点由投进去的原料决定；多路原料里只要有烂料，整批都会被拖低。
- **建筑也有品质**：建筑本身也是一种物品。用带点数的建筑物品落成的机器，自己就是高品质建筑。
- **高品质建筑真能干活**：制造、采矿、物流塔充电、研究、防御塔射速、发电、弹射与发射、喷涂机额外升品，最多全部翻倍；电力塔的供电范围也能翻倍。
- **能筛选、能搬运**：四向分流器可按「物品 + 最低品质」把货分流到指定输出口；分拣器可按品质阈值抓货。这些设置随复制、粘贴和蓝图一起走。
- **看得见**：物品角标直接显示品质，满 10 点的建筑有金色光环；达标的好料不再是隐藏数值。
- **废品能回炉**：不要的带品质物品可以送进喷涂机回炉，4 点换 1 次喷涂次数，让低品质边角料重新回到循环里。

---

## 二、先分清两条品质线

| | 原料／货物品质 | 建筑自身品质 |
|---|---|---|
| 是什么 | 物品格里每一件物品拥有的点数 | 已经放在地上的这台建筑拥有的点数 |
| 从哪来 | 喷涂、采矿产出、生产继承与升品 | 落成时消耗的那件**建筑物品**的品质 |
| 有什么用 | 决定下游产物品质；也继续触发原版增产／加速效果 | 驱动八类建筑加成，并按概率给这台机器产出的物品再升品 |
| 怎么提升 | 喷原料、让上游产出更高品质、减少低品混料 | 先在生产建筑里造出更高品质的建筑物品，再拿它去建造 |

两条线互相咬合：

```text
喷涂 / 采矿 / 生产升品
        ↓
高品质原料 ──→ 生产建筑 ──→ 高品质产物 / 高品质建筑物品
                    ↑                    ↓
                    └──── 高品质建筑加成与升品概率 ────┘
```

---

## 三、玩法循环：从零开始把整条产线滚起来

### 1. 喷涂给起步品质

喷涂机按增产剂档次给被喷到的物品设定品质点数，**只升不降**：

| 增产剂 | 一次喷涂后的品质点数 |
|---|---:|
| 增产剂 Mk.I | **1 点** |
| 增产剂 Mk.II | **2 点** |
| 增产剂 Mk.III | **4 点** |

- **每种增产剂都是 1 件 = 1 次喷涂**，喷槽容量仍为 600 次。想维持喷涂，就要像供原料一样持续把增产剂送进喷涂机。
- 反复喷不会把点数相加：Mk.III 喷完是 4 点，再喷一遍还是 4 点；低级增产剂也不会把已经更高的物品喷低。
- 高品质的**喷涂机自身**有概率让这次喷涂结果再 +1 点（见加成表）。所以单靠喷涂，常规上限是 4 点；满 10 点的喷涂机可以让 Mk.III 喷出 **5 点**。
- 喷涂只能算起跑线。想上 7 点、10 点，必须靠后面的采矿和生产。

### 2. 矿机：固定每 2 点给原矿 +1

带品质的采矿机、大型采矿机和轨道采集器，产出的原矿会按**建筑自身品质**附加固定点数。不是概率，是保底：

| 采矿建筑品质 | 每块原矿附加点数 |
|---:|---:|
| 0–1 | 0 |
| 2–3 | **+1** |
| 4–5 | **+2** |
| 6–7 | **+3** |
| 8–9 | **+4** |
| **10** | **+5** |

公式就是 `向下取整(建筑品质 ÷ 2)`。2 点矿机每块矿必 +1，10 点必 +5。把矿机本身做高，是最早能稳定产出品质原料的渠道之一。

### 3. 生产建筑：继承原料，再按概率升品

熔炉、制造台、化工厂等配方生产建筑，生产一批产物时按两步结算：

**第一步：继承原料品质。**

- 只有一路输入：产物起点 = 这一路原料的点数。
- 多路输入：每一路先算自己这一槽的平均点数（混合品质按四舍五入），然后在所有输入里**取最低的那一路**。
- 也就是说，合金、电路板、建筑物品这类多原料配方，决定最后品质的不是平均分，而是**最差的那路原料**。想冲高品质，每一路都不能掉队。

**第二步：生产建筑自身品质决定能不能再升品。**

- 建筑 0 点：不掷骰，只继承原料。
- 建筑 1–9 点：按概率让这一批产物再 +1；7–9 点每批有两次独立判定，最多 +2。
- 建筑 10 点：**这一批必定 +2**，不掷骰。
- 产出最高 10 点，到顶就封顶。即使原料是 0 点，满 10 点的生产建筑也会让这批产物保底变成 2 点。
- 升品按**一整批产物**结算，同一批产出会一起跳档。

**分馏塔是特例**：产物继承输入液体的品质，只做一次基础概率判定，不享受 7 点以上的额外判定，也不享受 10 点必 +2；它的基础判定概率同样查下面的曲线（10 点 = 100% 给产物 +1）。

### 4. 用高品质建筑物品，落成高品质建筑

建筑物品本身也是生产出来的。它和普通物品一样继承原料品质，也能由制造它的生产建筑触发升品。**放下建筑时，落成品质 = 实际被消耗的那件建筑物品的品质。**

于是就形成了滚雪球：

1. **起步**：用 Mk.III 把建筑配方里的各种原料都喷到 4 点，让普通制造台造出 **4 点建筑物品**；拿它落成的熔炉、制造台、喷涂机就是 4 点建筑（1.10× 速度，升品概率 10%）。
2. **滚雪球**：让这些 4 点建筑去加工同样喷到 4 点的原料，产物有 10% 机会升到 5 点；用 5 点的中间产物和建筑物品继续往上滚。
3. **集中突破**：7 点起升品概率大幅提高且每批判两次，9→10 的收益最大。优先把关键建筑堆到 7 点、再冲 10 点，比每台都停在 5–6 点更划算。
4. **满品循环**：10 点生产建筑拥有 2.00× 工作速度，且每批产物必 +2。用它们生产 10 点物品、制造更多 10 点建筑，就进入了高品质的正循环。

**上手小建议**：

- 前期先拿 Mk.III 喷涂核心原料，不要指望低档喷涂或反复喷同一叠来堆品质。
- 想量产高品建筑物品，先升级**生产建筑物品的那几台制造台**：它们升级越快，越早给你提供高阶机器。
- 多原料配方盯住最短的那一路；混入低品质原料会把整批起点拉低。
- 10 点原料耗电显著更高（见后文），优先把高品质点数留给关键产线，用分流器／分拣器把高低品质分开。

### 5. 拆除与回收

- **拆除返还**：拆掉带品质的建筑，拿回来的对应建筑物品仍带着原点数，可以重新利用。
- **品质回收机**：不想留的带品质物品可以回炉成喷涂次数，见后文「品质筛选与回收」。

---

## 四、品质曲线与品质加成

### 1. 一张共享曲线：8 个台阶，越往后越陡

所有建筑品质加成、以及生产建筑的升品概率，共用同一张每点曲线：

| 品质点数 | 相对 0 点加成 | 加成倍率 | 生产建筑每批升品判定 |
|---:|---:|---:|---|
| 0 | 0% | 1.00× | 不升品 |
| 1 | 2.5% | 1.025× | 2.5% |
| 2 | 5% | 1.05× | 5% |
| 3 | 7.5% | 1.075× | 7.5% |
| 4 | 10% | 1.10× | 10% |
| 5 | 15% | 1.15× | 15% |
| 6 | 20% | 1.20× | 20% |
| 7 | 30% | 1.30× | 30%，再独立判一次 30% |
| 8 | 40% | 1.40× | 40%，再独立判一次 40% |
| 9 | 60% | 1.60× | 60%，再独立判一次 60% |
| **10** | **100%** | **2.00×** | **必定 +2，不掷骰** |

- 曲线前段平、后段陡：前 4 点合计只给 10%，9→10 单级就从 +60% 跳到 +100%。
- 7–9 点两次判定各自成功都 +1；10 点直接 +2。
- 已经到 10 点的物品不再升；9 点产物遇到 +2 也只到 10。

### 2. 八类品质加成

前七项由对应的建筑开关独立控制（默认全开）；第八项为常开。**全部只由这台建筑自己的品质点数驱动。**

| 加成 | 哪些建筑受益 | 满 10 点效果 | 说明 |
|---|---|---|---|
| **制造与采矿速度** | 配方生产建筑、普通采矿机 | **2.00× 工作速度** | 只加快本栋工作进度，建筑品质这一项不额外增加耗电 |
| **物流塔充电上限** | 物流塔 | **2.00× 每 tick 充入上限** | 总电量上限不变，单位时间从电网取电更快；电网供电要跟得上。轨道采集器、矿脉采集器不适用 |
| **研究速度** | 研究站 | **2.00× 研究吞吐** | 只加快研究进度，不改变研究站本身的电网耗电 |
| **防御塔射速** | 防御塔 | **2.00× 开火速度** | 单发伤害、射程、每发弹药消耗不变；射得越快，总耗弹自然越多，注意供弹 |
| **发电机功率** | 风力、光伏、地热、燃料、射线接收站等发电机 | **2.00× 每 tick 发电功率** | 燃料发电机会按比例多烧燃料，射线接收站直接多出力，属于额外收益 |
| **弹射与发射速度** | 电磁轨道弹射器、垂直发射井 | **2.00× 发射速度** | 只加快发射节拍，不改变太阳帆／火箭的飞行速度与轨道，也不改弹药配置 |
| **喷涂机额外品质点** | 喷涂机 | **100% 概率额外 +1 点** | 点数 1→10 对应概率 2.5%→100%；喷 Mk.III 可由 4 点变 5 点，结果封顶 10 点，不消耗额外喷涂次数，也不会把更高品质喷低 |
| **电力塔供电范围** | 感应塔、无线输电塔、配电站等电力节点建筑 | **2.00× 连接距离与覆盖半径** | 常开、无独立开关；写在建筑实际参数里，不额外耗电，拆除重建按新建筑品质重算 |

> 注意：上表说的是**建筑自身品质**带来的加成。1 点≠没用，2.5% 也是真加成；但真正的质变在 7 点以上，尤其是 10 点直接翻倍。

### 3. 别把原料品质和建筑品质的电费混在一起

这是最容易误解的一点：

- **建筑自身品质的加成**：制造／采矿加速、研究加速、射速、发射速度、供电范围，只放大对应工作的瞬时效率，不会因为建筑是 10 点就额外收你 3.5 倍电费。物流塔充电会让电网按更快的节奏供电，发电机则是提高出力。
- **高品质原料仍然沿用原版增产机制**：把带品质点数的原料送进配方生产建筑时，游戏原本的增产／加速分支还会再起作用。这一层看的不是你建筑多少点，而是**投进去的原料多少点**。

| 配方建筑的工作模式 | 原料品质带来的额外收益（点数 = i） | 工作耗电 |
|---|---|---|
| **增产模式**（额外产出） | 额外产出加成 = **10% × i**；10 点原料 = +100% | 每点 +25%；10 点 = **3.5×** |
| **加速模式**（工作加速） | 工作速度加成 = **25% × i**；10 点原料 = +250%（3.5 倍速） | 每点 +25%；10 点 = **3.5×** |

- 这层原料收益与建筑自身加成是**两层乘算**。例如 10 点生产建筑吃 10 点原料走加速模式：建筑品质给 2.00×，原料品质再给 3.5×，合计 7.00× 工作速度，同时工作耗电 3.5×。
- 所以高品质产线的真实取舍是：**速度与额外产出更高，但高品质原料会让机器更耗电**。这正是原版增产剂机制的延续，只是现在点数还同时决定物品种类和建筑强度。
- 分馏塔同样保留原版「输入品质提高分馏成功率、同时提高耗电」的机制，输入 10 点时耗电为 3.5×；再加上本 MOD 的产物继承与建筑升品判定，满品分馏塔是真正的双收益设施。

---

## 五、品质筛选与回收：把好料和烂料分开

单靠一条线混着产，高低品质会混堆。这个 MOD 复用原版分流器、分拣器的过滤入口和喷涂机的进料口，没有额外的新机器。

### 1. 四向分流器：每个输出口可按「物品 + 最低品质」分流

- **怎么设**：点开四向分流器，点某个输出口的**过滤圆圈**，原版物品选取器底部会出现本 MOD 的品质分流控制；用 `−`／`+` 调整最低品质阈值（0–10，0 = 不限品质）。A/B/C/D 四个输出口各存一条规则，可指定物品，也可留空只按品质分流。
- **有规则就不是原版分流器了**：只要这台分流器设了任意一条品质规则，整台就由品质规则接管，原版全局过滤 `outFilter` 不再参与路由。
- **命中规则**：只能进规则指定的输出口；那个口满了就原地等待，不会改投其他口。
- **同时命中多条**：按阈值从高到低优先，同阈值按 A→D。
- **没有命中任何规则**：只能去**没有设规则的空口**，按 A→B→C→D 找第一个能收的。
- **实用做法**：想让「满品货走精品口，其他全部回普通线」，就只给 A 口设一条 `物品 + 品质≥N` 的规则，B/C/D 留空。至少要给不合格的货留一个无规则出口。

### 2. 分拣器：只抓达到品质阈值的货

- **怎么设**：打开分拣器面板点过滤器，在物品选取器底部调阈值；或用热键 **Shift + 右键**循环 0→1→…→10→0，**Ctrl + Shift + 右键**清零。过滤标题会显示成类似「物品名 品质≥N」。
- **抓货规则**：阈值 = 每件物品的最低点数，0 = 不限。分拣器扫描时**跳过不合格的货，继续找第一件合格的**；找不到就等待，不会退而抓一件低品质凑数。
- **覆盖范围**：传送带、储物仓／大型储物仓、机器产物口、弹射器／发射井取货。
- **不覆盖**：物流塔、研究站、发电厂取燃料，这些仍按原版走。
- 品质判定按**每件**点数，不按整栈总点数，所以一大叠低品货不会因为总数高就混过去。

### 3. 筛选设置会跟着蓝图和复制走

| 操作 | 会带走什么 |
|---|---|
| **Shift + 复制建筑设置** | 分流器每口规则、分拣器阈值各自保留（同型号才套用）。 |
| **Ctrl+C / Ctrl+V** | 同上。 |
| **蓝图保存／粘贴** | 品质筛选设置会随蓝图携带，大范围复制分拣线不用逐个重设。 |

> 注意区分：**蓝图携带的是筛选设置，不携带建筑自身的品质点数**。蓝图贴出来的建筑是什么品质，取决于粘贴时实际消耗的建筑物品品质。

### 4. 品质回收机：废品回炉换喷涂

任何带品质点数、又不是增产剂的物品，都可以从喷涂机的**增产剂（催化剂）进料带**送进去回炉：

- 喷涂机通电且喷槽没满时，符合条件的整叠物品会被消耗销毁，**每累计 4 点品质换 1 次喷涂次数**；不够 4 的余数留在机器账号里，随后续回收累计，跨读档保留。
- 未喷涂的 0 点物品放在这条带上会原样通过，不会被吃掉；增产剂本身是喷涂机燃料，不会被回收。
- 喷槽容量仍为 600 次。余数举例：一件 10 点物品 = 2 次喷涂 + 账上余 2 点。
- 空喷槽启用回收时按 Mk.III 档（喷出常规 4 点）工作；如果喷槽原本装的是其他档次，则沿用原档次。
- 回收是应急和清废品的手段，不是无损转换：它销毁货物本身，换来的是喷涂次数。别把还有用的高品成品拿去回炉。

---

## 六、看得见的品质

### 物品角标

带品质点的物品在图标左上角显示角标，覆盖玩家背包、打开的储物仓面板和手持物品提示。

| 每件点数 | 角标颜色 |
|---:|---|
| 0 | 不显示 |
| 1–2 | 灰蓝 |
| 3–4 | 蓝 |
| 5–7 | 紫 |
| 8–10 | **金** |

- 角标显示的是**每件点数**，不是整叠总点数。一叠被拆开或两叠合并时数字变化是正常现象。
- 显示样式可选 `number`（纯数字，默认）、`dot`（彩色圆点）、`both`（圆点 + 数字）；还能设最低显示阈值，只看高品。
- 角标是纯显示，不改存档、不影响玩法。

### 满品金色光环

10 点建筑会显示一圈缓慢呼吸、自转的金色光环，方便一眼认出关键建筑。光环是纯视觉，120 米外或同屏超过 64 个时自动隐藏以保帧率；可在配置里调大小、呼吸、转速，或直接关掉。

---

## 七、建造、存储与拆除细节

- **高品质建筑物品优先被使用**：建造时优先消耗手里拿的那叠；否则在背包的同类建筑物品里选**每件点数最高**的那叠。想让建筑吃到高品，把高品建筑物品拿在手里，或者清掉手里的低品同类后再放下。按住 **Shift + 左键立即建造**同样保留点数。
- **白色虚影补料也有品质**：材料不够先立起的半透明预建，之后补齐材料落成时，按实际补进去的建筑物品点数结算，不会变 0 点。
- **蓝图不保存建筑品质**：粘贴时按实际消耗的建筑物品点数逐个落成。想复制满品工厂，请备好对应的高品建筑物品；蓝图本身只保留布局和品质筛选设置。
- **带品质的建筑物品会分格存放**：默认在玩家背包和通用储物容器里，不同品质的同类建筑物品各占一格，同品质正常合并；非建筑物品（矿石、零件、中间产物）始终按原版合并。分格避免好料坏料混堆，代价是占格位，可在配置里关闭。机甲燃料／弹药格、物流塔内部、过滤容器、储液罐不分格。
- **拆除返还**：拆掉建筑会退还对应建筑物品并保留其点数；批量拆除时每栋各退自己的品质。
- **容器格数保持原版**：储物仓不会因为物品品质扩容，所有容器都是原版格数。

---

## 八、安装、存档与卸载

### 安装

1. 准备 **Dyson Sphere Program 0.10.35** 和 **BepInEx 5**。
2. 安装前置 **DSPModding-DSPCore 0.2.0**。
3. 在 r2modman／Thunderstore 搜索 **DSP Quality System** 一键安装，或手动把 `DSPQualitySystem.dll` 放到 `…\Dyson Sphere Program\BepInEx\plugins\DSPQualitySystem\`。

**不再需要 CommonAPI、LDBTool、DSPModSave**。启动后可在 `BepInEx\LogOutput.log` 搜索 `[QSystem]`、`DSPCore 0.2.0` 和 `DSPCore sidecar` 确认加载。

### 存档：一定要看

> **v0.21.0 起，品质数据保存在 DSPCore 管理的同名侧车 `<存档名>.dspcore` 中，与存档 `.dsv` 放在一起。**
>
> - **复制、备份、分享存档时，请把 `.dsv` 和同名 `.dspcore` 一起带走。**只复制 `.dsv` 会丢失品质数据。
> - **v0.20.1 及更早版本的旧品质存档不迁移**：旧 `.dsv` 尾块和内嵌数据不会被读取，升级到本版后不要指望旧档里的品质点数自动恢复。想保留旧档体验请继续使用旧版，或在新档里从头建立品质体系。

### 卸载

删除 `DSPQualitySystem.dll` 即可。卸载后 `.dsv` 仍能按原版正常读取，已放置的建筑失去品质加成，回到普通建筑；品质数据留在 `.dspcore` 中，被忽略但不影响原版。重新安装同版本可读回品质。没有卸载后丢物品或坏档的设计。

---

## 九、配置项

所有开关都有中文注释，既可在原版「**设置 → 模组设置 → DSP Quality System**」页面修改，也可编辑 `BepInEx\config\dsp.qualitysystem.cfg` 的 `[quality]` 段。**修改后重启游戏生效。**

| 配置键 | 默认值 | 作用 |
|---|---|---|
| `isolateBuildingStacks` | `true` | 背包里的建筑物品按每件品质分格 |
| `isolateStorageContainers` | `true` | 通用储物容器里的建筑物品也按品质分格（需上一项开启） |
| `speedBonus` | `true` | 制造与采矿速度加成 |
| `chargeBonus` | `true` | 物流塔充电上限加成 |
| `labSpeedBonus` | `true` | 研究站研究速度加成 |
| `turretFireRateBonus` | `true` | 防御塔射速加成 |
| `powerGenBonus` | `true` | 发电机功率加成 |
| `launcherSpeedBonus` | `true` | 电磁轨道弹射器／垂直发射井发射速度加成 |
| `sprayerIncBonus` | `true` | 高品质喷涂机概率额外 +1 点 |
| `itemQualityBadges` | `true` | 物品品质角标 |
| `itemQualityBadgeStyle` | `number` | 角标样式：`number`／`dot`／`both` |
| `itemQualityBadgeMinPoints` | `1` | 角标显示阈值（1–10），10 = 只标满品 |
| `tenPointMarkerStyle` | `auto` | 满品建筑标记：`auto`／`halo`（金色光环）／`none` |
| `tenPointHaloSize` | `0.3` | 光环大小倍率（0.3–3.0） |
| `tenPointHaloPulse` | `true` | 光环呼吸效果 |
| `tenPointHaloSpin` | `1` | 光环自转倍率（0 = 不转，最大 5） |

- 电力塔供电范围加成为常开，没有独立配置键。
- 想要更醒目的观感可以试 `itemQualityBadgeStyle=both`、`tenPointHaloSize=0.8`；嫌花哨可关角标或设 `tenPointMarkerStyle=none`。
- 曲线数值、升品概率、矿机收益、回收兑换比例等属于内置平衡常量，不开放配置。

---

## 十、常见问题与已知边界

**Q：为什么高品质原料反而让电费暴涨？**
A：高品原料同时仍被原版游戏当作高档增产剂计算，工作耗电最高 3.5×。这是原料品质的代价；建筑自身品质的提速、射速、研究等加成不按这个倍率扣电。把高品质原料集中送到关键产线，别全厂乱喷。

**Q：为什么喷了 Mk.III、建筑也升了，产物还是没到 10 点？**
A：喷涂只给 4 点（满品喷涂机 5 点）；生产是概率升品，1–6 点每批只有一次判定，概率 2.5%–20%。多路原料还会取最低一路。先稳定做出 7 点以上建筑，再冲 10 点。

**Q：为什么产物点数比预期低？**
A：检查是否混入了低品质原料到同一槽，或者某一路原料品质太低。多路配方取最低一路；一槽里混料会按平均值计，还会按每件向下折算显示。

**Q：10 点建筑的面板为什么不一定显示 2.00×？**
A：看的是哪一项。共享曲线对所有列出的建筑品质加成生效；同时原料品质还能带来原版额外产出／加速，那是另一层，两者会乘算。面板说明以实际玩法为准。

**Q：分流器设了规则后，原版过滤怎么不灵了？**
A：这是设计行为。任意一条品质规则会让整台分流器由本 MOD 接管，未命中规则的货只走无规则输出口，原版全局过滤不再参与路由。给不合格货留一个空口。

**Q：蓝图为什么没有复制出一样高品质的建筑？**
A：蓝图只复制建筑与筛选设置，不记录建筑品质。落成品质来自粘贴时实际消耗的建筑物品；请准备高品建筑物品。分流器／分拣器的品质规则则会随蓝图复制。

**Q：分拣器阈值为什么不拦物流塔或研究站的货？**
A：阈值过滤只覆盖传送带、储物仓／大型储物仓、机器产物口、弹射器／发射井取货；物流塔、研究站、发电厂取燃料按原版行为，不受品质阈值影响。

**Q：为什么拆掉大型采矿机会损失一些累计？**
A：大型采矿机／轨道采集器的产物点数在站点把矿搬进仓储时结算，站点上尚未转移的累计随拆站清理，属于原版采集路径的限制。

**Q：和其它 MOD 一起用安全吗？**
A：不新增物品和配方，对原版内容改动集中在数值表、生产取货、建筑品质和筛选 UI，冲突面较小；装了星环 Mod（OrbitalRing）时还会自动启用兼容支持。若同时装了其它修改增产／加速数值表的 MOD，可能互相覆盖，建议先单独测试。任何补丁失败会尽力回退原版行为，不会刻意破坏存档。

---

## English Quick Guide

**DSP Quality System** turns vanilla proliferator points into a **0–10 quality economy** for Dyson Sphere Program 0.10.35. No new items, recipes or buildings. Requires **DSPCore 0.2.0** (CommonAPI, LDBTool and DSPModSave are not needed).

- **Two kinds of quality:** *item quality* on cargo and building items, and *building quality* on placed machines. Building items inherit quality when produced; a placed building gets the quality of the building item actually consumed.
- **Where points come from:** Spray coaters set **1 / 2 / 4 points** with Mk.I / II / III proliferator; one proliferator item now equals one spray use (tank still holds 600). Spraying never lowers quality; a 10-point coater can add +1 with 100% chance. Miners give `floor(building quality / 2)` points per ore deterministically (10 points → +5), including large mining machines and orbital collectors.
- **Production inheritance:** each ingredient slot uses its average quality (rounded half-up for a batch), then the **lowest input path wins**. The producing building can then raise the whole output batch: 1–9 points roll on the shared curve (2.5% / 5% / 7.5% / 10% / 15% / 20% / 30% / 40% / 60% for 1–9); 7–9 roll a second independent time; **10 points always add +2** (even with zero-point inputs, capped at 10). Fractionators inherit from fluid input but get only one base chance roll.
- **Shared bonus curve:** 0–10 points give **0 / 2.5 / 5 / 7.5 / 10 / 15 / 20 / 30 / 40 / 60 / 100%**, i.e. up to **2.00×**. Eight bonuses driven by a building's own quality: manufacturing & mining speed, logistics station charge rate cap, lab research speed, turret fire rate, generator power output, EM ejector & vertical silo launch speed, spray coater bonus-point chance, and power-node connection/coverage range (always on). Per-shot turret damage/range/ammo and projectile trajectories are unchanged. Building-quality speed bonuses do not add a power multiplier.
- **Input quality still feeds vanilla proliferation:** in productive mode each input point gives **+10% extra-product bonus**; in speedup mode each gives **+25% work speed**; either way working power demand scales by **+25% per point, up to 3.5× at 10 points**. This stacks multiplicatively with building-quality speed (10-point building + 10-point inputs in speedup mode = 7.00× speed at 3.5× working power).
- **Quality logistics:** each 4-way splitter output can take an `item + minimum quality` rule; once any rule exists the splitter is fully managed by quality rules, matched cargo waits at its designated port when full, unmatched cargo only uses unrestricted ports. Sorters can require a minimum per-item quality on belts, storages, machine outputs, ejectors and silos (not stations, labs or power-plant fuel). Rules and thresholds travel with Shift-copy, Ctrl+C/V and blueprints. Blueprints do **not** carry building quality.
- **Recycler:** feed unwanted non-proliferator cargo with quality points into a spray coater's catalyst input belt: every 4 points becomes 1 spray use (remainder is kept per machine), destroying the cargo. 0-point cargo passes through.
- **Visibility & storage:** corner badges show per-item quality (`floor(total points / stack)`), covering backpack, open storage panels and held-item tips; 10-point buildings get a golden halo. Building items with different quality stay in separate grids by default (configurable). Containers keep vanilla slot counts.
- **Saves:** v0.21.0 stores quality in DSPCore's `<save>.dspcore` sidecar next to the `.dsv` — copy/back up **both together**. Old quality saves from v0.20.1 and earlier are **not migrated**. Uninstalling keeps saves loadable; quality returns after reinstalling the same version. Config has 16 keys, editable in-game under Mod Settings or in `BepInEx\config\dsp.qualitysystem.cfg`; restart after changes.

*Update: [Source repository on GitHub](https://github.com/Star4wish/DSPQualitySystem)*
