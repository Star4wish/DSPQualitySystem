using DSPCore;

namespace DSPQualitySystem
{
    /// <summary>
    /// v0.21.0: localized display strings registered through DSPCore ModContext (mod.Text).
    /// The 16 option names/tooltips power the native in-game "Mod settings" page; the .cfg
    /// file keeps its full Chinese descriptions from QualityConfigText.
    /// </summary>
    internal static class QualityLocalization
    {
        internal const string TitleKey = "qualitysystem.title";

        internal static string OptionNameKey(string optionKey)
        {
            return "qualitysystem.option." + optionKey + ".name";
        }

        internal static string OptionTipKey(string optionKey)
        {
            return "qualitysystem.option." + optionKey + ".tip";
        }

        internal static void Register(ModContext mod)
        {
            mod.Localization.SetDefaultLanguage("zh-CN");
            mod.Localization.SetText(TitleKey, "zh-CN", "DSP 品质系统");
            mod.Localization.SetText(TitleKey, "en-US", "DSP Quality System");

            Option(mod, "isolateBuildingStacks",
                "隔离-背包建筑分格",
                "Isolation - backpack building stacks",
                "true = 玩家背包里的同类建筑按每件品质点数分格存放；false = 原版合并。非建筑物品始终按原版合并。",
                "true = split building items in the player backpack by their per-item quality points; false = vanilla merge. Non-building items always use vanilla stacking.");
            Option(mod, "isolateStorageContainers",
                "隔离-储物容器分格",
                "Isolation - storage containers",
                "在 isolateBuildingStacks=true 的前提下，储物仓、战场分析基站等通用储物容器里的建筑也按每件品质点数分格；机甲燃料/物流塔内部/储液罐不隔离。",
                "When isolateBuildingStacks is true, also split building items inside general storage containers by per-item quality points. Mecha fuel, station internals and tanks are never split.");
            Option(mod, "speedBonus",
                "品质加成-制造与采集速度",
                "Bonus - production and mining speed",
                "true = 建筑品质点数提高制造台/采矿机工作速度（内置曲线，10 点 = 2.00×）；false = 原版速度。修改后重启游戏生效。",
                "true = building quality points increase assembler/miner speed (built-in curve, 10 points = 2.00x); false = vanilla speed. Restart the game after changing.");
            Option(mod, "chargeBonus",
                "品质加成-物流塔充电上限",
                "Bonus - station charging cap",
                "true = 建筑品质点数提高物流塔每 tick 充电上限（内置曲线，10 点 = 2.00×，总电量上限不变）；false = 原版充电速度。修改后重启游戏生效。",
                "true = building quality points raise a station's per-tick charging cap (built-in curve, 10 points = 2.00x; total energy capacity unchanged); false = vanilla charging. Restart the game after changing.");
            Option(mod, "labSpeedBonus",
                "品质加成-研究站研究速度",
                "Bonus - lab research speed",
                "true = 建筑品质点数提高研究站研究吞吐（内置曲线，10 点 = 2.00×）；false = 原版研究速度。修改后重启游戏生效。",
                "true = building quality points increase lab research throughput (built-in curve, 10 points = 2.00x); false = vanilla lab speed. Restart the game after changing.");
            Option(mod, "turretFireRateBonus",
                "品质加成-防御塔射速",
                "Bonus - turret fire rate",
                "true = 建筑品质点数提高防御塔开火速度（内置曲线，10 点 = 2.00×）；false = 原版射速。伤害、射程、弹药消耗不变。修改后重启游戏生效。",
                "true = building quality points increase turret fire rate (built-in curve, 10 points = 2.00x); false = vanilla fire rate. Damage, range and ammo use are unchanged. Restart the game after changing.");
            Option(mod, "powerGenBonus",
                "品质加成-发电机功率",
                "Bonus - generator power",
                "true = 建筑品质点数提高发电机每 tick 发电功率（内置曲线，10 点 = 2.00×）；false = 原版功率。修改后重启游戏生效。",
                "true = building quality points increase generator power per tick (built-in curve, 10 points = 2.00x); false = vanilla power. Restart the game after changing.");
            Option(mod, "launcherSpeedBonus",
                "品质加成-弹射器与发射井",
                "Bonus - ejector and silo launch speed",
                "true = 建筑品质点数提高电磁轨道弹射器和垂直发射井的发射速度（内置曲线，10 点 = 2.00×）；false = 原版发射速度。修改后重启游戏生效。",
                "true = building quality points increase EM ejector and vertical silo launch speed (built-in curve, 10 points = 2.00x); false = vanilla launch speed. Restart the game after changing.");
            Option(mod, "sprayUsesPreset",
                "平衡-增产剂喷涂次数",
                "Balance - spray uses per catalyst",
                "vanilla = 原版 12/24/60 次；balanced = 4/8/16 次（默认）；hardcore = 1/1/1 次。修改后重启游戏生效。",
                "vanilla = 12/24/60 uses; balanced = 4/8/16 (default); hardcore = 1/1/1. Restart the game after changing.");
            Option(mod, "qualityCurve",
                "平衡-品质曲线",
                "Balance - quality curve",
                "smooth = 平滑曲线（默认，0/5/10/15/22/30/40/52/65/80/100%）；classic = 经典曲线。修改后重启游戏生效。",
                "smooth = the smooth curve (default, 0/5/10/15/22/30/40/52/65/80/100%); classic = the old curve. Restart the game after changing.");
            Option(mod, "consumePriorityMode",
                "操作-建造消耗优先级",
                "Controls - build consume priority",
                "auto / high / low / zero：优先高品、优先低品或仅用 0 品；游戏内热键可循环切换。",
                "auto / high / low / zero: prefer high quality, prefer low quality or use only 0-point items; cycle in game with the hotkey.");
            Option(mod, "consumePriorityHotkey",
                "操作-消耗优先级热键",
                "Controls - consume priority hotkey",
                "切换消耗优先级的热键，如 LeftAlt+Q、F8、LeftCtrl+Q。",
                "Hotkey that cycles the consume priority, e.g. LeftAlt+Q, F8, LeftCtrl+Q.");
            Option(mod, "sprayerIncBonus",
                "品质加成-喷涂机额外品质点",
                "Bonus - spray coater extra quality point",
                "true = 喷涂机按自身建筑品质点数，有概率给喷到的物品额外 +1 品质点（10 点 = 100%，已达 10 点上限不加）；false = 原版喷涂结果。修改后重启游戏生效。",
                "true = a spray coater has a chance based on its own building quality points to add +1 quality point to sprayed items (10 points = 100%, items already at the 10-point cap are unchanged); false = vanilla spraying. Restart the game after changing.");
            Option(mod, "itemQualityBadges",
                "可视化-物品品质角标",
                "Visuals - item quality badges",
                "true = 在物品图标角上显示每件品质点数（0-10，按总点数/堆叠数向下取整），覆盖背包、打开的储物仓面板和手持物品提示；false = 不注册补丁、不创建角标。修改后重启游戏生效。",
                "true = show per-item quality points (0-10, total points divided by stack size, rounded down) on item icons in the backpack, opened storage panels and held-item tips; false = do not register the patch or create badges. Restart the game after changing.");
            Option(mod, "itemQualityBadgeStyle",
                "可视化-角标样式",
                "Visuals - badge style",
                "number = 只显示数字（1-10）；dot = 只显示按档位着色的圆点；both = 圆点 + 数字。无法识别时按 number 处理。",
                "number = digits only (1-10); dot = a colored dot per quality tier; both = dot plus digits. Unrecognized values fall back to number.");
            Option(mod, "itemQualityBadgeMinPoints",
                "可视化-角标显示阈值",
                "Visuals - minimum badge points",
                "只有每件品质点数达到该值才显示角标（自动夹到 1-10）。默认 1 = 有品质点就显示；10 = 只标出满品物品。",
                "Only show a badge when per-item quality points reach this threshold (clamped to 1-10). Default 1 shows any quality item; 10 marks only max-quality items.");
            Option(mod, "tenPointMarkerStyle",
                "可视化-满品建筑标记样式",
                "Visuals - max-quality building marker",
                "auto = 画金色光环（默认）；halo = 只画金色光环；none = 不画任何标记。旧值 outline/both 与无法识别的值按 auto 处理。",
                "auto = draw the golden halo (default); halo = golden halo only; none = no marker. Legacy values outline/both and unrecognized values are treated as auto.");
            Option(mod, "tenPointHaloSize",
                "可视化-光环大小倍率",
                "Visuals - halo size multiplier",
                "光环半径按建筑占地面积计算后乘以本值，使用时夹到 0.3-3.0。默认 0.3；想要更醒目可调到 1.0 左右。",
                "Halo radius is computed from the building footprint and multiplied by this value, clamped to 0.3-3.0. Default is 0.3; about 1.0 makes it more prominent.");
            Option(mod, "tenPointHaloPulse",
                "可视化-光环呼吸",
                "Visuals - halo pulse",
                "true = 光环做 alpha 呼吸（约 2 秒一轮，0.6-1.0）；false = 恒定亮度 0.85。",
                "true = the halo alpha breathes (about a 2-second cycle, 0.6-1.0); false = steady brightness at 0.85.");
            Option(mod, "tenPointHaloSpin",
                "可视化-光环自转速度",
                "Visuals - halo spin speed",
                "自转速度倍率，1 = 基础约 20°/秒，0 = 不自转，2 = 两倍；使用时夹到 0-5。",
                "Spin speed multiplier: 1 = base ~20 degrees/second, 0 = static, 2 = double; clamped to 0-5.");
        }

        private static void Option(ModContext mod, string key, string nameZh, string nameEn, string tipZh, string tipEn)
        {
            mod.Localization.SetText(OptionNameKey(key), "zh-CN", nameZh);
            mod.Localization.SetText(OptionNameKey(key), "en-US", nameEn);
            mod.Localization.SetText(OptionTipKey(key), "zh-CN", tipZh);
            mod.Localization.SetText(OptionTipKey(key), "en-US", tipEn);
        }
    }
}
