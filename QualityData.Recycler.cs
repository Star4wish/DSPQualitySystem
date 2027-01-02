using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DSPQualitySystem
{
    /// <summary>
    /// v0.19.0 (task-2 B, design A): pure decision math for the quality recycler.
    /// <para>
    /// The recycler is a vanilla spray coater driven in reverse: scrap cargo is fed through the
    /// <b>spray-catalyst input port</b> (the same belt the vanilla body sucks 1141/1142/1143 from),
    /// the items carrying quality points are destroyed, and their points are converted into spray
    /// uses inside the tank: every <see cref="PointsPerSpray"/> points add one spray use to
    /// <c>incCount</c>. The coater keeps spraying the normal item belt below it, so the two roles
    /// never fight over the same belt and nothing is ever put back on a belt.
    /// </para>
    /// <para>
    /// Everything in this file is game-free on purpose: the offline test harness links it directly
    /// (see tests\OfflineTests\Checks.P7Recycler.cs) while Patches\P7_Recycler.cs only owns the
    /// belt/inventory plumbing.
    /// </para>
    /// </summary>
    public static class QualityRecyclerMath
    {
        /// <summary>Quality points needed for one spray use. 4 keeps the 1:4 ratio of the old
        /// "4 points = one Mk.III" rule: a sprayed item carries at most 10 points, so a fully
        /// painted item refunds two and a half sprays.</summary>
        public const int PointsPerSpray = 4;

        /// <summary>Minimum per-item points a cargo must carry before the recycler destroys it.
        /// 1 means "any cargo that actually carries points can be recycled": a single Mk.I point
        /// is enough. There is no tier-up arbitrage to guard against because the exchange is
        /// lossy in every direction (4 points buy 1 spray use, and one spray use is worth at most
        /// 3 points), so the threshold only exists to keep unsprayed cargo flowing untouched.
        /// Raise it (to 3 for "Mk.III painted items only") if a stricter gate is ever wanted.</summary>
        public const int DefaultMinPerItem = 1;

        /// <summary>The vanilla tank holds 600 spray uses; only used when the component reports an
        /// impossible capacity.</summary>
        public const int DefaultCapacity = 600;

        /// <summary>Scheme 2 disassembly return rate (25% of main recipe ingredients).</summary>
        public const double DisassembleReturnRate = 0.25;

        /// <summary>Max distinct queued entries per recycler before backpressure clamps.</summary>
        public const int MaxPendingOutputs = 64;

        /// <summary>
        /// True when a recipe can be safely reversed by the disassembly recycler:
        /// non-fractionate, single-result matching targetItemId, at least one positive ingredient,
        /// and no self-referencing ingredient loop.
        /// </summary>
        public static bool IsValidDisassembleRecipe(int targetItemId, int[] items, int[] itemCounts,
            int[] results, int[] resultCounts, bool isFractionate)
        {
            if (targetItemId <= 0 || isFractionate
                || items == null || itemCounts == null || results == null || resultCounts == null
                || items.Length == 0 || items.Length != itemCounts.Length
                || results.Length != 1 || resultCounts.Length != 1
                || results[0] != targetItemId || resultCounts[0] <= 0)
            {
                return false;
            }

            bool hasIngredient = false;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] == targetItemId)
                {
                    return false;
                }
                if (items[i] > 0 && itemCounts[i] > 0)
                {
                    hasIngredient = true;
                }
            }
            return hasIngredient;
        }

        /// <summary>
        /// Compute ingredient yield for disassembling <paramref name="recycledCount"/> items at 25%.
        /// Fractional remainder is resolved stochastically via <paramref name="rollProb"/>.
        /// </summary>
        public static int RollDisassembleCount(int ingredientCount, int resultCount, int recycledCount,
            Func<double, bool> rollProb)
        {
            if (ingredientCount <= 0 || resultCount <= 0 || recycledCount <= 0)
            {
                return 0;
            }
            double expected = DisassembleReturnRate * recycledCount * ingredientCount / resultCount;
            int whole = (int)Math.Floor(expected);
            double frac = expected - whole;
            if (frac > 1e-9 && rollProb != null && rollProb(frac))
            {
                whole++;
            }
            return whole;
        }

        /// <summary>Points carried by one belt cargo (negative values are treated as no points).</summary>
        public static int PointsFromCargoInc(int cargoInc)
        {
            return cargoInc > 0 ? cargoInc : 0;
        }

        /// <summary>Split <paramref name="points"/> into whole spray uses plus the carried remainder.</summary>
        public static int SpraysFromPoints(int points, out int remainder)
        {
            if (points <= 0)
            {
                remainder = 0;
                return 0;
            }

            remainder = points % PointsPerSpray;
            return points / PointsPerSpray;
        }

        /// <summary>Add freshly harvested points to an account; both sides are treated as 0 when
        /// non-positive so corrupt values can never create negative points.</summary>
        public static int MergePoints(int accountPoints, int harvestedPoints)
        {
            int account = accountPoints > 0 ? accountPoints : 0;
            int fresh = harvestedPoints > 0 ? harvestedPoints : 0;
            int total = account + fresh;
            // Guard against int overflow on a corrupt save (16 bits of points are plenty).
            return total < 0 || total > 1 << 20 ? (1 << 20) : total;
        }

        /// <summary>True when a cargo of <paramref name="stack"/> items carrying
        /// <paramref name="totalInc"/> points (the vanilla cargo-wide total) should be destroyed.
        /// The threshold is per item, matching every other quality threshold in the mod.</summary>
        public static bool ShouldHarvest(int totalInc, int stack, int minPerItem)
        {
            if (totalInc <= 0 || stack <= 0)
            {
                return false;
            }

            int min = minPerItem < 0 ? 0 : minPerItem;
            return QualityMath.PerItemPoints(totalInc, stack) >= min;
        }

        /// <summary>Free spray uses in the tank. extaIncCount can go temporarily negative in the
        /// vanilla body, so it is clamped to 0 before it can inflate the room.</summary>
        public static int FreeRoom(int capacity, int incCount, int extraIncCount)
        {
            int cap = capacity > 0 ? capacity : DefaultCapacity;
            int used = (incCount > 0 ? incCount : 0) + (extraIncCount > 0 ? extraIncCount : 0);
            int room = cap - used;
            return room > 0 ? room : 0;
        }

        /// <summary>How many of <paramref name="points"/> can be spent right now: at most
        /// <paramref name="freeRoom"/> sprays, at least 0.</summary>
        public static int SpraysThatFit(int points, int freeRoom)
        {
            int remainder;
            int sprays = SpraysFromPoints(points, out remainder);
            int room = freeRoom > 0 ? freeRoom : 0;
            return sprays < room ? sprays : room;
        }
    }

    /// <summary>Per-recycler persisted bookkeeping: quality points harvested but not yet converted
    /// into a spray use (normally 0..3, larger only while the tank is full).</summary>
    public struct RecyclerState
    {
        public int Points;
    }

    /// <summary>One pending ingredient stack waiting to exit the disassembly recycler's output belt.</summary>
    public struct RecyclerOutputItem
    {
        public int ItemId;
        public int Count;
        public byte Quality;
    }

    public static partial class QualityData
    {
        private static readonly Dictionary<int, Dictionary<int, RecyclerState>> RecyclersByPlanet =
            new Dictionary<int, Dictionary<int, RecyclerState>>();

        private static readonly Dictionary<int, Dictionary<int, List<RecyclerOutputItem>>> RecyclerQueuesByPlanet =
            new Dictionary<int, Dictionary<int, List<RecyclerOutputItem>>>();

        /// <summary>
        /// v0.20.1: spray-coater ticks run on parallel worker threads, so the nested dictionaries
        /// above must never be read/mutated concurrently (the same class of bug as the v0.20.0
        /// QualityData planet cache). Accounts are tiny and touched once per collected stack, so one
        /// short global lock is cheaper than a concurrent structure and keeps read-modify-write atomic.
        /// </summary>
        private static readonly object RecyclerSync = new object();

        private static Dictionary<int, RecyclerState> GetOrCreateRecyclerMap(int planetId)
        {
            Dictionary<int, RecyclerState> map;
            if (!RecyclersByPlanet.TryGetValue(planetId, out map) || map == null)
            {
                map = new Dictionary<int, RecyclerState>();
                RecyclersByPlanet[planetId] = map;
            }

            return map;
        }

        /// <summary>Credit <paramref name="points"/> harvested from one cargo. Returns the account
        /// total after the merge (the caller spends it on spray uses and writes back the rest).</summary>
        public static int AddRecyclerPoints(int planetId, int entityId, int points)
        {
            if (planetId < 0 || entityId <= 0 || points <= 0)
            {
                return 0;
            }

            lock (RecyclerSync)
            {
                Dictionary<int, RecyclerState> map = GetOrCreateRecyclerMap(planetId);
                RecyclerState state;
                map.TryGetValue(entityId, out state);
                state.Points = QualityRecyclerMath.MergePoints(state.Points, points);
                map[entityId] = state;
                return state.Points;
            }
        }

        /// <summary>Spend <paramref name="take"/> carried points on a spray use. Returns how many
        /// were actually spent (never more than the account holds).</summary>
        public static int TakeRecyclerPoints(int planetId, int entityId, int take)
        {
            if (planetId < 0 || entityId <= 0 || take <= 0)
            {
                return 0;
            }

            lock (RecyclerSync)
            {
                Dictionary<int, RecyclerState> map;
                if (!RecyclersByPlanet.TryGetValue(planetId, out map) || map == null)
                {
                    return 0;
                }

                RecyclerState state;
                if (!map.TryGetValue(entityId, out state))
                {
                    return 0;
                }

                int spent = take < state.Points ? take : state.Points;
                if (spent <= 0)
                {
                    return 0;
                }

                state.Points -= spent;
                if (state.Points <= 0)
                {
                    map.Remove(entityId);
                    if (map.Count == 0)
                    {
                        RecyclersByPlanet.Remove(planetId);
                    }
                }
                else
                {
                    map[entityId] = state;
                }

                return spent;
            }
        }

        /// <summary>Write the account back verbatim (used when points could not be spent yet).</summary>
        public static void SetRecyclerPoints(int planetId, int entityId, int points)
        {
            if (planetId < 0 || entityId <= 0)
            {
                return;
            }

            if (points <= 0)
            {
                ClearRecyclerState(planetId, entityId);
                return;
            }

            lock (RecyclerSync)
            {
                Dictionary<int, RecyclerState> map = GetOrCreateRecyclerMap(planetId);
                RecyclerState state;
                map.TryGetValue(entityId, out state);
                state.Points = points;
                map[entityId] = state;
            }
        }

        public static RecyclerState GetRecyclerState(int planetId, int entityId)
        {
            lock (RecyclerSync)
            {
                Dictionary<int, RecyclerState> map;
                if (!RecyclersByPlanet.TryGetValue(planetId, out map) || map == null)
                {
                    return default(RecyclerState);
                }

                RecyclerState state;
                return map.TryGetValue(entityId, out state) ? state : default(RecyclerState);
            }
        }

        public static void EnqueueRecyclerOutput(int planetId, int entityId, int itemId, int count, byte quality)
        {
            if (planetId < 0 || entityId <= 0 || itemId <= 0 || count <= 0)
            {
                return;
            }
            byte q = (byte)QualityMath.ClampLevel(quality, QualityMath.IncPerItemMax);
            lock (RecyclerSync)
            {
                Dictionary<int, List<RecyclerOutputItem>> map;
                if (!RecyclerQueuesByPlanet.TryGetValue(planetId, out map) || map == null)
                {
                    map = new Dictionary<int, List<RecyclerOutputItem>>();
                    RecyclerQueuesByPlanet[planetId] = map;
                }
                List<RecyclerOutputItem> queue;
                if (!map.TryGetValue(entityId, out queue) || queue == null)
                {
                    queue = new List<RecyclerOutputItem>();
                    map[entityId] = queue;
                }
                if (queue.Count > 0)
                {
                    int lastIdx = queue.Count - 1;
                    RecyclerOutputItem last = queue[lastIdx];
                    if (last.ItemId == itemId && last.Quality == q)
                    {
                        long merged = (long)last.Count + count;
                        last.Count = merged > int.MaxValue ? int.MaxValue : (int)merged;
                        queue[lastIdx] = last;
                        return;
                    }
                }
                if (queue.Count >= QualityRecyclerMath.MaxPendingOutputs)
                {
                    return;
                }
                queue.Add(new RecyclerOutputItem { ItemId = itemId, Count = count, Quality = q });
            }
        }

        public static bool HasRecyclerOutput(int planetId, int entityId)
        {
            if (planetId < 0 || entityId <= 0)
            {
                return false;
            }
            lock (RecyclerSync)
            {
                Dictionary<int, List<RecyclerOutputItem>> map;
                List<RecyclerOutputItem> queue;
                return RecyclerQueuesByPlanet.TryGetValue(planetId, out map)
                    && map != null
                    && map.TryGetValue(entityId, out queue)
                    && queue != null
                    && queue.Count > 0;
            }
        }

        public static bool PeekRecyclerOutput(int planetId, int entityId, out RecyclerOutputItem entry)
        {
            entry = default(RecyclerOutputItem);
            if (planetId < 0 || entityId <= 0)
            {
                return false;
            }
            lock (RecyclerSync)
            {
                Dictionary<int, List<RecyclerOutputItem>> map;
                List<RecyclerOutputItem> queue;
                if (!RecyclerQueuesByPlanet.TryGetValue(planetId, out map) || map == null
                    || !map.TryGetValue(entityId, out queue) || queue == null || queue.Count == 0)
                {
                    return false;
                }
                entry = queue[0];
                return true;
            }
        }

        public static void ConsumeRecyclerOutput(int planetId, int entityId, int count)
        {
            if (planetId < 0 || entityId <= 0 || count <= 0)
            {
                return;
            }
            lock (RecyclerSync)
            {
                Dictionary<int, List<RecyclerOutputItem>> map;
                List<RecyclerOutputItem> queue;
                if (!RecyclerQueuesByPlanet.TryGetValue(planetId, out map) || map == null
                    || !map.TryGetValue(entityId, out queue) || queue == null || queue.Count == 0)
                {
                    return;
                }
                RecyclerOutputItem head = queue[0];
                head.Count -= count;
                if (head.Count <= 0)
                {
                    queue.RemoveAt(0);
                    if (queue.Count == 0)
                    {
                        map.Remove(entityId);
                        if (map.Count == 0)
                        {
                            RecyclerQueuesByPlanet.Remove(planetId);
                        }
                    }
                }
                else
                {
                    queue[0] = head;
                }
            }
        }

        /// <summary>Forget everything about one recycler (demolished / no longer a recycler).</summary>
        public static void ClearRecyclerState(int planetId, int entityId)
        {
            lock (RecyclerSync)
            {
                Dictionary<int, RecyclerState> map;
                if (RecyclersByPlanet.TryGetValue(planetId, out map) && map != null)
                {
                    map.Remove(entityId);
                    if (map.Count == 0)
                    {
                        RecyclersByPlanet.Remove(planetId);
                    }
                }
                Dictionary<int, List<RecyclerOutputItem>> qmap;
                if (RecyclerQueuesByPlanet.TryGetValue(planetId, out qmap) && qmap != null)
                {
                    qmap.Remove(entityId);
                    if (qmap.Count == 0)
                    {
                        RecyclerQueuesByPlanet.Remove(planetId);
                    }
                }
            }
        }

        /// <summary>Lazy entity-existence probe helper for the tick path.</summary>
        public static bool HasRecyclerState(int planetId, int entityId)
        {
            lock (RecyclerSync)
            {
                Dictionary<int, RecyclerState> map;
                if (RecyclersByPlanet.TryGetValue(planetId, out map) && map != null && map.ContainsKey(entityId))
                {
                    return true;
                }
                Dictionary<int, List<RecyclerOutputItem>> qmap;
                List<RecyclerOutputItem> queue;
                return RecyclerQueuesByPlanet.TryGetValue(planetId, out qmap) && qmap != null
                    && qmap.TryGetValue(entityId, out queue) && queue != null && queue.Count > 0;
            }
        }

        /// <summary>Snapshot of the entity ids that still carry state on one planet.</summary>
        public static List<int> RecyclerEntityIds(int planetId)
        {
            lock (RecyclerSync)
            {
                var set = new HashSet<int>();
                Dictionary<int, RecyclerState> map;
                if (RecyclersByPlanet.TryGetValue(planetId, out map) && map != null)
                {
                    foreach (int id in map.Keys) set.Add(id);
                }
                Dictionary<int, List<RecyclerOutputItem>> qmap;
                if (RecyclerQueuesByPlanet.TryGetValue(planetId, out qmap) && qmap != null)
                {
                    foreach (int id in qmap.Keys) set.Add(id);
                }
                return new List<int>(set);
            }
        }

        /// <summary>Planet ids that carry recycler state. Used by the save writer when it has to
        /// enumerate planets that own no PlanetQuality entry yet (recycler on a fresh planet).</summary>
        public static List<int> PlanetIdsWithRecyclers()
        {
            lock (RecyclerSync)
            {
                var set = new HashSet<int>(RecyclersByPlanet.Keys);
                foreach (int pid in RecyclerQueuesByPlanet.Keys) set.Add(pid);
                return new List<int>(set);
            }
        }

        public static void ClearRecyclerPlanet(int planetId)
        {
            lock (RecyclerSync)
            {
                RecyclersByPlanet.Remove(planetId);
                RecyclerQueuesByPlanet.Remove(planetId);
            }
        }

        public static void ClearAllRecyclers()
        {
            lock (RecyclerSync)
            {
                RecyclersByPlanet.Clear();
                RecyclerQueuesByPlanet.Clear();
            }
        }

        /// <summary>Totals for the startup / describe logs.</summary>
        public static void RecyclerStats(out int planetCount, out int entryCount, out int carriedPoints)
        {
            lock (RecyclerSync)
            {
                var planets = new HashSet<int>(RecyclersByPlanet.Keys);
                foreach (int pid in RecyclerQueuesByPlanet.Keys) planets.Add(pid);
                planetCount = planets.Count;
                entryCount = 0;
                carriedPoints = 0;
                var seen = new HashSet<long>();
                foreach (KeyValuePair<int, Dictionary<int, RecyclerState>> planet in RecyclersByPlanet)
                {
                    if (planet.Value == null)
                    {
                        continue;
                    }
                    foreach (KeyValuePair<int, RecyclerState> entry in planet.Value)
                    {
                        long key = ((long)planet.Key << 32) | (uint)entry.Key;
                        if (seen.Add(key)) entryCount++;
                        if (entry.Value.Points > 0)
                        {
                            carriedPoints += entry.Value.Points;
                        }
                    }
                }
                foreach (KeyValuePair<int, Dictionary<int, List<RecyclerOutputItem>>> planet in RecyclerQueuesByPlanet)
                {
                    if (planet.Value == null) continue;
                    foreach (KeyValuePair<int, List<RecyclerOutputItem>> entry in planet.Value)
                    {
                        if (entry.Value == null || entry.Value.Count == 0) continue;
                        long key = ((long)planet.Key << 32) | (uint)entry.Key;
                        if (seen.Add(key)) entryCount++;
                    }
                }
            }
        }

        /// <summary>
        /// Append the recycler node of one planet, or nothing when the planet has no state.
        /// Format: <c>,"recyclers":[{"e":12,"p":3,"q":[{"i":1101,"c":2,"l":5}]}]</c>.
        /// Fields "p" and "q" are each omitted when empty/zero; obsolete "o" is never written.
        /// </summary>
        public static int AppendRecyclersJson(StringBuilder sb, int planetId)
        {
            lock (RecyclerSync)
            {
                if (sb == null)
                {
                    return 0;
                }
                Dictionary<int, RecyclerState> map;
                RecyclersByPlanet.TryGetValue(planetId, out map);
                Dictionary<int, List<RecyclerOutputItem>> qmap;
                RecyclerQueuesByPlanet.TryGetValue(planetId, out qmap);
                if ((map == null || map.Count == 0) && (qmap == null || qmap.Count == 0))
                {
                    return 0;
                }

                var idSet = new HashSet<int>();
                if (map != null)
                {
                    foreach (int id in map.Keys) idSet.Add(id);
                }
                if (qmap != null)
                {
                    foreach (int id in qmap.Keys) idSet.Add(id);
                }
                var ids = new List<int>(idSet);
                ids.Sort();

                int written = 0;
                sb.Append(",\"recyclers\":[");
                for (int i = 0; i < ids.Count; i++)
                {
                    int eid = ids[i];
                    RecyclerState state = default(RecyclerState);
                    bool hasPoints = map != null && map.TryGetValue(eid, out state) && state.Points > 0;
                    List<RecyclerOutputItem> queue = null;
                    bool hasQueue = qmap != null && qmap.TryGetValue(eid, out queue) && queue != null && queue.Count > 0;
                    if (!hasPoints && !hasQueue)
                    {
                        continue;
                    }

                    if (written > 0)
                    {
                        sb.Append(',');
                    }

                    sb.Append("{\"e\":").Append(eid.ToString(CultureInfo.InvariantCulture));
                    if (hasPoints)
                    {
                        sb.Append(",\"p\":").Append(state.Points.ToString(CultureInfo.InvariantCulture));
                    }
                    if (hasQueue)
                    {
                        sb.Append(",\"q\":[");
                        int qWritten = 0;
                        for (int j = 0; j < queue.Count; j++)
                        {
                            RecyclerOutputItem item = queue[j];
                            if (item.ItemId <= 0 || item.Count <= 0)
                            {
                                continue;
                            }
                            if (qWritten > 0)
                            {
                                sb.Append(',');
                            }
                            sb.Append("{\"i\":").Append(item.ItemId.ToString(CultureInfo.InvariantCulture))
                                .Append(",\"c\":").Append(item.Count.ToString(CultureInfo.InvariantCulture))
                                .Append(",\"l\":").Append(item.Quality.ToString(CultureInfo.InvariantCulture))
                                .Append('}');
                            qWritten++;
                        }
                        sb.Append(']');
                    }
                    sb.Append('}');
                    written++;
                }

                sb.Append(']');
                if (written == 0)
                {
                    int cut = sb.Length - ",\"recyclers\":[]".Length;
                    if (cut >= 0)
                    {
                        sb.Length = cut;
                    }
                }

                return written;
            }
        }

        /// <summary>
        /// Restore the recycler node of one planet from an already parsed save document. Always
        /// clears the planet first so a loaded save never mixes with leftovers from the previous one.
        /// Both legacy "p" points and disassembly "q" output queues are restored; obsolete "o" is ignored.
        /// </summary>
        public static int ApplyRecyclersJson(int planetId, Dictionary<string, object> planetNode)
        {
            if (planetId < 0)
            {
                return 0;
            }

            lock (RecyclerSync)
            {
                ClearRecyclerPlanet(planetId);
                if (planetNode == null)
                {
                    return 0;
                }

                object node;
                if (!planetNode.TryGetValue("recyclers", out node) || node == null)
                {
                    return 0;
                }

                var list = node as List<object>;
                if (list == null)
                {
                    return 0;
                }

                Dictionary<int, RecyclerState> map = null;
                Dictionary<int, List<RecyclerOutputItem>> qmap = null;
                int applied = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    var entry = list[i] as Dictionary<string, object>;
                    if (entry == null)
                    {
                        continue;
                    }

                    int entityId = ReadRecyclerInt(entry, "e");
                    if (entityId <= 0)
                    {
                        continue;
                    }

                    bool any = false;
                    int points = ReadRecyclerInt(entry, "p");
                    if (points > 0)
                    {
                        if (map == null)
                        {
                            map = GetOrCreateRecyclerMap(planetId);
                        }
                        map[entityId] = new RecyclerState { Points = points };
                        any = true;
                    }

                    object qObj;
                    if (entry.TryGetValue("q", out qObj) && qObj is List<object> qList && qList.Count > 0)
                    {
                        List<RecyclerOutputItem> queue = null;
                        for (int j = 0; j < qList.Count && (queue == null || queue.Count < QualityRecyclerMath.MaxPendingOutputs); j++)
                        {
                            var qEntry = qList[j] as Dictionary<string, object>;
                            if (qEntry == null)
                            {
                                continue;
                            }
                            int itemId = ReadRecyclerInt(qEntry, "i");
                            int count = ReadRecyclerInt(qEntry, "c");
                            int level = ReadRecyclerInt(qEntry, "l");
                            if (itemId <= 0 || count <= 0)
                            {
                                continue;
                            }
                            if (queue == null)
                            {
                                queue = new List<RecyclerOutputItem>();
                            }
                            queue.Add(new RecyclerOutputItem
                            {
                                ItemId = itemId,
                                Count = count,
                                Quality = (byte)QualityMath.ClampLevel(level, QualityMath.IncPerItemMax)
                            });
                        }
                        if (queue != null && queue.Count > 0)
                        {
                            if (qmap == null)
                            {
                                qmap = new Dictionary<int, List<RecyclerOutputItem>>();
                                RecyclerQueuesByPlanet[planetId] = qmap;
                            }
                            qmap[entityId] = queue;
                            any = true;
                        }
                    }

                    if (any)
                    {
                        applied++;
                    }
                }

                if (map != null && map.Count == 0)
                {
                    RecyclersByPlanet.Remove(planetId);
                }

                return applied;
            }
        }

        private static int ReadRecyclerInt(Dictionary<string, object> entry, string key)
        {
            object value;
            if (!entry.TryGetValue(key, out value) || value == null)
            {
                return 0;
            }

            if (value is int)
            {
                return (int)value;
            }

            if (value is long)
            {
                return (int)(long)value;
            }

            if (value is double)
            {
                return (int)(double)value;
            }

            string text = value as string;
            int parsed;
            if (text != null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }

            return 0;
        }
    }
}
