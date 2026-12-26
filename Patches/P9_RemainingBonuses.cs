using System;
using HarmonyLib;
using UnityEngine;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// v0.22.0 (§3.3e): the remaining three building-quality benefits that used to be "10 points
    /// and nothing happens":
    ///   * sorter (InserterComponent): its working power scales with quality -> higher throughput;
    ///   * planetary shield generator (FieldGeneratorComponent): the planet's shield cap and its
    ///     recharge rate scale with the average quality of the installed generators;
    ///   * logistics dispenser (DispenserComponent): its courier speed scales with quality.
    /// Every hook reads the same shared per-point curve and never touches serialized fields.
    /// </summary>
    internal static class P9_RemainingBonuses
    {
        internal static float Factor(int planetId, int entityId)
        {
            try
            {
                if (planetId < 0 || entityId <= 0)
                {
                    return 1f;
                }
                int inc = QualityData.GetBuildingInc(planetId, entityId);
                if (inc <= 0)
                {
                    return 1f;
                }
                float factor = QualityMath.SpeedFactorFor(inc, QualityConfig.SpeedBonusIsCurve,
                    QualityConfig.SpeedPerPointClamped, QualityConfig.MaxSpeedBonusClamped);
                return factor > 1f && !float.IsNaN(factor) ? factor : 1f;
            }
            catch (Exception)
            {
                return 1f;
            }
        }

        internal static string Describe()
        {
            return "sorter speed + dispenser speed + shield generators (charge rate / cap): active="
                + (_sorterTicks + _dispenserTicks + _shieldTicks > 0);
        }

        private static long _sorterTicks;
        private static long _dispenserTicks;
        private static long _shieldTicks;

        // ---- sorter: scale the transient power argument --------------------------------------

        [HarmonyPatch(typeof(InserterComponent), "InternalUpdate", new[]
        {
            typeof(PlanetFactory), typeof(int[][]), typeof(AnimData[]), typeof(float)
        })]
        internal static class InserterSpeed_Prefix
        {
            private static void Prefix(ref InserterComponent __instance, PlanetFactory factory, ref float power)
            {
                try
                {
                    if (QualityConfig.SpeedBonus == null || !QualityConfig.SpeedBonus.Value
                        || factory == null || power < 0.1f)
                    {
                        return;
                    }
                    float factor = Factor(factory.planetId, __instance.entityId);
                    if (factor > 1f)
                    {
                        power *= factor;
                        _sorterTicks++;
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        // ---- dispenser: scale the transient courierSpeed argument ----------------------------

        [HarmonyPatch(typeof(DispenserComponent), "InternalTick", new[]
        {
            typeof(PlanetFactory), typeof(EntityData[]), typeof(DispenserComponent[]), typeof(Vector3),
            typeof(long), typeof(float), typeof(float), typeof(int), typeof(double)
        })]
        internal static class DispenserSpeed_Prefix
        {
            private static void Prefix(DispenserComponent __instance, PlanetFactory factory,
                ref float courierSpeed)
            {
                try
                {
                    if (QualityConfig.SpeedBonus == null || !QualityConfig.SpeedBonus.Value
                        || factory == null || courierSpeed <= 0f)
                    {
                        return;
                    }
                    float factor = Factor(factory.planetId, __instance.entityId);
                    if (factor > 1f)
                    {
                        courierSpeed *= factor;
                        _dispenserTicks++;
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        // ---- planetary shield: cap and recharge rate -----------------------------------------

        private static float ShieldFactor(PlanetATField field)
        {
            try
            {
                if (field == null || field.factory == null || field.planet == null || field.defense == null)
                {
                    return 1f;
                }
                DataPool<FieldGeneratorComponent> generators = field.defense.fieldGenerators;
                if (generators == null || generators.buffer == null)
                {
                    return 1f;
                }
                FieldGeneratorComponent[] buffer = generators.buffer;
                int limit = generators.cursor;
                if (limit > buffer.Length)
                {
                    limit = buffer.Length;
                }
                int sum = 0;
                int count = 0;
                for (int i = 0; i < limit; i++)
                {
                    if (buffer[i].id != i || buffer[i].entityId <= 0)
                    {
                        continue;
                    }
                    int inc = QualityData.GetBuildingInc(field.planet.id, buffer[i].entityId);
                    if (inc > 0)
                    {
                        sum += inc;
                        count++;
                    }
                }
                if (count <= 0)
                {
                    return 1f;
                }
                int average = (sum + count / 2) / count;
                if (average > Cargo.kIncLevelMax)
                {
                    average = Cargo.kIncLevelMax;
                }
                float factor = QualityMath.SpeedFactorFor(average, QualityConfig.SpeedBonusIsCurve,
                    QualityConfig.SpeedPerPointClamped, QualityConfig.MaxSpeedBonusClamped);
                return factor > 1f && !float.IsNaN(factor) ? factor : 1f;
            }
            catch (Exception)
            {
                return 1f;
            }
        }

        [HarmonyPatch(typeof(PlanetATField), "RecalculatePhysicsShape")]
        internal static class ShieldCap_Postfix
        {
            private static void Postfix(PlanetATField __instance)
            {
                try
                {
                    if (QualityConfig.ShieldBonus == null || !QualityConfig.ShieldBonus.Value
                        || __instance == null || __instance.energyMaxTarget <= 0)
                    {
                        return;
                    }
                    float factor = ShieldFactor(__instance);
                    if (factor > 1f)
                    {
                        long boosted = (long)((double)__instance.energyMaxTarget * factor);
                        if (boosted > __instance.energyMaxTarget)
                        {
                            __instance.energyMaxTarget = boosted;
                            _shieldTicks++;
                        }
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        [HarmonyPatch(typeof(PlanetATField), "UpdateEnergy")]
        internal static class ShieldCharge_Postfix
        {
            private static void Postfix(PlanetATField __instance)
            {
                try
                {
                    if (QualityConfig.ShieldBonus == null || !QualityConfig.ShieldBonus.Value
                        || __instance == null || __instance.energy >= __instance.energyMax)
                    {
                        return;
                    }
                    // atFieldRechargeCurrent = energy added this tick * 60 (DefenseSystem resets
                    // it before PowerSystem charges). Only boost while the field is actually
                    // being charged, never create energy out of nothing.
                    long perTick = __instance.atFieldRechargeCurrent / 60L;
                    if (perTick <= 0)
                    {
                        return;
                    }
                    float factor = ShieldFactor(__instance);
                    if (factor <= 1f)
                    {
                        return;
                    }
                    long extra = (long)((double)perTick * (factor - 1.0));
                    if (extra <= 0)
                    {
                        return;
                    }
                    long energy = __instance.energy + extra;
                    __instance.energy = energy > __instance.energyMax ? __instance.energyMax : energy;
                    _shieldTicks++;
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
