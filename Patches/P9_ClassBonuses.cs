using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// Differentiated building-class quality bonuses:
    ///   * Logistics station: drone/ship speed (1.0x curve -> 2.00x) + warp/carry (0.5x curve -> 1.50x)
    ///   * Energy exchanger: charge/discharge throughput (1.0x curve -> 2.00x)
    ///   * Battlefield analysis base: power/charge speed (1.0x curve -> 2.00x) + construct/pick range (0.5x curve -> 1.50x)
    /// </summary>
    internal static class P9_ClassBonuses
    {
        private static bool _armed;
        private static string _reason = "not attempted";
        private static long _stationLocalHits;
        private static long _stationRemoteHits;
        private static long _exchangerHits;
        private static long _battleBaseHits;

        internal static bool Armed { get { return _armed; } }

        internal static void ResetState()
        {
            _stationLocalHits = 0;
            _stationRemoteHits = 0;
            _exchangerHits = 0;
            _battleBaseHits = 0;
        }

        internal static void Apply(Harmony harmony)
        {
            _armed = false;
            _reason = "not attempted";
            try
            {
                if (harmony == null)
                {
                    _reason = "null harmony";
                    return;
                }

                int patched = 0;

                // Logistics station local tick
                MethodInfo localTick = typeof(StationComponent).GetMethod("InternalTickLocal",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[]
                    {
                        typeof(PlanetFactory), typeof(int), typeof(float), typeof(float), typeof(int),
                        typeof(StationComponent[])
                    }, null);
                if (localTick != null)
                {
                    harmony.Patch(localTick, prefix: new HarmonyMethod(GetStatic("StationLocalPrefix")));
                    patched++;
                }

                // Logistics station remote tick
                MethodInfo remoteTick = typeof(StationComponent).GetMethod("InternalTickRemote",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[]
                    {
                        typeof(PlanetFactory), typeof(int), typeof(float), typeof(float), typeof(int),
                        typeof(StationComponent[]), typeof(AstroData[]),
                        typeof(VectorLF3).MakeByRefType(), typeof(Quaternion).MakeByRefType(),
                        typeof(bool), typeof(int[])
                    }, null);
                if (remoteTick != null)
                {
                    harmony.Patch(remoteTick, prefix: new HarmonyMethod(GetStatic("StationRemotePrefix")));
                    patched++;
                }

                // Energy exchanger throughput
                MethodInfo excCalc = typeof(PowerExchangerComponent).GetMethod("CalculateActualEnergyPerTick",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(bool) }, null);
                if (excCalc != null)
                {
                    harmony.Patch(excCalc, postfix: new HarmonyMethod(GetStatic("ExchangerPostfix")));
                    patched++;
                }

                // Battlefield analysis base speed + range
                MethodInfo babTick = typeof(BattleBaseComponent).GetMethod("InternalUpdate",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(float), typeof(PlanetFactory), typeof(float), typeof(AnimData).MakeByRefType() },
                    null);
                if (babTick != null)
                {
                    harmony.Patch(babTick, prefix: new HarmonyMethod(GetStatic("BattleBasePrefix")));
                    patched++;
                }

                _armed = patched > 0;
                _reason = "patched " + patched + "/4";
                P5Common.Info("[QSystem][classbonus] armed: " + _reason);
            }
            catch (Exception e)
            {
                _reason = e.GetType().Name + ": " + e.Message;
                P5Common.WarnOnce("classbonus.apply", e.ToString());
            }
        }

        private static MethodInfo GetStatic(string name)
        {
            return typeof(P9_ClassBonuses).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
        }

        private static void StationLocalPrefix(StationComponent __instance, ref float droneSpeed,
            ref int droneCarries)
        {
            try
            {
                if (QualityConfig.ChargeBonus == null || !QualityConfig.ChargeBonus.Value || __instance == null)
                {
                    return;
                }
                float factor = P9_RemainingBonuses.Factor(__instance.planetId, __instance.entityId);
                if (factor <= 1f)
                {
                    return;
                }
                droneSpeed *= factor;
                if (droneCarries > 0)
                {
                    int boosted = (int)(droneCarries * QualityMath.HalfCurveFactor(factor) + 0.5f);
                    if (boosted > droneCarries)
                    {
                        droneCarries = boosted;
                    }
                }
                _stationLocalHits++;
            }
            catch (Exception)
            {
            }
        }

        private static void StationRemotePrefix(StationComponent __instance, ref float shipSailSpeed,
            ref float shipWarpSpeed, ref int shipCarries)
        {
            try
            {
                if (QualityConfig.ChargeBonus == null || !QualityConfig.ChargeBonus.Value || __instance == null)
                {
                    return;
                }
                float factor = P9_RemainingBonuses.Factor(__instance.planetId, __instance.entityId);
                if (factor <= 1f)
                {
                    return;
                }
                float half = QualityMath.HalfCurveFactor(factor);
                shipSailSpeed *= factor;
                shipWarpSpeed *= half;
                if (shipCarries > 0)
                {
                    int boosted = (int)(shipCarries * half + 0.5f);
                    if (boosted > shipCarries)
                    {
                        shipCarries = boosted;
                    }
                }
                _stationRemoteHits++;
            }
            catch (Exception)
            {
            }
        }

        private static void ExchangerPostfix(ref PowerExchangerComponent __instance, ref long __result)
        {
            try
            {
                if (QualityConfig.PowerGenBonus == null || !QualityConfig.PowerGenBonus.Value || __result <= 0L)
                {
                    return;
                }
                int planetId = QualityEnv.CurrentPlanetId;
                float factor = P9_RemainingBonuses.Factor(planetId, __instance.entityId);
                if (factor <= 1f)
                {
                    return;
                }
                long boosted = (long)(__result * (double)factor);
                if (boosted > __result)
                {
                    __result = boosted;
                    _exchangerHits++;
                }
            }
            catch (Exception)
            {
            }
        }

        private static void BattleBasePrefix(BattleBaseComponent __instance, PlanetFactory factory,
            ref float power)
        {
            try
            {
                if (QualityConfig.SpeedBonus == null || !QualityConfig.SpeedBonus.Value
                    || __instance == null || factory == null || __instance.entityId <= 0)
                {
                    return;
                }
                float factor = P9_RemainingBonuses.Factor(factory.planetId, __instance.entityId);
                if (factor > 1f && power >= 0.1f)
                {
                    power *= factor;
                }

                float half = QualityMath.HalfCurveFactor(factor);
                EntityData[] entities = factory.entityPool;
                if (entities != null && __instance.entityId < entities.Length && LDB.models != null)
                {
                    ModelProto model = LDB.models.Select(entities[__instance.entityId].modelIndex);
                    PrefabDesc desc = model == null ? null : model.prefabDesc;
                    if (desc != null)
                    {
                        float targetConstruct = desc.constructionRange * half;
                        float targetPick = desc.battleBasePickRange * half;
                        if (Mathf.Abs(__instance.constructRange - targetConstruct) > 0.01f)
                        {
                            __instance.constructRange = targetConstruct;
                        }
                        if (Mathf.Abs(__instance.pickRange - targetPick) > 0.01f)
                        {
                            __instance.pickRange = targetPick;
                        }
                    }
                }
                if (factor > 1f)
                {
                    _battleBaseHits++;
                }
            }
            catch (Exception)
            {
            }
        }

        internal static string Describe()
        {
            return "armed=" + _armed + " reason=" + _reason
                + " hits[local=" + _stationLocalHits + " remote=" + _stationRemoteHits
                + " exc=" + _exchangerHits + " bab=" + _battleBaseHits + "]";
        }
    }
}
