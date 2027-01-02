using System;
using System.Reflection;
using HarmonyLib;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// Blind-spot fix #1: Matrix synthesis (assemble) mode on research labs.
    /// Mirrors P0_Assembler for LabComponent.InternalUpdateAssemble, clears pool on SetFunction
    /// mode/recipe change, and transfers pooled quality across stacked labs in UpdateOutputToNext.
    /// </summary>
    internal static class P0_LabAssemble
    {
        private struct AssembleState
        {
            public bool valid;
            public int planetId;
            public int entityId;
            public long producedBefore;
        }

        private struct OutputNextState
        {
            public bool valid;
            public int upperEntityId;
            public int upperBefore;
        }

        private static bool _armed;
        private static string _reason = "not attempted";
        private static long _producedCalls;
        private static long _stackTransfers;

        internal static bool Armed { get { return _armed; } }

        internal static void ResetState()
        {
            _producedCalls = 0;
            _stackTransfers = 0;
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

                MethodInfo assemble = typeof(LabComponent).GetMethod("InternalUpdateAssemble",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(float), typeof(int[]), typeof(int[]) }, null);
                if (assemble != null)
                {
                    harmony.Patch(assemble,
                        prefix: new HarmonyMethod(GetStatic("AssemblePrefix")),
                        postfix: new HarmonyMethod(GetStatic("AssemblePostfix")));
                    patched++;
                }

                MethodInfo setFunc = typeof(LabComponent).GetMethod("SetFunction",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(bool), typeof(int), typeof(int), typeof(SignData[]) }, null);
                if (setFunc != null)
                {
                    harmony.Patch(setFunc,
                        prefix: new HarmonyMethod(GetStatic("SetFunctionPrefix")));
                    patched++;
                }

                MethodInfo outputNext = typeof(LabComponent).GetMethod("UpdateOutputToNext",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(LabComponent[]) }, null);
                if (outputNext != null)
                {
                    harmony.Patch(outputNext,
                        prefix: new HarmonyMethod(GetStatic("OutputNextPrefix")),
                        postfix: new HarmonyMethod(GetStatic("OutputNextPostfix")));
                    patched++;
                }

                _armed = patched > 0;
                _reason = "patched " + patched + "/3";
                P5Common.Info("[QSystem][labassemble] armed: " + _reason);
            }
            catch (Exception e)
            {
                _reason = e.GetType().Name + ": " + e.Message;
                P5Common.WarnOnce("labassemble.apply", e.ToString());
            }
        }

        private static MethodInfo GetStatic(string name)
        {
            return typeof(P0_LabAssemble).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
        }

        private static void AssemblePrefix(ref LabComponent __instance, ref float power,
            int[] productRegister, int[] consumeRegister, out AssembleState __state)
        {
            __state = default(AssembleState);
            try
            {
                int entityId = __instance.entityId;
                if (entityId <= 0 || entityId > QualityData.MaxEntityId || !QualityConfig.Enabled.Value)
                {
                    return;
                }

                int planetId = QualityEnv.EnterFromRegisters(productRegister, consumeRegister);
                if (planetId <= 0)
                {
                    return;
                }

                if (QualityConfig.LabSpeedBonus != null && QualityConfig.LabSpeedBonus.Value && power >= 0.1f)
                {
                    float factor = QualityData.LabSpeedFactor(planetId, entityId);
                    if (factor > 1f)
                    {
                        power *= factor;
                    }
                }

                __state.valid = true;
                __state.planetId = planetId;
                __state.entityId = entityId;
                __state.producedBefore = QualityMath.ProducedTotal(__instance.produced);

                QualityData.SetPendingLevel(planetId, entityId, -1);
                QualityData.SetWasReplicating(planetId, entityId, __instance.replicating ? (byte)1 : (byte)0);

                RecipeExecuteData data = __instance.recipeExecuteData;
                if (data == null || data.requireCounts == null || data.requireCounts.Length == 0)
                {
                    return;
                }
                int[] requireCounts = data.requireCounts;
                int[] served = __instance.served;
                int[] incServed = __instance.incServed;
                if (served == null || incServed == null)
                {
                    return;
                }

                int count = requireCounts.Length;
                if (served.Length < count) count = served.Length;
                if (incServed.Length < count) count = incServed.Length;

                int level = Cargo.kIncLevelMax;
                for (int i = 0; i < count; i++)
                {
                    int need = requireCounts[i];
                    if (need <= 0) continue;
                    int have = served[i];
                    if (have <= 0 || have < need) return;
                    int inc = incServed[i] < 0 ? 0 : incServed[i];
                    int avg = QualityMath.BatchInputLevel(inc, have, Cargo.kIncLevelMax);
                    if (avg < level) level = avg;
                }

                QualityData.SetPendingLevel(planetId, entityId, (short)level);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("labassemble.prefix", e);
            }
        }

        private static void AssemblePostfix(ref LabComponent __instance, AssembleState __state)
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
                if (data == null || data.products == null || data.products.Length == 0 || __instance.produced == null)
                {
                    return;
                }

                long producedNow = QualityMath.ProducedTotal(__instance.produced);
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
                    QualityData.AddPool(planetId, entityId, pooled * producedThisCall, producedThisCall);
                    _producedCalls++;
                }

                int pending = QualityData.GetPendingLevel(planetId, entityId);
                bool startedBatch = pending >= 0
                    && __instance.replicating
                    && (QualityData.GetWasReplicating(planetId, entityId) == 0 || producedThisCall > 0);
                if (startedBatch)
                {
                    QualityData.SetInputLevel(planetId, entityId, (short)pending);
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("labassemble.postfix", e);
            }
        }

        private static void SetFunctionPrefix(ref LabComponent __instance, bool _researchMode, int _recpId)
        {
            try
            {
                int entityId = __instance.entityId;
                if (entityId <= 0)
                {
                    return;
                }
                if (_researchMode == __instance.researchMode && _recpId == __instance.recipeId)
                {
                    return;
                }
                int planetId = QualityEnv.CurrentPlanetId;
                if (planetId > 0)
                {
                    QualityData.ClearMachineQuality(planetId, entityId);
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("labassemble.setfunction", e);
            }
        }

        private static void OutputNextPrefix(ref LabComponent __instance, LabComponent[] labPool,
            out OutputNextState __state)
        {
            __state = default(OutputNextState);
            try
            {
                int nextId = __instance.nextLabId;
                if (labPool == null || nextId <= 0 || nextId >= labPool.Length
                    || labPool[nextId].id != nextId || labPool[nextId].produced == null
                    || labPool[nextId].produced.Length == 0 || __instance.produced == null)
                {
                    return;
                }
                __state.valid = true;
                __state.upperEntityId = labPool[nextId].entityId;
                __state.upperBefore = labPool[nextId].produced[0];
            }
            catch (Exception)
            {
            }
        }

        private static void OutputNextPostfix(ref LabComponent __instance, LabComponent[] labPool,
            OutputNextState __state)
        {
            try
            {
                if (!__state.valid || __state.upperBefore <= 0 || labPool == null)
                {
                    return;
                }
                int nextId = __instance.nextLabId;
                if (nextId <= 0 || nextId >= labPool.Length || labPool[nextId].produced == null
                    || labPool[nextId].produced.Length == 0)
                {
                    return;
                }
                int moved = __state.upperBefore - labPool[nextId].produced[0];
                if (moved <= 0)
                {
                    return;
                }
                int planetId = QualityEnv.EnterFromLabPool(labPool);
                if (planetId <= 0)
                {
                    return;
                }
                int takenInc = QualityData.TakeProductInc(planetId, __state.upperEntityId, moved);
                if (takenInc > 0)
                {
                    QualityData.AddPool(planetId, __instance.entityId, takenInc, moved);
                }
                else
                {
                    // Keep pool count aligned with moved items even when quality is 0.
                    QualityData.AddPool(planetId, __instance.entityId, 0, moved);
                }
                _stackTransfers++;
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("labassemble.outputnext", e);
            }
        }

        internal static string Describe()
        {
            return "armed=" + _armed + " reason=" + _reason
                + " producedCalls=" + _producedCalls + " stackTransfers=" + _stackTransfers;
        }
    }
}
