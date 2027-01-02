using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// Scheme 1: Proliferator bottles fed into a spray coater carry their own quality points into
    /// a persisted tank ledger (<see cref="QualityData.AddSprayerCatalyst"/>), raising the effective
    /// spray ability:
    ///   Mk.I  (1141): 1 -> 4
    ///   Mk.II (1142): 2 -> 6
    ///   Mk.III(1143): 4 -> 9  (plus sprayerIncBonus +1 -> up to 10)
    ///
    /// Save safety: SpraycoaterComponent.incAbility is temporarily raised only for the duration of
    /// InternalUpdate and ALWAYS restored to the vanilla base ability in the Finalizer so the .dsv
    /// never persists a modified incAbility.
    /// </summary>
    internal static class P6_SprayerCatalyst
    {
        internal const string Tag = "[QSystem][spraycat] ";

        private struct TickState
        {
            public bool valid;
            public int planetId;
            public int entityId;
            public int beforeTotal;
        }

        private struct WindowState
        {
            public bool valid;
            public int planetId;
            public int entityId;
            public int spraycoaterId;
            public int beforeTotal;
            public int handCountBefore;
            public int handIncBefore;
        }

        private struct FastFillState
        {
            public bool valid;
            public int planetId;
            public int entityId;
            public int spraycoaterId;
            public int beforeTotal;
            public int perItemQuality;
        }

        [ThreadStatic] private static int _beltAddedUses;

        private static bool _armed;
        private static bool _transpilerOk;
        private static string _reason = "not attempted";
        private static long _beltRefills;
        private static long _boostedTicks;

        private static readonly MethodInfo BeltPickedHelper = typeof(P6_SprayerCatalyst).GetMethod(
            "OnBeltCatalystPicked",
            BindingFlags.NonPublic | BindingFlags.Static,
            null,
            new[] { typeof(SpraycoaterComponent).MakeByRefType(), typeof(CargoTraffic), typeof(byte), typeof(byte) },
            null);

        internal static bool Armed { get { return _armed; } }

        internal static void ResetState()
        {
            _beltAddedUses = 0;
            _beltRefills = 0;
            _boostedTicks = 0;
        }

        internal static void Apply(Harmony harmony)
        {
            _armed = false;
            _transpilerOk = false;
            _reason = "not attempted";
            try
            {
                if (harmony == null)
                {
                    _reason = "null harmony";
                    return;
                }

                // Hook A: SpraycoaterComponent.InternalUpdate (Prefix + Transpiler + Postfix + Finalizer)
                MethodInfo internalUpdate = typeof(SpraycoaterComponent).GetMethod("InternalUpdate",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(CargoTraffic), typeof(AnimData[]), typeof(int[]) }, null);
                if (internalUpdate == null)
                {
                    _reason = "SpraycoaterComponent.InternalUpdate not found";
                    P5Common.WarnOnce("spraycat.apply", _reason);
                    return;
                }

                MethodInfo iuPrefix = GetStatic("InternalUpdatePrefix");
                MethodInfo iuTranspiler = GetStatic("InternalUpdateTranspiler");
                MethodInfo iuPostfix = GetStatic("InternalUpdatePostfix");
                MethodInfo iuFinalizer = GetStatic("InternalUpdateFinalizer");
                harmony.Patch(internalUpdate,
                    prefix: new HarmonyMethod(iuPrefix),
                    postfix: new HarmonyMethod(iuPostfix),
                    transpiler: new HarmonyMethod(iuTranspiler),
                    finalizer: new HarmonyMethod(iuFinalizer),
                    ilmanipulator: null);

                // Hook B: UISpraycoaterWindow._OnUpdate (hand insert / takeback)
                MethodInfo winUpdate = typeof(UISpraycoaterWindow).GetMethod("_OnUpdate",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    Type.EmptyTypes, null);
                if (winUpdate != null)
                {
                    harmony.Patch(winUpdate,
                        prefix: new HarmonyMethod(GetStatic("WindowUpdatePrefix")),
                        postfix: new HarmonyMethod(GetStatic("WindowUpdatePostfix")));
                }

                // Hook C: PlanetFactory.EntityFastFillIn
                MethodInfo fastFill = typeof(PlanetFactory).GetMethod("EntityFastFillIn",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(int), typeof(bool), typeof(ItemBundle).MakeByRefType() }, null);
                if (fastFill != null)
                {
                    harmony.Patch(fastFill,
                        prefix: new HarmonyMethod(GetStatic("FastFillPrefix")),
                        postfix: new HarmonyMethod(GetStatic("FastFillPostfix")));
                }

                // Hook D: CargoTraffic.ClearItems_Spraycoater & TakeBackItems_Spraycoater
                MethodInfo clearItems = typeof(CargoTraffic).GetMethod("ClearItems_Spraycoater",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(int) }, null);
                if (clearItems != null)
                {
                    harmony.Patch(clearItems, postfix: new HarmonyMethod(GetStatic("ClearItemsPostfix")));
                }

                MethodInfo takeBack = typeof(CargoTraffic).GetMethod("TakeBackItems_Spraycoater",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(Player), typeof(int) }, null);
                if (takeBack != null)
                {
                    harmony.Patch(takeBack,
                        prefix: new HarmonyMethod(GetStatic("TakeBackPrefix")),
                        postfix: new HarmonyMethod(GetStatic("TakeBackPostfix")));
                }

                // Hook E: UISpraycoaterWindow.RefreshSpraycoaterWindow
                MethodInfo refresh = typeof(UISpraycoaterWindow).GetMethod("RefreshSpraycoaterWindow",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(SpraycoaterComponent) }, null);
                if (refresh != null)
                {
                    harmony.Patch(refresh, postfix: new HarmonyMethod(GetStatic("RefreshWindowPostfix")));
                }

                _armed = true;
                _reason = _transpilerOk ? "ok (belt+window+fastfill+takeback+ui)" : "ok (no belt transpiler site)";
                P5Common.Info(Tag + "armed: " + _reason);
            }
            catch (Exception e)
            {
                _reason = e.GetType().Name + ": " + e.Message;
                P5Common.WarnOnce("spraycat.apply", e.ToString());
            }
        }

        private static MethodInfo GetStatic(string name)
        {
            return typeof(P6_SprayerCatalyst).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
        }

        internal static int BaseAbilityOf(int incItemId)
        {
            if (incItemId == 1141) return 1;
            if (incItemId == 1142) return 2;
            if (incItemId == 1143) return 4;
            try
            {
                if (incItemId > 0 && LDB.items != null)
                {
                    ItemProto proto = LDB.items.Select(incItemId);
                    if (proto != null && proto.Ability > 0)
                    {
                        return proto.Ability;
                    }
                }
            }
            catch (Exception)
            {
            }
            return 0;
        }

        internal static int EffectiveAbilityFor(int planetId, int entityId, int incItemId, int fallbackAbility)
        {
            int baseAbility = BaseAbilityOf(incItemId);
            if (baseAbility <= 0)
            {
                baseAbility = fallbackAbility;
            }
            if (baseAbility <= 0 || planetId < 0 || entityId <= 0)
            {
                return baseAbility;
            }
            int catQ = QualityData.GetSprayerCatalystQuality(planetId, entityId);
            return QualityMath.EffectiveSprayAbility(incItemId, baseAbility, catQ, Cargo.kIncLevelMax);
        }

        private static int ResolvePlanetId(CargoTraffic traffic)
        {
            try
            {
                if (traffic != null && traffic.factory != null && traffic.factory.planetId >= 0)
                {
                    return traffic.factory.planetId;
                }
            }
            catch (Exception)
            {
            }
            return QualityEnv.CurrentPlanetId;
        }

        // ---- Hook A: SpraycoaterComponent.InternalUpdate ----------------------------------

        private static void InternalUpdatePrefix(ref SpraycoaterComponent __instance, CargoTraffic __0,
            out TickState __state)
        {
            __state = default(TickState);
            _beltAddedUses = 0;
            try
            {
                if (!QualityConfig.Enabled.Value || __instance.entityId <= 0)
                {
                    return;
                }
                int planetId = ResolvePlanetId(__0);
                if (planetId < 0)
                {
                    return;
                }

                __state.valid = true;
                __state.planetId = planetId;
                __state.entityId = __instance.entityId;
                __state.beforeTotal = (__instance.incCount > 0 ? __instance.incCount : 0)
                    + (__instance.extraIncCount > 0 ? __instance.extraIncCount : 0);

                if (__instance.incItemId > 0)
                {
                    int baseAbility = BaseAbilityOf(__instance.incItemId);
                    if (baseAbility > 0)
                    {
                        int catQ = QualityData.GetSprayerCatalystQuality(planetId, __instance.entityId);
                        int eff = QualityMath.EffectiveSprayAbility(__instance.incItemId, baseAbility, catQ,
                            Cargo.kIncLevelMax);
                        __instance.incAbility = eff;
                        if (eff > baseAbility)
                        {
                            _boostedTicks++;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("spraycat.prefix", e);
            }
        }

        private static void InternalUpdatePostfix(ref SpraycoaterComponent __instance, TickState __state)
        {
            try
            {
                if (!__state.valid)
                {
                    return;
                }
                int afterTotal = (__instance.incCount > 0 ? __instance.incCount : 0)
                    + (__instance.extraIncCount > 0 ? __instance.extraIncCount : 0);
                int consumed = (__state.beforeTotal + _beltAddedUses) - afterTotal;
                QualityData.ConsumeSprayerCatalyst(__state.planetId, __state.entityId,
                    consumed > 0 ? consumed : 0, afterTotal);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("spraycat.postfix", e);
            }
        }

        private static void InternalUpdateFinalizer(ref SpraycoaterComponent __instance, TickState __state)
        {
            try
            {
                // Always restore vanilla incAbility so .dsv saves never persist boosted values.
                if (__state.valid)
                {
                    __instance.incAbility = __instance.incItemId > 0 ? BaseAbilityOf(__instance.incItemId) : 0;
                }
            }
            catch (Exception)
            {
            }
            _beltAddedUses = 0;
        }

        private static IEnumerable<CodeInstruction> InternalUpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            try
            {
                if (BeltPickedHelper == null)
                {
                    P5Common.WarnOnce("spraycat.transpiler", "BeltPickedHelper missing");
                    return list;
                }

                int matchIdx = -1;
                int matches = 0;
                for (int i = 2; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if ((ci.opcode != OpCodes.Callvirt && ci.opcode != OpCodes.Call)
                        || !(ci.operand is MethodInfo mi)
                        || mi.DeclaringType != typeof(CargoPath)
                        || mi.Name != "TryPickItem"
                        || mi.GetParameters().Length != 5)
                    {
                        continue;
                    }
                    matchIdx = i;
                    matches++;
                }

                if (matches != 1 || matchIdx < 2)
                {
                    P5Common.WarnOnce("spraycat.transpiler.site",
                        "expected 1 CargoPath.TryPickItem(5) site, found " + matches);
                    return list;
                }

                CodeInstruction stackAddr = list[matchIdx - 2];
                CodeInstruction incAddr = list[matchIdx - 1];
                if ((stackAddr.opcode != OpCodes.Ldloca && stackAddr.opcode != OpCodes.Ldloca_S)
                    || (incAddr.opcode != OpCodes.Ldloca && incAddr.opcode != OpCodes.Ldloca_S))
                {
                    P5Common.WarnOnce("spraycat.transpiler.locals",
                        "unexpected stack/inc ldloca opcodes around TryPickItem");
                    return list;
                }

                int bleIdx = -1;
                int end = Math.Min(list.Count - 1, matchIdx + 3);
                for (int j = matchIdx + 1; j <= end; j++)
                {
                    if (list[j].opcode == OpCodes.Ble || list[j].opcode == OpCodes.Ble_S)
                    {
                        bleIdx = j;
                        break;
                    }
                }
                if (bleIdx < 0)
                {
                    P5Common.WarnOnce("spraycat.transpiler.ble", "ble branch after TryPickItem not found");
                    return list;
                }

                OpCode ldStackOp = stackAddr.opcode == OpCodes.Ldloca_S ? OpCodes.Ldloc_S : OpCodes.Ldloc;
                OpCode ldIncOp = incAddr.opcode == OpCodes.Ldloca_S ? OpCodes.Ldloc_S : OpCodes.Ldloc;

                var injected = new[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldarg_1),
                    new CodeInstruction(ldStackOp, stackAddr.operand),
                    new CodeInstruction(ldIncOp, incAddr.operand),
                    new CodeInstruction(OpCodes.Call, BeltPickedHelper)
                };
                list.InsertRange(bleIdx + 1, injected);
                _transpilerOk = true;
            }
            catch (Exception e)
            {
                P5Common.WarnOnce("spraycat.transpiler", e.ToString());
            }
            return list;
        }

        private static void OnBeltCatalystPicked(ref SpraycoaterComponent comp, CargoTraffic traffic,
            byte stack, byte inc)
        {
            try
            {
                if (stack <= 0 || comp.entityId <= 0 || comp.incItemId <= 0)
                {
                    return;
                }
                int planetId = ResolvePlanetId(traffic);
                if (planetId < 0)
                {
                    return;
                }

                int sprayTimes = comp.incSprayTimes > 0 ? comp.incSprayTimes : 1;
                int rem = inc;
                int totalAdded = 0;
                for (int j = 0; j < stack; j++)
                {
                    int left = stack - j;
                    int q = (int)((float)rem / (float)left + 0.5f);
                    if (q < 0) q = 0;
                    if (q > 10) q = 10;
                    int extra = (int)((double)sprayTimes * ((double)Cargo.incTable[q] * 0.001) + 0.1);
                    int bottleUses = sprayTimes + (extra > 0 ? extra : 0);
                    QualityData.AddSprayerCatalyst(planetId, comp.entityId, bottleUses, q);
                    totalAdded += bottleUses;
                    rem -= q;
                }

                _beltAddedUses += totalAdded;
                _beltRefills++;

                // Immediately refresh incAbility so a freshly refilled empty coater sprays at the
                // boosted ability on the very same tick.
                int baseAbility = BaseAbilityOf(comp.incItemId);
                if (baseAbility > 0)
                {
                    int catQ = QualityData.GetSprayerCatalystQuality(planetId, comp.entityId);
                    comp.incAbility = QualityMath.EffectiveSprayAbility(comp.incItemId, baseAbility, catQ,
                        Cargo.kIncLevelMax);
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("spraycat.beltpick", e);
            }
        }

        // ---- Hook B: UISpraycoaterWindow._OnUpdate ----------------------------------------

        private static void WindowUpdatePrefix(UISpraycoaterWindow __instance, out WindowState __state)
        {
            __state = default(WindowState);
            try
            {
                if (__instance == null || __instance.factory == null || __instance.traffic == null
                    || __instance.player == null || __instance.spraycoaterId <= 0)
                {
                    return;
                }
                SpraycoaterComponent[] pool = __instance.traffic.spraycoaterPool;
                int id = __instance.spraycoaterId;
                if (pool == null || id >= pool.Length || pool[id].id != id)
                {
                    return;
                }
                __state.valid = true;
                __state.planetId = __instance.factory.planetId;
                __state.entityId = pool[id].entityId;
                __state.spraycoaterId = id;
                __state.beforeTotal = (pool[id].incCount > 0 ? pool[id].incCount : 0)
                    + (pool[id].extraIncCount > 0 ? pool[id].extraIncCount : 0);
                __state.handCountBefore = __instance.player.inhandItemCount;
                __state.handIncBefore = __instance.player.inhandItemInc;
            }
            catch (Exception)
            {
            }
        }

        private static void WindowUpdatePostfix(UISpraycoaterWindow __instance, WindowState __state)
        {
            try
            {
                if (!__state.valid || __instance == null || __instance.traffic == null || __instance.player == null)
                {
                    return;
                }
                SpraycoaterComponent[] pool = __instance.traffic.spraycoaterPool;
                int id = __state.spraycoaterId;
                if (pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
                {
                    return;
                }
                int afterTotal = (pool[id].incCount > 0 ? pool[id].incCount : 0)
                    + (pool[id].extraIncCount > 0 ? pool[id].extraIncCount : 0);
                if (afterTotal > __state.beforeTotal)
                {
                    int added = afterTotal - __state.beforeTotal;
                    int perQ = QualityMath.PerItemPoints(__state.handIncBefore, __state.handCountBefore);
                    QualityData.AddSprayerCatalyst(__state.planetId, __state.entityId, added, perQ);
                }
                else if (afterTotal < __state.beforeTotal)
                {
                    int removed = __state.beforeTotal - afterTotal;
                    int avgQ = QualityData.GetSprayerCatalystQuality(__state.planetId, __state.entityId);
                    if (avgQ > 0 && __instance.player.inhandItemCount == __state.handCountBefore + 1)
                    {
                        __instance.player.SetHandItemInc_Unsafe(__instance.player.inhandItemInc + avgQ);
                    }
                    QualityData.ConsumeSprayerCatalyst(__state.planetId, __state.entityId, removed, afterTotal);
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("spraycat.window", e);
            }
        }

        // ---- Hook C: PlanetFactory.EntityFastFillIn ---------------------------------------

        private static void FastFillPrefix(PlanetFactory __instance, int entityId, bool fromPackage,
            out FastFillState __state)
        {
            __state = default(FastFillState);
            try
            {
                if (__instance == null || __instance.entityPool == null || __instance.cargoTraffic == null
                    || entityId <= 0 || entityId >= __instance.entityPool.Length)
                {
                    return;
                }
                int sid = __instance.entityPool[entityId].spraycoaterId;
                SpraycoaterComponent[] pool = __instance.cargoTraffic.spraycoaterPool;
                if (sid <= 0 || pool == null || sid >= pool.Length || pool[sid].id != sid)
                {
                    return;
                }
                Player player = GameMain.mainPlayer;
                if (player == null)
                {
                    return;
                }

                int perQ = 0;
                if (fromPackage && player.package != null && player.package.grids != null)
                {
                    int targetItem = pool[sid].incItemId;
                    StorageComponent.GRID[] grids = player.package.grids;
                    int limit = Math.Min(player.package.size, grids.Length);
                    if (targetItem <= 0)
                    {
                        int[] incItems = { 1143, 1142, 1141 };
                        for (int k = 0; k < incItems.Length && targetItem <= 0; k++)
                        {
                            for (int g = limit - 1; g >= 0; g--)
                            {
                                if (grids[g].itemId == incItems[k] && grids[g].count > 0)
                                {
                                    targetItem = incItems[k];
                                    perQ = QualityMath.PerItemPoints(grids[g].inc, grids[g].count);
                                    break;
                                }
                            }
                        }
                    }
                    else
                    {
                        for (int g = limit - 1; g >= 0; g--)
                        {
                            if (grids[g].itemId == targetItem && grids[g].count > 0)
                            {
                                perQ = QualityMath.PerItemPoints(grids[g].inc, grids[g].count);
                                break;
                            }
                        }
                    }
                }
                else if (player.inhandItemId > 0 && player.inhandItemCount > 0)
                {
                    perQ = QualityMath.PerItemPoints(player.inhandItemInc, player.inhandItemCount);
                }

                __state.valid = true;
                __state.planetId = __instance.planetId;
                __state.entityId = entityId;
                __state.spraycoaterId = sid;
                __state.beforeTotal = (pool[sid].incCount > 0 ? pool[sid].incCount : 0)
                    + (pool[sid].extraIncCount > 0 ? pool[sid].extraIncCount : 0);
                __state.perItemQuality = perQ;
            }
            catch (Exception)
            {
            }
        }

        private static void FastFillPostfix(PlanetFactory __instance, FastFillState __state)
        {
            try
            {
                if (!__state.valid || __instance == null || __instance.cargoTraffic == null)
                {
                    return;
                }
                SpraycoaterComponent[] pool = __instance.cargoTraffic.spraycoaterPool;
                int sid = __state.spraycoaterId;
                if (pool == null || sid <= 0 || sid >= pool.Length || pool[sid].id != sid)
                {
                    return;
                }
                int afterTotal = (pool[sid].incCount > 0 ? pool[sid].incCount : 0)
                    + (pool[sid].extraIncCount > 0 ? pool[sid].extraIncCount : 0);
                if (afterTotal > __state.beforeTotal)
                {
                    QualityData.AddSprayerCatalyst(__state.planetId, __state.entityId,
                        afterTotal - __state.beforeTotal, __state.perItemQuality);
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("spraycat.fastfill", e);
            }
        }

        // ---- Hook D: Clear & TakeBack -----------------------------------------------------

        private static void ClearItemsPostfix(CargoTraffic __instance, int spraycoaterId)
        {
            try
            {
                if (__instance == null || __instance.spraycoaterPool == null
                    || spraycoaterId <= 0 || spraycoaterId >= __instance.spraycoaterPool.Length)
                {
                    return;
                }
                int entityId = __instance.spraycoaterPool[spraycoaterId].entityId;
                int planetId = ResolvePlanetId(__instance);
                if (planetId >= 0 && entityId > 0)
                {
                    QualityData.ClearSprayerTank(planetId, entityId);
                }
            }
            catch (Exception)
            {
            }
        }

        private static bool TakeBackPrefix(CargoTraffic __instance, Player player, int spraycoaterId)
        {
            try
            {
                if (__instance == null || player == null || __instance.spraycoaterPool == null
                    || spraycoaterId <= 0 || spraycoaterId >= __instance.spraycoaterPool.Length)
                {
                    return true;
                }
                SpraycoaterComponent comp = __instance.spraycoaterPool[spraycoaterId];
                if (comp.id != spraycoaterId || comp.incItemId == 0 || comp.incCount == 0)
                {
                    return true;
                }
                int planetId = ResolvePlanetId(__instance);
                int avgQ = QualityData.GetSprayerCatalystQuality(planetId, comp.entityId);
                if (avgQ <= 0)
                {
                    return true;
                }
                ItemProto itemProto = LDB.items.Select(comp.incItemId);
                if (itemProto == null || itemProto.HpMax <= 0)
                {
                    return true;
                }
                int count = comp.incCount / itemProto.HpMax;
                if (count > 0)
                {
                    int inc = count * avgQ;
                    int upCount = player.TryAddItemToPackage(comp.incItemId, count, inc, true, comp.entityId);
                    UIItemup.Up(comp.incItemId, upCount);
                    __instance.spraycoaterPool[spraycoaterId].incItemId = 0;
                    __instance.spraycoaterPool[spraycoaterId].incAbility = 0;
                    __instance.spraycoaterPool[spraycoaterId].incCount = 0;
                    __instance.spraycoaterPool[spraycoaterId].extraIncCount = 0;
                }
                QualityData.ClearSprayerTank(planetId, comp.entityId);
                return false;
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("spraycat.takeback", e);
                return true;
            }
        }

        private static void TakeBackPostfix(CargoTraffic __instance, int spraycoaterId)
        {
            ClearItemsPostfix(__instance, spraycoaterId);
        }

        // ---- Hook E: UISpraycoaterWindow.RefreshSpraycoaterWindow -------------------------

        private static void RefreshWindowPostfix(UISpraycoaterWindow __instance, SpraycoaterComponent spraycoater)
        {
            try
            {
                if (__instance == null || __instance.factory == null
                    || spraycoater.incItemId <= 0 || spraycoater.incCount <= 0)
                {
                    return;
                }
                int eff = EffectiveAbilityFor(__instance.factory.planetId, spraycoater.entityId,
                    spraycoater.incItemId, spraycoater.incAbility);
                if (eff <= spraycoater.incAbility || eff > Cargo.kIncLevelMax)
                {
                    return;
                }
                if (__instance.incInfoText1 != null)
                {
                    __instance.incInfoText1.text = "喷涂增产效果".Translate() + ": "
                        + ((float)Cargo.incTable[eff] * 0.1f).ToString("0.0") + "%";
                }
                if (__instance.incInfoText2 != null)
                {
                    __instance.incInfoText2.text = "喷涂加速效果".Translate() + ": "
                        + ((float)Cargo.accTable[eff] * 0.1f).ToString("0.0") + "%";
                }
                if (__instance.incInfoText3 != null)
                {
                    __instance.incInfoText3.text = "额外电力消耗".Translate() + ": "
                        + ((float)Cargo.powerTable[eff] * 0.1f).ToString("0.0") + "%";
                }
            }
            catch (Exception)
            {
            }
        }

        internal static string Describe()
        {
            return "armed=" + _armed + " reason=" + _reason
                + " beltRefills=" + _beltRefills + " boostedTicks=" + _boostedTicks;
        }
    }
}
