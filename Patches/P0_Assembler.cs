using System;
using HarmonyLib;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// M1 spec 3.2/3.3 (R-1 inheritance) with batch-boundary semantics matching vanilla
    /// AssemblerComponent.InternalUpdate (asm_full.cs:25538-25748):
    ///  - vanilla computes the batch quality (num7, 25687-25723) ONLY when it starts a new
    ///    batch, from served[]/incServed[] BEFORE split_inc_level consumes them.
    ///  - the Prefix must NOT overwrite inputLevel every tick. It only predicts the quality of a
    ///    batch that can start this call and stores it in pendingLevel; the Postfix commits it only
    ///    when the call actually started a batch.
    ///  - products are pooled with the quality of the batch that produced them.
    ///  - the extra productive output (extraTime block) belongs to the running batch.
    ///
    /// v0.22.0 (§1 dynamic product slots, Q-C2/Q-H5): the old code kept a per-entity
    /// prevProduced[entityId*4+slot] snapshot and truncated produced[] to 4 slots. Recipes from
    /// PyPort/RecipeSlots can have 6+ products, so the 5th/6th products never entered the pool while
    /// PickFrom still consumed pooled points (the pool starved). The Prefix now records the SUM of
    /// produced[] (whatever its length) in its __state; the Postfix compares it with the sum after
    /// the vanilla tick. This still gives a correct baseline after a load (prefix runs before the
    /// first tick, so preloaded produced items are not counted as fresh production) and needs no
    /// per-entity memory at all.
    ///
    /// The planet is resolved from the productRegister/consumeRegister arrays passed to
    /// InternalUpdate (see QualityEnv.EnterFromRegisters): the tail calls run on parallel worker
    /// threads where the serial FactorySystem.GameTick ambient scope is not valid.
    /// </summary>
    [HarmonyPatch(typeof(AssemblerComponent), "InternalUpdate")]
    internal static class Assembler_InternalUpdate_Quality
    {
        private const int DebugLogLimit = 20;
        private const int BatchProbeLimit = 60;
        private static int _reconcileLogs;
        private static int _batchProbes;

        private struct State
        {
            public int planetId;
            public int entityId;
            public long producedBefore;
            public bool valid;
        }

        private static void Prefix(ref AssemblerComponent __instance, int[] productRegister,
            int[] consumeRegister, out State __state)
        {
            __state = new State();
            try
            {
                int entityId = __instance.entityId;
                if (entityId <= 0)
                {
                    return;
                }

                if (entityId > QualityData.MaxEntityId)
                {
                    QualityEnv.WarnOnce("assembler.entityId",
                        "assembler ignored an out-of-range entityId=" + entityId
                        + " (planet=" + QualityEnv.CurrentPlanetId + ", max=" + QualityData.MaxEntityId + ")");
                    return;
                }

                if (!QualityConfig.Enabled.Value)
                {
                    return;
                }

                int planetId = QualityEnv.EnterFromRegisters(productRegister, consumeRegister);
                if (planetId <= 0)
                {
                    return;
                }

                __state.planetId = planetId;
                __state.entityId = entityId;
                __state.producedBefore = QualityMath.ProducedTotal(__instance.produced);
                __state.valid = true;

                // Always drop the previous tick's prediction first: a stale pending level must
                // never be committed by a call that did not start a batch.
                QualityData.SetPendingLevel(planetId, entityId, -1);
                QualityData.SetWasReplicating(planetId, entityId, __instance.replicating ? (byte)1 : (byte)0);

                RecipeExecuteData data = __instance.recipeExecuteData;
                if (data == null)
                {
                    return;
                }

                int[] requireCounts = data.requireCounts;
                if (requireCounts == null || requireCounts.Length == 0)
                {
                    return;
                }

                int[] served = __instance.served;
                int[] incServed = __instance.incServed;
                if (served == null || incServed == null)
                {
                    return;
                }

                int count = requireCounts.Length;
                if (served.Length < count)
                {
                    count = served.Length;
                }
                if (incServed.Length < count)
                {
                    count = incServed.Length;
                }

                int level = Cargo.kIncLevelMax;
                for (int i = 0; i < count; i++)
                {
                    int need = requireCounts[i];
                    if (need <= 0)
                    {
                        continue;
                    }

                    int have = served[i];
                    // Same gate as vanilla asm_full.cs:25696: cannot start a batch.
                    if (have <= 0 || have < need)
                    {
                        return;
                    }

                    int inc = incServed[i];
                    if (inc < 0)
                    {
                        inc = 0;
                    }

                    // v0.19.1: round half up so a batch whose ingredients average 5.5+ keeps the
                    // higher level.
                    int average = QualityMath.BatchInputLevel(inc, have, Cargo.kIncLevelMax);
                    if (average < level)
                    {
                        level = average;
                    }
                }

                if (QualityConfig.DevMode && _batchProbes < BatchProbeLimit)
                {
                    _batchProbes++;
                    string slots = "";
                    for (int i = 0; i < count; i++)
                    {
                        slots += " s" + i + "=" + served[i] + "/" + incServed[i] + "/" + requireCounts[i];
                    }
                    Plugin.Log.LogInfo("[QSystem][assembler][batch] eid=" + entityId
                        + " planet=" + planetId + " lvl=" + level + slots);
                }

                QualityData.SetPendingLevel(planetId, entityId, (short)level);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("assembler.prefix", e);
            }
        }

        private static void Postfix(ref AssemblerComponent __instance, int[] productRegister,
            int[] consumeRegister, State __state)
        {
            try
            {
                if (!__state.valid || !QualityConfig.Enabled.Value)
                {
                    return;
                }

                int planetId = __state.planetId;
                int entityId = __state.entityId;

                RecipeExecuteData data = __instance.recipeExecuteData;
                if (data == null || data.products == null || data.products.Length == 0)
                {
                    return;
                }

                int[] produced = __instance.produced;
                if (produced == null)
                {
                    return;
                }

                // Dynamic slot count: sum every produced[] slot, not just 4.
                long producedNow = QualityMath.ProducedTotal(produced);
                long delta = producedNow - __state.producedBefore;
                int netProduced = delta > int.MaxValue ? int.MaxValue
                    : delta < int.MinValue ? int.MinValue : (int)delta;

                int inherited = QualityData.GetInputLevel(planetId, entityId);
                int quality = inherited < 0 ? 0 : inherited;

                int pickedThisTick = QualityData.ConsumeProductPicked(planetId, entityId);
                int producedThisCall = QualityMath.ProducedDelta(netProduced, pickedThisTick);

                if (producedThisCall > 0)
                {
                    int pooled = QualityRules.RollCycleQuality(planetId, entityId, quality);
                    int poolBefore = QualityData.GetPoolInc(planetId, entityId);
                    int countBefore = QualityData.GetPoolCount(planetId, entityId);
                    QualityData.AddPool(planetId, entityId, pooled * producedThisCall, producedThisCall);
                    if (QualityConfig.DevMode && _reconcileLogs < DebugLogLimit)
                    {
                        _reconcileLogs++;
                        Plugin.Log.LogInfo("[QSystem][assembler] pool credited produced="
                            + producedThisCall + " net=" + netProduced + " picked=" + pickedThisTick
                            + " pooled=" + pooled + " in=" + quality
                            + " pool=" + poolBefore + "/" + countBefore
                            + "->" + QualityData.GetPoolInc(planetId, entityId)
                            + "/" + QualityData.GetPoolCount(planetId, entityId));
                    }
                }

                // Commit the new batch only if this call actually started one:
                //  - replicating==true after the call, and
                //  - either we were idle before (normal start) or production happened (finish+start).
                int pending = QualityData.GetPendingLevel(planetId, entityId);
                bool startedBatch = pending >= 0
                    && __instance.replicating
                    && (QualityData.GetWasReplicating(planetId, entityId) == 0 || producedThisCall > 0);
                if (startedBatch)
                {
                    int previous = QualityData.GetInputLevel(planetId, entityId);
                    QualityData.SetInputLevel(planetId, entityId, (short)pending);
                    if (QualityConfig.DevMode && _batchProbes < BatchProbeLimit)
                    {
                        _batchProbes++;
                        Plugin.Log.LogInfo("[QSystem][assembler][batch] eid=" + entityId
                            + " commit in=" + previous + "->" + pending
                            + " produced=" + producedThisCall);
                    }
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("assembler.postfix", e);
            }
        }

    }

    /// <summary>
    /// v0.22.0 (Q-H5): a recipe change must not inherit the previous recipe's product pool, batch
    /// quality or pick counters. Vanilla clears served[]/produced[] in SetRecipe, so the old pool
    /// could be drained by products of the new recipe ("recipe switching washes quality"). Only
    /// clear when the recipe actually changes: SetRecipe is also called with the same id by other
    /// code paths and during a load (before the quality sidecar is restored).
    /// </summary>
    [HarmonyPatch(typeof(AssemblerComponent), "SetRecipe", new[] { typeof(int), typeof(SignData[]) })]
    internal static class Assembler_SetRecipe_ClearQuality
    {
        private static void Prefix(ref AssemblerComponent __instance, int recpId)
        {
            try
            {
                int entityId = __instance.entityId;
                if (entityId <= 0 || recpId == __instance.recipeId)
                {
                    return;
                }
                int planetId = QualityEnv.CurrentPlanetId;
                if (planetId <= 0)
                {
                    return;
                }
                QualityData.ClearMachineQuality(planetId, entityId);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("assembler.setrecipe", e);
            }
        }
    }
}
