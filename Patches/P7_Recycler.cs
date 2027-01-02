using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// Scheme 2: 25% material disassembly recycler reusing the vanilla spray coater (item 2313).
    /// Non-catalyst, non-raw-resource craftable items arriving on the upper catalyst input belt
    /// (<c>incBeltId</c>) are disassembled into 25% of their main recipe ingredients (exact same
    /// per-item quality, NO +1) and emitted onto the lower belt (<c>cargoBeltId</c>) with full
    /// backpressure and save-persisted output queues.
    /// </summary>
    internal static class P7_Recycler
    {
        internal const string Tag = "[QSystem][recycler]";

        private static readonly int[] CatalystItems = { 1141, 1142, 1143 };
        private const int ScanWindow = 5;
        private const int BeltReadOffset = 2;
        private const int PruneEvery = 1200;

        // ---- tunables (safe defaults; kept for any external callers) ----
        internal static bool RecyclerEnabledValue = true;
        internal static int MinPerItemValue = QualityRecyclerMath.DefaultMinPerItem;
        internal static int PointsPerSprayValue = QualityRecyclerMath.PointsPerSpray;

        private static bool _armed;
        private static string _reason = "not attempted";
        private static MethodInfo _target;

        private static long _disassembled;
        private static long _itemsIn;
        private static long _itemsOut;
        private static long _blocked;
        private static long _pruned;
        private static int _logged;
        private static int _tickCounter;

        // Cache itemId -> valid disassembly RecipeProto (null stored for non-disassemblable items).
        private static readonly ConcurrentDictionary<int, RecipeProto> RecipeCache =
            new ConcurrentDictionary<int, RecipeProto>();

        [ThreadStatic] private static Random _rng;

        private static Random Rng
        {
            get
            {
                if (_rng == null)
                {
                    _rng = new Random(unchecked(Environment.TickCount * 37 + Thread.CurrentThread.ManagedThreadId));
                }
                return _rng;
            }
        }

        private static bool RollUnitProb(double prob)
        {
            if (prob <= 0.0) return false;
            if (prob >= 1.0) return true;
            return Rng.NextDouble() < prob;
        }

        internal static bool Armed { get { return _armed; } }

        internal static void ResetState()
        {
            _disassembled = 0;
            _itemsIn = 0;
            _itemsOut = 0;
            _blocked = 0;
            _pruned = 0;
            _logged = 0;
            _tickCounter = 0;
            RecipeCache.Clear();
            _rng = null;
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
                    P5Common.WarnOnce("recycler.apply", "null harmony");
                    return;
                }

                MethodInfo target = ResolveTarget();
                if (target == null)
                {
                    _reason = "SpraycoaterComponent.InternalUpdate not found";
                    P5Common.WarnOnce("recycler.apply", _reason);
                    return;
                }

                bool instanceIsValueType = typeof(SpraycoaterComponent).IsValueType;
                string postfixName = instanceIsValueType ? "InternalUpdatePostfixValue" : "InternalUpdatePostfixRef";
                MethodInfo postfix = typeof(P7_Recycler).GetMethod(postfixName,
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (postfix == null)
                {
                    _reason = postfixName + " not found";
                    return;
                }

                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                _target = target;
                _armed = true;
                _reason = "patched " + target.DeclaringType.Name + "." + target.Name;
                P5Common.Info(Tag + " " + Describe());
            }
            catch (Exception ex)
            {
                _armed = false;
                _reason = ex.GetType().Name + ": " + ex.Message;
                P5Common.WarnOnce("recycler.apply", ex.ToString());
            }
        }

        private static MethodInfo ResolveTarget()
        {
            try
            {
                MethodInfo[] methods = typeof(SpraycoaterComponent).GetMethods(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo candidate = methods[i];
                    if (candidate.Name != "InternalUpdate") continue;
                    ParameterInfo[] args = candidate.GetParameters();
                    if (args.Length == 3 && args[0].ParameterType == typeof(CargoTraffic))
                    {
                        return candidate;
                    }
                }
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.resolve", ex.ToString());
            }
            return null;
        }

        private static void InternalUpdatePostfixValue(ref SpraycoaterComponent __instance, CargoTraffic __0)
        {
            try
            {
                After(ref __instance, __0);
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.tick", ex.ToString());
            }
        }

        private static void InternalUpdatePostfixRef(SpraycoaterComponent __instance, CargoTraffic __0)
        {
            SpraycoaterComponent copy = __instance;
            try
            {
                After(ref copy, __0);
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.tick", ex.ToString());
            }
            __instance = copy;
        }

        private static void After(ref SpraycoaterComponent comp, CargoTraffic traffic)
        {
            if (!_armed || !RecyclerEnabledValue || traffic == null)
            {
                return;
            }
            if (comp.id <= 0 || comp.entityId <= 0)
            {
                return;
            }
            int planetId = ResolvePlanetId(traffic);
            if (planetId < 0)
            {
                return;
            }

            Prune(traffic, planetId);
            Refresh(traffic, ref comp);

            if (comp.cargoBeltId <= 0 || traffic.beltPool == null || comp.cargoBeltId >= traffic.beltPool.Length)
            {
                return;
            }

            if (!IsPowered(traffic, comp.pcId))
            {
                return;
            }

            int compId = comp.entityId;

            // Step A: flush any pending disassembled ingredients onto cargoBeltId.
            if (QualityData.HasRecyclerOutput(planetId, compId))
            {
                TryFlushOutput(planetId, compId, traffic, comp.cargoBeltId);
                if (QualityData.HasRecyclerOutput(planetId, compId))
                {
                    _blocked++;
                    return;
                }
            }

            // Step B: consume next craftable non-catalyst item from incBeltId.
            if (comp.incBeltId <= 0 || comp.incBeltId >= traffic.beltPool.Length)
            {
                return;
            }
            BeltComponent inBelt = traffic.beltPool[comp.incBeltId];
            if (inBelt.id != comp.incBeltId)
            {
                return;
            }

            CargoPath inPath = null;
            try
            {
                inPath = traffic.GetCargoPath(inBelt.segPathId);
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.inpath", ex.ToString());
            }
            if (inPath == null || inPath.buffer == null)
            {
                return;
            }

            int inputIndex = inBelt.segIndex + inBelt.segPivotOffset - BeltReadOffset;
            if (inputIndex < 0)
            {
                inputIndex = 0;
            }

            Cargo cargo = default(Cargo);
            int cargoId;
            int offset;
            bool hasCargo = false;
            try
            {
                if (inputIndex < inPath.buffer.Length)
                {
                    hasCargo = inPath.GetCargoAtIndex(inputIndex, out cargo, out cargoId, out offset);
                }
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.read", ex.ToString());
            }
            if (!hasCargo || cargo.item <= 0 || cargo.stack <= 0)
            {
                return;
            }
            if (IsCatalyst(cargo.item) || IsRawResource(cargo.item))
            {
                return;
            }

            RecipeProto recipe;
            if (!TryGetDisassembleRecipe(cargo.item, out recipe) || recipe == null)
            {
                return;
            }

            byte pickedStack;
            byte pickedInc;
            int picked;
            try
            {
                lock (inPath.buffer)
                {
                    Cargo confirm;
                    int confirmId;
                    int confirmOffset;
                    if (!inPath.GetCargoAtIndex(inputIndex, out confirm, out confirmId, out confirmOffset)
                        || confirm.item != cargo.item || confirm.stack != cargo.stack
                        || confirm.inc != cargo.inc)
                    {
                        return;
                    }
                    picked = inPath.TryPickItem(inputIndex, ScanWindow, cargo.item, out pickedStack, out pickedInc);
                }
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.pick", ex.ToString());
                return;
            }

            if (picked <= 0 || pickedStack <= 0)
            {
                return;
            }

            // Exact same per-item quality, NO +1.
            byte perItemQ = (byte)QualityMath.PerItemPoints(pickedInc, pickedStack);
            int resultCount = recipe.ResultCounts[0];
            int totalQueued = 0;
            for (int i = 0; i < recipe.Items.Length; i++)
            {
                int ingItem = recipe.Items[i];
                int ingCount = recipe.ItemCounts[i];
                if (ingItem <= 0 || ingCount <= 0)
                {
                    continue;
                }
                int yield = QualityRecyclerMath.RollDisassembleCount(ingCount, resultCount, pickedStack, RollUnitProb);
                if (yield > 0)
                {
                    QualityData.EnqueueRecyclerOutput(planetId, compId, ingItem, yield, perItemQ);
                    totalQueued += yield;
                }
            }

            _disassembled++;
            _itemsIn += pickedStack;
            _itemsOut += totalQueued;
            try
            {
                QualityData.GetOrCreate(planetId);
            }
            catch (Exception)
            {
            }

            // Emit the first returned stack immediately when the output belt has room.
            if (totalQueued > 0)
            {
                TryFlushOutput(planetId, compId, traffic, comp.cargoBeltId);
            }

            if (QualityConfig.DevMode)
            {
                P5Common.Debug(ref _logged, Tag + " disassembled eid=" + compId + " item=" + cargo.item
                    + "x" + pickedStack + " q=" + perItemQ + " -> queued=" + totalQueued);
            }
        }

        private static bool TryFlushOutput(int planetId, int compId, CargoTraffic traffic, int cargoBeltId)
        {
            RecyclerOutputItem entry;
            if (!QualityData.PeekRecyclerOutput(planetId, compId, out entry))
            {
                return false;
            }
            if (entry.ItemId <= 0 || entry.Count <= 0)
            {
                QualityData.ConsumeRecyclerOutput(planetId, compId, entry.Count > 0 ? entry.Count : 1);
                return false;
            }
            if (traffic.beltPool == null || cargoBeltId <= 0 || cargoBeltId >= traffic.beltPool.Length)
            {
                return false;
            }
            BeltComponent outBelt = traffic.beltPool[cargoBeltId];
            if (outBelt.id != cargoBeltId)
            {
                return false;
            }
            CargoPath outPath = null;
            try
            {
                outPath = traffic.GetCargoPath(outBelt.segPathId);
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.outpath", ex.ToString());
            }
            if (outPath == null || outPath.buffer == null)
            {
                return false;
            }

            int stack = entry.Count > 4 ? 4 : entry.Count;
            byte outInc = (byte)QualityMath.ClampByte(stack * entry.Quality);
            int outIdx = outBelt.segIndex + outBelt.segPivotOffset;
            bool inserted = false;
            try
            {
                if (outIdx >= 4)
                {
                    inserted = outPath.TryInsertItem(outIdx, entry.ItemId, (byte)stack, outInc);
                }
                if (!inserted && (outIdx < 4 || outBelt.segIndex <= 1))
                {
                    inserted = outPath.TryInsertItemAtHeadAndFillBlank(entry.ItemId, (byte)stack, outInc);
                }
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.insert", ex.ToString());
            }

            if (inserted)
            {
                QualityData.ConsumeRecyclerOutput(planetId, compId, stack);
                return true;
            }
            return false;
        }

        private static bool IsPowered(CargoTraffic traffic, int pcId)
        {
            try
            {
                PlanetFactory factory = traffic.factory;
                if (factory == null || factory.powerSystem == null || factory.powerSystem.consumerPool == null
                    || factory.powerSystem.netPool == null)
                {
                    return false;
                }
                PowerConsumerComponent[] consumers = factory.powerSystem.consumerPool;
                if (pcId <= 0 || pcId >= consumers.Length)
                {
                    return false;
                }
                int netId = consumers[pcId].networkId;
                PowerNetwork[] nets = factory.powerSystem.netPool;
                if (netId <= 0 || netId >= nets.Length || nets[netId] == null)
                {
                    return false;
                }
                return (float)nets[netId].consumerRatio > 0.1f;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryGetDisassembleRecipe(int itemId, out RecipeProto recipe)
        {
            if (RecipeCache.TryGetValue(itemId, out recipe))
            {
                return recipe != null;
            }

            recipe = null;
            try
            {
                if (LDB.items != null)
                {
                    ItemProto proto = LDB.items.Select(itemId);
                    if (proto != null)
                    {
                        if (IsValidRecipe(itemId, proto.maincraft))
                        {
                            recipe = proto.maincraft;
                        }
                        else if (proto.recipes != null)
                        {
                            for (int i = 0; i < proto.recipes.Count; i++)
                            {
                                RecipeProto candidate = proto.recipes[i];
                                if (IsValidRecipe(itemId, candidate))
                                {
                                    recipe = candidate;
                                    break;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                recipe = null;
            }

            RecipeCache[itemId] = recipe;
            return recipe != null;
        }

        private static bool IsValidRecipe(int itemId, RecipeProto recipe)
        {
            if (recipe == null)
            {
                return false;
            }
            return QualityRecyclerMath.IsValidDisassembleRecipe(itemId,
                recipe.Items, recipe.ItemCounts, recipe.Results, recipe.ResultCounts,
                recipe.Type == ERecipeType.Fractionate);
        }

        private static int ResolvePlanetId(CargoTraffic traffic)
        {
            try
            {
                if (traffic.factory != null && traffic.factory.planetId >= 0)
                {
                    return traffic.factory.planetId;
                }
            }
            catch (Exception)
            {
            }
            bool viaEnv;
            return P5Common.ResolvePlanetId(out viaEnv);
        }

        private static void Refresh(CargoTraffic traffic, ref SpraycoaterComponent comp)
        {
            try
            {
                SpraycoaterComponent[] pool = traffic.spraycoaterPool;
                int id = comp.id;
                if (pool != null && id > 0 && id < pool.Length && pool[id].id == id)
                {
                    comp = pool[id];
                }
            }
            catch (Exception)
            {
            }
        }

        private static bool IsCatalyst(int itemId)
        {
            for (int i = 0; i < CatalystItems.Length; i++)
            {
                if (CatalystItems[i] == itemId)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsRawResource(int itemId)
        {
            try
            {
                if (itemId <= 0 || LDB.items == null)
                {
                    return false;
                }
                ItemProto proto = LDB.items.Select(itemId);
                return proto != null && proto.Type == EItemType.Resource;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void Prune(CargoTraffic traffic, int planetId)
        {
            int tick = Interlocked.Increment(ref _tickCounter);
            if (tick % PruneEvery != 0)
            {
                return;
            }
            try
            {
                List<int> ids = QualityData.RecyclerEntityIds(planetId);
                for (int i = 0; i < ids.Count; i++)
                {
                    int entityId = ids[i];
                    if (entityId <= 0 || !EntityExists(traffic, entityId))
                    {
                        QualityData.ClearRecyclerState(planetId, entityId);
                        _pruned++;
                    }
                }
            }
            catch (Exception ex)
            {
                P5Common.WarnOnce("recycler.prune", ex.ToString());
            }
        }

        private static bool EntityExists(CargoTraffic traffic, int entityId)
        {
            try
            {
                if (traffic.factory == null || traffic.factory.entityPool == null)
                {
                    return true;
                }
                if (entityId <= 0 || entityId >= traffic.factory.entityPool.Length)
                {
                    return false;
                }
                return traffic.factory.entityPool[entityId].id == entityId;
            }
            catch (Exception)
            {
                return true;
            }
        }

        internal static string SelfCheck()
        {
            var missing = new List<string>();
            try
            {
                if (ResolveTarget() == null) missing.Add("InternalUpdate");
                if (!HasMethod(typeof(CargoPath), "TryPickItem")) missing.Add("TryPickItem");
                if (!HasMethod(typeof(CargoPath), "TryInsertItem")) missing.Add("TryInsertItem");
                if (!HasMethod(typeof(CargoPath), "TryInsertItemAtHeadAndFillBlank")) missing.Add("TryInsertItemAtHeadAndFillBlank");
                if (!HasMethod(typeof(CargoPath), "GetCargoAtIndex")) missing.Add("GetCargoAtIndex");
                if (!HasMethod(typeof(CargoTraffic), "GetCargoPath")) missing.Add("GetCargoPath");
                if (AccessTools.Field(typeof(CargoTraffic), "spraycoaterPool") == null) missing.Add("spraycoaterPool");
            }
            catch (Exception ex)
            {
                return "error " + ex.GetType().Name;
            }
            return missing.Count == 0 ? "ok" : "missing:" + string.Join(",", missing.ToArray());
        }

        private static bool HasMethod(Type type, string name)
        {
            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == name) return true;
            }
            return false;
        }

        internal static string Describe()
        {
            int planets;
            int entries;
            int carried;
            QualityData.RecyclerStats(out planets, out entries, out carried);
            return "recycler armed=" + _armed + " reason=" + _reason
                + " mode=disassemble-25% selfCheck=" + SelfCheck()
                + " disassembled=" + _disassembled + " in=" + _itemsIn + " out=" + _itemsOut
                + " blocked=" + _blocked + " pruned=" + _pruned
                + " accounts=" + entries + "@" + planets;
        }
    }
}
