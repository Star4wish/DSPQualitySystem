using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// v0.22.0 (§3.3c): building quality strip on the seven vanilla building windows and on the
    /// hover brief info. Text only: a child Text under the existing titleText (no layout, no row
    /// height, no ContentSizeFitter), so third-party window patches (DSP-RecipeSlots, OrbitalRing)
    /// keep their exact geometry.
    ///
    /// Format: 品质 7/10 ｜ 速度 ×1.40 ｜ 升品 40%
    ///   assembler / miner / lab / turret -> 速度
    ///   generator                         -> 发电
    ///   station                           -> 充电
    ///   spraycoater                       -> 喷涂
    /// </summary>
    internal static class P9_WindowQualityBadges
    {
        private static float FactorOf(int inc)
        {
            float factor = QualityMath.SpeedFactorFor(inc, QualityConfig.SpeedBonusIsCurve,
                QualityConfig.SpeedPerPointClamped, QualityConfig.MaxSpeedBonusClamped);
            if (!(factor > 0f) || float.IsNaN(factor))
            {
                return 1f;
            }
            return factor;
        }

        private static string UpgradePart(int inc)
        {
            if (inc >= 10)
            {
                return "必+2";
            }
            return QualityMath.UpgradeCurveChance(inc).ToString("0") + "%";
        }

        private static int VeinSavePercent(float factor)
        {
            if (factor <= 1f)
            {
                return 0;
            }
            return Mathf.RoundToInt((1f - 1f / factor) * 100f);
        }

        private static string BuildAssemblerText(int planetId, int entityId)
        {
            int inc = QualityData.GetBuildingInc(planetId, entityId);
            return "品质 " + inc + "/10 ｜ 速度 ×" + FactorOf(inc).ToString("0.00")
                + " ｜ 升品 " + UpgradePart(inc);
        }

        private static string BuildMinerText(int planetId, int entityId, bool isWater)
        {
            int inc = QualityData.GetBuildingInc(planetId, entityId);
            float f = FactorOf(inc);
            int ore = QualityMath.MinerRollsOf(inc);
            if (isWater)
            {
                return "品质 " + inc + "/10 ｜ 速度 ×" + f.ToString("0.00") + " ｜ 附点 +" + ore;
            }
            return "品质 " + inc + "/10 ｜ 速度 ×" + f.ToString("0.00")
                + " ｜ 节矿 -" + VeinSavePercent(f) + "% ｜ 附点 +" + ore;
        }

        private static string BuildLabText(int planetId, int entityId, bool researchMode)
        {
            int inc = QualityData.GetBuildingInc(planetId, entityId);
            float f = FactorOf(inc);
            if (researchMode)
            {
                return "品质 " + inc + "/10 ｜ 科研 ×" + f.ToString("0.00");
            }
            return "品质 " + inc + "/10 ｜ 速度 ×" + f.ToString("0.00")
                + " ｜ 升品 " + UpgradePart(inc);
        }

        private static string BuildGeneratorText(int planetId, int entityId, ref PowerGeneratorComponent gen)
        {
            int inc = QualityData.GetBuildingInc(planetId, entityId);
            float f = FactorOf(inc);
            if (gen.gamma)
            {
                int lens = Mathf.RoundToInt(QualityMath.GammaLensSaveChance(f));
                return "品质 " + inc + "/10 ｜ 功率 ×" + f.ToString("0.00") + " ｜ 透镜省耗 " + lens + "%";
            }
            if (!gen.wind && !gen.photovoltaic && !gen.geothermal)
            {
                return "品质 " + inc + "/10 ｜ 发电 ×" + f.ToString("0.00")
                    + " ｜ 燃料效率 ×" + f.ToString("0.00");
            }
            return "品质 " + inc + "/10 ｜ 发电 ×" + f.ToString("0.00");
        }

        private static string BuildTurretText(int planetId, int entityId)
        {
            int inc = QualityData.GetBuildingInc(planetId, entityId);
            float f = FactorOf(inc);
            float dmg = QualityMath.HalfCurveFactor(f);
            return "品质 " + inc + "/10 ｜ 射速 ×" + f.ToString("0.00")
                + " ｜ 伤害 ×" + dmg.ToString("0.00");
        }

        private static string BuildStationText(int planetId, int entityId, StationComponent st)
        {
            int inc = QualityData.GetBuildingInc(planetId, entityId);
            float f = FactorOf(inc);
            if (st.isCollector)
            {
                return "品质 " + inc + "/10 ｜ 采集 ×" + f.ToString("0.00")
                    + " ｜ 附点 +" + QualityMath.MinerRollsOf(inc);
            }
            if (st.isVeinCollector)
            {
                return "品质 " + inc + "/10 ｜ 速度 ×" + f.ToString("0.00")
                    + " ｜ 节矿 -" + VeinSavePercent(f) + "% ｜ 附点 +" + QualityMath.MinerRollsOf(inc);
            }
            float cap = QualityMath.HalfCurveFactor(f);
            return "品质 " + inc + "/10 ｜ 充电 ×" + f.ToString("0.00")
                + " ｜ 航速 ×" + f.ToString("0.00")
                + " ｜ 运力 ×" + cap.ToString("0.00");
        }

        private static string BuildSpraycoaterText(int planetId, int entityId, ref SpraycoaterComponent comp)
        {
            int inc = QualityData.GetBuildingInc(planetId, entityId);
            float upgrade = QualityMath.UpgradeCurveChance(inc);
            if (QualityData.HasRecyclerOutput(planetId, entityId))
            {
                return "品质 " + inc + "/10 ｜ 拆解回收 25%";
            }
            if (comp.incItemId > 0 && comp.incCount > 0)
            {
                int catQ = QualityData.GetSprayerCatalystQuality(planetId, entityId);
                int eff = P6_SprayerCatalyst.EffectiveAbilityFor(planetId, entityId, comp.incItemId, comp.incAbility);
                return "品质 " + inc + "/10 ｜ 罐品 " + catQ + "→喷涂≤" + eff
                    + "点 ｜ 额外+1 " + upgrade.ToString("0") + "%";
            }
            return "品质 " + inc + "/10 ｜ 额外+1 " + upgrade.ToString("0") + "% ｜ 拆解 25%";
        }

        private static void ShowText(QualityWindowBadgeHost host, string text)
        {
            if (host != null)
            {
                host.SetText(text);
            }
        }

        private static QualityWindowBadgeHost Host(Text title)
        {
            if (title == null)
            {
                return null;
            }
            QualityWindowBadgeHost host = title.gameObject.GetComponent<QualityWindowBadgeHost>();
            if (host == null)
            {
                host = title.gameObject.AddComponent<QualityWindowBadgeHost>();
            }
            return host;
        }

        // ---- window postfixes -------------------------------------------------------------

        [HarmonyPatch(typeof(UIAssemblerWindow), "_OnUpdate")]
        internal static class AssemblerWindow_Postfix
        {
            private static void Postfix(UIAssemblerWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return;
                    }
                    int id = __instance.assemblerId;
                    AssemblerComponent[] pool = __instance.factorySystem.assemblerPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    ShowText(Host(__instance.titleText),
                        BuildAssemblerText(__instance.factory.planetId, pool[id].entityId));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UIMinerWindow), "_OnUpdate")]
        internal static class MinerWindow_Postfix
        {
            private static void Postfix(UIMinerWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return;
                    }
                    int id = __instance.minerId;
                    MinerComponent[] pool = __instance.factorySystem.minerPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    ShowText(Host(__instance.titleText),
                        BuildMinerText(__instance.factory.planetId, pool[id].entityId,
                            pool[id].type == EMinerType.Water));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UILabWindow), "_OnUpdate")]
        internal static class LabWindow_Postfix
        {
            private static void Postfix(UILabWindow __instance)
            {
                try
                {
                    PlanetData planet = GameMain.localPlanet;
                    if (__instance == null || planet == null || planet.factory == null
                        || planet.factory.factorySystem == null)
                    {
                        return;
                    }
                    int id = __instance.labId;
                    LabComponent[] pool = planet.factory.factorySystem.labPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    ShowText(Host(__instance.titleText),
                        BuildLabText(planet.factory.planetId, pool[id].entityId, pool[id].researchMode));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UIPowerGeneratorWindow), "_OnUpdate")]
        internal static class PowerGeneratorWindow_Postfix
        {
            private static void Postfix(UIPowerGeneratorWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.factory.powerSystem == null)
                    {
                        return;
                    }
                    int id = __instance.generatorId;
                    PowerGeneratorComponent[] pool = __instance.factory.powerSystem.genPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    ShowText(Host(__instance.titleText),
                        BuildGeneratorText(__instance.factory.planetId, pool[id].entityId, ref pool[id]));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UITurretWindow), "_OnUpdate")]
        internal static class TurretWindow_Postfix
        {
            private static void Postfix(UITurretWindow __instance)
            {
                try
                {
                    PlanetData planet = GameMain.localPlanet;
                    if (__instance == null || planet == null || planet.factory == null
                        || planet.factory.defenseSystem == null)
                    {
                        return;
                    }
                    int id = __instance.turretId;
                    TurretComponent[] pool = planet.factory.defenseSystem.turrets.buffer;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    ShowText(Host(__instance.titleText),
                        BuildTurretText(planet.factory.planetId, pool[id].entityId));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UIStationWindow), "_OnUpdate")]
        internal static class StationWindow_Postfix
        {
            private static void Postfix(UIStationWindow __instance)
            {
                try
                {
                    PlanetData planet = GameMain.localPlanet;
                    if (__instance == null || planet == null || planet.factory == null
                        || planet.factory.transport == null)
                    {
                        return;
                    }
                    int id = __instance.stationId;
                    StationComponent[] pool = planet.factory.transport.stationPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    ShowText(Host(__instance.titleText),
                        BuildStationText(planet.factory.planetId, pool[id].entityId, pool[id]));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UISpraycoaterWindow), "_OnUpdate")]
        internal static class SpraycoaterWindow_Postfix
        {
            private static void Postfix(UISpraycoaterWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null
                        || __instance.factory.cargoTraffic == null)
                    {
                        return;
                    }
                    int id = __instance.spraycoaterId;
                    SpraycoaterComponent[] pool = __instance.factory.cargoTraffic.spraycoaterPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    QualityCornerBadgeHost host =
                        __instance.gameObject.GetComponent<QualityCornerBadgeHost>();
                    if (host == null)
                    {
                        host = __instance.gameObject.AddComponent<QualityCornerBadgeHost>();
                    }
                    host.SetText(BuildSpraycoaterText(__instance.factory.planetId, pool[id].entityId, ref pool[id]));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UIEjectorWindow), "_OnUpdate")]
        internal static class EjectorWindow_Postfix
        {
            private static void Postfix(UIEjectorWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return;
                    }
                    int id = __instance.ejectorId;
                    EjectorComponent[] pool = __instance.factorySystem.ejectorPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    int inc = QualityData.GetBuildingInc(__instance.factory.planetId, pool[id].entityId);
                    ShowText(Host(__instance.titleText),
                        "品质 " + inc + "/10 ｜ 发射 ×" + FactorOf(inc).ToString("0.00"));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UISiloWindow), "_OnUpdate")]
        internal static class SiloWindow_Postfix
        {
            private static void Postfix(UISiloWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return;
                    }
                    int id = __instance.siloId;
                    SiloComponent[] pool = __instance.factorySystem.siloPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    int inc = QualityData.GetBuildingInc(__instance.factory.planetId, pool[id].entityId);
                    ShowText(Host(__instance.titleText),
                        "品质 " + inc + "/10 ｜ 发射 ×" + FactorOf(inc).ToString("0.00"));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UIPowerExchangerWindow), "_OnUpdate")]
        internal static class PowerExchangerWindow_Postfix
        {
            private static void Postfix(UIPowerExchangerWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.factory.powerSystem == null)
                    {
                        return;
                    }
                    int id = __instance.exchangerId;
                    PowerExchangerComponent[] pool = __instance.factory.powerSystem.excPool;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                    {
                        return;
                    }
                    int inc = QualityData.GetBuildingInc(__instance.factory.planetId, pool[id].entityId);
                    ShowText(Host(__instance.titleText),
                        "品质 " + inc + "/10 ｜ 充放 ×" + FactorOf(inc).ToString("0.00"));
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(UIBattleBaseWindow), "_OnUpdate")]
        internal static class BattleBaseWindow_Postfix
        {
            private static void Postfix(UIBattleBaseWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.factory.defenseSystem == null)
                    {
                        return;
                    }
                    int id = __instance.battleBaseId;
                    BattleBaseComponent[] pool = __instance.factory.defenseSystem.battleBases.buffer;
                    if (pool == null || id <= 0 || id >= pool.Length || pool[id] == null || pool[id].id != id)
                    {
                        return;
                    }
                    int inc = QualityData.GetBuildingInc(__instance.factory.planetId, pool[id].entityId);
                    float f = FactorOf(inc);
                    float range = QualityMath.HalfCurveFactor(f);
                    ShowText(Host(__instance.titleText),
                        "品质 " + inc + "/10 ｜ 充能 ×" + f.ToString("0.00")
                        + " ｜ 范围 ×" + range.ToString("0.00"));
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>
        /// v0.22.0 (§3.3e): logistics-station slot badge. Every UIStationStorage row is one
        /// StationStore; show the per-slot average quality points (floor(total inc / count)) on
        /// the item icon so a low-quality stack mixed into a tower is visible at a glance.
        /// </summary>
        [HarmonyPatch(typeof(UIStationStorage), "_OnUpdate")]
        internal static class StationStorageSlot_Postfix
        {
            private static void Postfix(UIStationStorage __instance)
            {
                try
                {
                    if (__instance == null || __instance.itemImage == null)
                    {
                        return;
                    }
                    StationComponent station = __instance.station;
                    int index = __instance.index;
                    if (station == null || station.storage == null || index < 0
                        || index >= station.storage.Length)
                    {
                        return;
                    }
                    StationStore store = station.storage[index];
                    int points = QualityMath.BadgePointsFromGrid(store.inc, store.count);
                    QualityCornerBadgeHost host =
                        __instance.itemImage.gameObject.GetComponent<QualityCornerBadgeHost>();
                    if (points <= 0)
                    {
                        if (host != null)
                        {
                            host.Hide();
                        }
                        return;
                    }
                    if (host == null)
                    {
                        host = __instance.itemImage.gameObject.AddComponent<QualityCornerBadgeHost>();
                    }
                    host.SetText("品质 " + points);
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>Hover info: append the quality to the entity name (only for quality buildings).</summary>
        [HarmonyPatch(typeof(UIEntityBriefInfo), "_OnUpdate")]
        internal static class EntityBriefInfo_Postfix
        {
            private static void Postfix(UIEntityBriefInfo __instance)
            {
                try
                {
                    if (__instance == null || __instance.factory == null || __instance.entityId <= 0
                        || __instance.entityNameText == null)
                    {
                        return;
                    }
                    int inc = QualityData.GetBuildingInc(__instance.factory.planetId, __instance.entityId);
                    if (inc <= 0)
                    {
                        return;
                    }
                    string suffix = "  [品质 " + inc + "/10]";
                    string text = __instance.entityNameText.text ?? string.Empty;
                    if (!text.EndsWith(suffix, StringComparison.Ordinal))
                    {
                        __instance.entityNameText.text = text + suffix;
                    }
                }
                catch (Exception)
                {
                }
            }
        }
    }

    /// <summary>Owns the badge Text of one window's title; created once, refreshed every frame.</summary>
    internal sealed class QualityWindowBadgeHost : MonoBehaviour
    {
        private Text _badge;

        internal void SetText(string text)
        {
            if (_badge == null)
            {
                Create();
            }
            if (_badge == null)
            {
                return;
            }
            if (_badge.text != text)
            {
                _badge.text = text;
            }
            if (!_badge.gameObject.activeSelf)
            {
                _badge.gameObject.SetActive(true);
            }
        }

        private void Create()
        {
            try
            {
                Text title = GetComponent<Text>();
                if (title == null)
                {
                    return;
                }
                var go = new GameObject(P9_WindowQualityBadgesContext.BadgeName, typeof(RectTransform), typeof(Text));
                RectTransform rect = go.GetComponent<RectTransform>();
                rect.SetParent(title.transform, false);
                rect.anchorMin = new Vector2(1f, 0.5f);
                rect.anchorMax = new Vector2(1f, 0.5f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.anchoredPosition = new Vector2(8f, 0f);
                rect.sizeDelta = new Vector2(380f, Mathf.Max(20f, title.rectTransform.rect.height));
                rect.localScale = Vector3.one;
                Text badge = go.GetComponent<Text>();
                badge.font = title.font != null ? title.font : P6_ItemQualityBadges.ResolveFont(title);
                badge.fontSize = Mathf.Max(12, title.fontSize - 2);
                badge.alignment = TextAnchor.MiddleLeft;
                badge.color = new Color(1f, 0.82f, 0.29f, 0.92f);
                badge.raycastTarget = false;
                badge.supportRichText = false;
                badge.horizontalOverflow = HorizontalWrapMode.Overflow;
                badge.verticalOverflow = VerticalWrapMode.Overflow;
                P6_ItemQualityBadges.EnsureOutline(go);
                _badge = badge;
            }
            catch (Exception)
            {
                _badge = null;
            }
        }
    }

    internal static class P9_WindowQualityBadgesContext
    {
        internal const string BadgeName = "QSystemWindowQualityBadge";
    }

    /// <summary>Small corner badge for a station slot's item icon.</summary>
    internal sealed class QualityCornerBadgeHost : MonoBehaviour
    {
        private Text _badge;

        internal void SetText(string text)
        {
            if (_badge == null)
            {
                Create();
            }
            if (_badge == null)
            {
                return;
            }
            if (_badge.text != text)
            {
                _badge.text = text;
            }
            if (!_badge.gameObject.activeSelf)
            {
                _badge.gameObject.SetActive(true);
            }
        }

        internal void Hide()
        {
            if (_badge != null && _badge.gameObject.activeSelf)
            {
                _badge.gameObject.SetActive(false);
            }
        }

        private void Create()
        {
            try
            {
                var go = new GameObject("QSystemStationSlotQuality", typeof(RectTransform), typeof(Text));
                RectTransform rect = go.GetComponent<RectTransform>();
                rect.SetParent(transform, false);
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 1f);
                rect.anchoredPosition = new Vector2(2f, -2f);
                rect.sizeDelta = new Vector2(72f, 16f);
                rect.localScale = Vector3.one;
                Text badge = go.GetComponent<Text>();
                badge.font = P6_ItemQualityBadges.ResolveFont(null);
                badge.fontSize = 12;
                badge.alignment = TextAnchor.UpperLeft;
                badge.color = new Color(1f, 0.82f, 0.29f, 0.92f);
                badge.raycastTarget = false;
                badge.supportRichText = false;
                badge.horizontalOverflow = HorizontalWrapMode.Overflow;
                badge.verticalOverflow = VerticalWrapMode.Overflow;
                P6_ItemQualityBadges.EnsureOutline(go);
                _badge = badge;
            }
            catch (Exception)
            {
                _badge = null;
            }
        }
    }
}
