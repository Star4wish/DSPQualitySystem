using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace DSPQualitySystem
{
    /// <summary>
    /// Global registry of per-planet quality data. M0 keeps the data structures and the
    /// pool arithmetic; the patch sites that feed them arrive in M1/M2.
    ///
    /// v0.22.0 (Q-C2 / Q-C7 / Q-C8):
    ///   * EnsureCapacity is in QualityData.Structure.cs (game-free, offline-testable) and publishes
    ///     the capacity only after all arrays are built; the fast path reads a volatile capacity.
    ///   * Get/GetOrCreate read the generation BEFORE the dictionary lookup and cache that generation,
    ///     so a concurrent ClearAll/RemovePlanet can only cause a harmless cache miss.
    ///   * prebuildInc uses a per-planet composite key ((long)planetId << 32 | (uint)prebuildId) and
    ///     is persisted by QualitySave.
    ///   * ClearAll / RemovePlanet / ClearEntity also drop the matching recycler accounting.
    /// </summary>
    public static partial class QualityData
    {
        /// <summary>
        /// v0.12.1 hardening: sanity ceiling for an entity id handed in by a component. A real
        /// factory entity pool stays far below this, but a dummy/pooled component can carry a
        /// sentinel id (e.g. int.MaxValue); without this guard <c>entityId + 1</c> overflows,
        /// EnsureCapacity silently returns and the array write throws IndexOutOfRangeException
        /// into the assembler hot path (caught, but the tick loses its quality bookkeeping).
        /// </summary>
        public const int MaxEntityId = 1 << 20;

        public static readonly ConcurrentDictionary<int, PlanetQuality> planets =
            new ConcurrentDictionary<int, PlanetQuality>();

        /// <summary>
        /// v0.22.0 (Q-C7): pending building points keyed by the per-planet composite key
        /// ((long)planetId << 32 | (uint)prebuildId). prebuildId is per planet, so the old
        /// prebuildId-only dictionary cross-talked between planets. ConcurrentDictionary because
        /// the instant-build / construction patches can run on worker threads.
        /// </summary>
        public static readonly ConcurrentDictionary<long, byte> prebuildInc =
            new ConcurrentDictionary<long, byte>();

        // Hot path cache: patches resolve the planet once per factory tick thousands of times.
        //
        // v0.20.0 (issue 4): the cache used to be a single static (planetId, PlanetQuality) pair
        // written without any synchronisation. v0.22.0: generation reads/writes use
        // Thread.VolatileRead/Interlocked.Increment so the thread-local cache can never be paired
        // with a stale registry snapshot (Q-C2).
        private static int _generation;

        [System.ThreadStatic] private static int _cachedPlanetId;
        [System.ThreadStatic] private static int _cachedGeneration;
        [System.ThreadStatic] private static PlanetQuality _cached;

        private static void InvalidateCache()
        {
            Interlocked.Increment(ref _generation);
        }

        public static PlanetQuality Get(int planetId)
        {
            int generation = Volatile.Read(ref _generation);
            PlanetQuality cached = _cached;
            if (cached != null && _cachedPlanetId == planetId && _cachedGeneration == generation)
            {
                return cached;
            }

            PlanetQuality quality;
            planets.TryGetValue(planetId, out quality);
            _cachedPlanetId = planetId;
            _cachedGeneration = generation;
            _cached = quality;
            return quality;
        }

        public static PlanetQuality GetOrCreate(int planetId)
        {
            int generation = Volatile.Read(ref _generation);
            PlanetQuality cached = _cached;
            if (cached != null && _cachedPlanetId == planetId && _cachedGeneration == generation)
            {
                return cached;
            }

            PlanetQuality quality = planets.GetOrAdd(planetId, CreatePlanetQuality);
            _cachedPlanetId = planetId;
            _cachedGeneration = generation;
            _cached = quality;
            return quality;
        }

        private static PlanetQuality CreatePlanetQuality(int planetId)
        {
            return new PlanetQuality { planetId = planetId };
        }

        public static void EnsureCapacity(PlanetQuality quality, int capacity)
        {
            if (quality == null)
            {
                return;
            }
            quality.EnsureCapacity(capacity);
        }

        public static void RemovePlanet(int planetId)
        {
            PlanetQuality removed;
            planets.TryRemove(planetId, out removed);
            // v0.16.1 (C-2 / C-3): the filter side tables live next to the planet data.
            ClearFiltersForPlanet(planetId);
            // v0.22.0 (Q-C8): drop the recycler ledger of this planet too.
            ClearRecyclerPlanet(planetId);
            ClearSprayerTankPlanet(planetId);
            InvalidateCache();
        }

        public static void ClearAll()
        {
            planets.Clear();
            prebuildInc.Clear();
            ClearAllFilters();
            // v0.22.0 (Q-C8): recycler accounts are per-world state and must not survive a new game.
            ClearAllRecyclers();
            ClearAllSprayerTanks();
            InvalidateCache();
        }

        public static byte GetBuildingInc(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return 0;
            }
            byte[] values = quality.buildingInc;
            if (entityId >= values.Length)
            {
                return 0;
            }
            return values[entityId];
        }

        public static void SetBuildingInc(int planetId, int entityId, byte inc)
        {
            if (entityId < 0 || entityId > MaxEntityId)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            quality.EnsureCapacity(entityId + 1);
            quality.buildingInc[entityId] = inc > Cargo.kIncLevelMax ? (byte)Cargo.kIncLevelMax : inc;
            // v0.13.0 (C-1): let the storage-grid rule re-shape a container whose points changed.
            System.Action<int, int> observer = BuildingIncChanged;
            if (observer != null)
            {
                observer(planetId, entityId);
            }
        }

        public static short GetInputLevel(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return -1;
            }
            short[] values = quality.inputLevel;
            if (entityId >= values.Length)
            {
                return -1;
            }
            return values[entityId];
        }

        public static void SetInputLevel(int planetId, int entityId, short level)
        {
            if (entityId < 0 || entityId > MaxEntityId)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            quality.EnsureCapacity(entityId + 1);
            quality.inputLevel[entityId] = level;
        }

        /// <summary>Pool write: productCount items of quality inc contribute inc*productCount points.</summary>
        public static void AddPool(int planetId, int entityId, int incPoints, int productCount)
        {
            if (entityId < 0 || entityId > MaxEntityId || productCount <= 0)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            quality.EnsureCapacity(entityId + 1);
            lock (quality.SyncRoot)
            {
                if (entityId >= quality.poolInc.Length || entityId >= quality.poolCount.Length)
                {
                    return;
                }
                int newInc;
                int newCount;
                QualityMath.AddPool(quality.poolInc[entityId], quality.poolCount[entityId], incPoints,
                    productCount, out newInc, out newCount);
                quality.poolInc[entityId] = newInc;
                quality.poolCount[entityId] = newCount;
            }
        }

        /// <summary>Pool read: hand out the average quality of the pool and consume one product.</summary>
        public static int TakeOneProductInc(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return 0;
            }

            lock (quality.SyncRoot)
            {
                if (entityId >= quality.poolInc.Length || entityId >= quality.poolCount.Length)
                {
                    return 0;
                }
                int newInc;
                int newCount;
                int perItem = QualityMath.TakeOne(quality.poolInc[entityId], quality.poolCount[entityId],
                    Cargo.kIncLevelMax, out newInc, out newCount);
                quality.poolInc[entityId] = newInc;
                quality.poolCount[entityId] = newCount;
                return perItem;
            }
        }

        /// <summary>
        /// v0.22.0 (Q-C7): same as TakeOneProductInc but reports whether the pool actually held a
        /// product. The fractionator ship hook needs to know if a point/count was consumed even
        /// when the per-item points are 0 (a 0-point product must still be put back when the belt
        /// refuses the insert). Locking is shared with the pool writers.
        /// </summary>
        public static bool TryTakeOneProductInc(int planetId, int entityId, out int inc)
        {
            inc = 0;
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return false;
            }

            lock (quality.SyncRoot)
            {
                if (entityId >= quality.poolInc.Length || entityId >= quality.poolCount.Length)
                {
                    return false;
                }
                int newInc;
                int newCount;
                int perItem = QualityMath.TakeOne(quality.poolInc[entityId], quality.poolCount[entityId],
                    Cargo.kIncLevelMax, out newInc, out newCount);
                bool took = quality.poolCount[entityId] > 0;
                quality.poolInc[entityId] = newInc;
                quality.poolCount[entityId] = newCount;
                inc = perItem;
                return took;
            }
        }

        /// <summary>
        /// v0.20.0 (issues 2/3): hand out the pooled points for <paramref name="count"/> products in
        /// one call. Used when a whole produced stack leaves a machine outside the vanilla
        /// `PlanetFactory.PickFrom` path (OrbitalRing shared storage / elevator storage). The total
        /// points are `count * floor(poolInc/poolCount)` with the integer remainder kept in the pool,
        /// so points are conserved and each item stays within 0..Cargo.kIncLevelMax. Returns 0 when
        /// nothing is pooled or for degenerate input.
        /// </summary>
        public static int TakeProductInc(int planetId, int entityId, int count)
        {
            return TakeProductIncAbove(planetId, entityId, count, 0);
        }

        /// <summary>
        /// Same as <see cref="TakeProductInc"/> but keeps every product whose pooled per-item level
        /// is at or below <paramref name="minPerItem"/> in the pool. OrbitalRing smelters already add
        /// a flat 4 points per item on their own, so only the quality above that flat value is taken.
        /// </summary>
        public static int TakeProductIncAbove(int planetId, int entityId, int count, int minPerItem)
        {
            if (entityId < 0 || entityId > MaxEntityId || count <= 0)
            {
                return 0;
            }
            PlanetQuality quality = Get(planetId);
            if (quality == null)
            {
                return 0;
            }

            lock (quality.SyncRoot)
            {
                if (entityId >= quality.poolInc.Length || entityId >= quality.poolCount.Length)
                {
                    return 0;
                }
                int newInc;
                int newCount;
                int points = QualityMath.TakeStackAbove(quality.poolInc[entityId],
                    quality.poolCount[entityId], count, minPerItem, Cargo.kIncLevelMax,
                    out newInc, out newCount);
                quality.poolInc[entityId] = newInc;
                quality.poolCount[entityId] = newCount;
                return points;
            }
        }

        public static int GetPoolInc(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return 0;
            }
            lock (quality.SyncRoot)
            {
                if (entityId >= quality.poolInc.Length)
                {
                    return 0;
                }
                return quality.poolInc[entityId];
            }
        }

        public static int GetPoolCount(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return 0;
            }
            lock (quality.SyncRoot)
            {
                if (entityId >= quality.poolCount.Length)
                {
                    return 0;
                }
                return quality.poolCount[entityId];
            }
        }

        /// <summary>
        /// v0.22.0 (Q-H4): atomic (poolInc, poolCount) snapshot under one lock. The sorter filter
        /// used to call GetPoolInc and GetPoolCount separately, so a pool write between the two
        /// reads could mix two different generations of the pool.
        /// </summary>
        public static bool GetPoolSnapshot(int planetId, int entityId, out int poolInc, out int poolCount)
        {
            poolInc = 0;
            poolCount = 0;
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return false;
            }
            lock (quality.SyncRoot)
            {
                if (entityId >= quality.poolInc.Length || entityId >= quality.poolCount.Length)
                {
                    return false;
                }
                poolInc = quality.poolInc[entityId];
                poolCount = quality.poolCount[entityId];
                return true;
            }
        }

        /// <summary>
        /// v0.16.0: remember that one product item was just taken from this machine. The assembler
        /// postfix adds these back to the produced[] delta so production is counted even when picks
        /// and production happen between the same two ticks (the 增产 extra products are the case
        /// where that used to zero out the quality pool).
        ///
        /// v0.22.0 (Q-H1): lock-free hot path (Interlocked on the array element). The old
        /// lock(SyncRoot) round trip made every assembler tick serialise on one planet-wide lock.
        /// </summary>
        public static void NoteProductPicked(int planetId, int entityId)
        {
            if (entityId < 0 || entityId > MaxEntityId)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            if (entityId >= quality.Capacity)
            {
                quality.EnsureCapacity(entityId + 1);
            }
            int[] picks = quality.pickedSinceTick;
            if (entityId < picks.Length)
            {
                Interlocked.Increment(ref picks[entityId]);
            }
        }

        /// <summary>Reads and clears the pick counter for one machine (called once per tick).</summary>
        public static int ConsumeProductPicked(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return 0;
            }
            int[] picks = quality.pickedSinceTick;
            if (entityId >= picks.Length)
            {
                return 0;
            }
            return Interlocked.Exchange(ref picks[entityId], 0);
        }

        public static short GetPendingLevel(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return -1;
            }
            short[] values = quality.pendingLevel;
            if (entityId >= values.Length)
            {
                return -1;
            }
            return values[entityId];
        }

        public static void SetPendingLevel(int planetId, int entityId, short level)
        {
            if (entityId < 0 || entityId > MaxEntityId)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            quality.EnsureCapacity(entityId + 1);
            quality.pendingLevel[entityId] = level;
        }

        public static byte GetWasReplicating(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0 || entityId >= quality.Capacity)
            {
                return 0;
            }
            byte[] values = quality.wasReplicating;
            if (entityId >= values.Length)
            {
                return 0;
            }
            return values[entityId];
        }

        public static void SetWasReplicating(int planetId, int entityId, byte value)
        {
            if (entityId < 0 || entityId > MaxEntityId)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            quality.EnsureCapacity(entityId + 1);
            quality.wasReplicating[entityId] = value;
        }

        /// <summary>
        /// M2: remember the quality points of the hand item that paid for prebuildId. The value
        /// survives until PlanetFactory.AddEntityDataWithComponents turns the prebuild into an
        /// entity (or until the player cancels the prebuild).
        ///
        /// v0.22.0 (Q-C7): the key is ((long)planetId << 32) | (uint)prebuildId because prebuild
        /// ids are per planet.
        /// </summary>
        public static void SetPrebuildInc(int planetId, int prebuildId, int perItem)
        {
            if (prebuildId <= 0 || planetId < 0)
            {
                return;
            }
            long key = PrebuildKey(planetId, prebuildId);
            if (perItem <= 0)
            {
                prebuildInc.TryRemove(key, out _);
                return;
            }
            if (perItem > Cargo.kIncLevelMax)
            {
                perItem = Cargo.kIncLevelMax;
            }
            prebuildInc[key] = (byte)perItem;
        }

        /// <summary>M2: read and consume the pending points of prebuildId (0 when absent).</summary>
        public static int TakePrebuildInc(int planetId, int prebuildId)
        {
            if (prebuildId <= 0 || planetId < 0)
            {
                return 0;
            }
            byte inc;
            if (!prebuildInc.TryRemove(PrebuildKey(planetId, prebuildId), out inc))
            {
                return 0;
            }
            return inc;
        }

        /// <summary>v0.22.0 (Q-H6): non-consuming peek used while a new entity is being created.</summary>
        public static int GetPrebuildInc(int planetId, int prebuildId)
        {
            if (prebuildId <= 0 || planetId < 0)
            {
                return 0;
            }
            byte inc;
            return prebuildInc.TryGetValue(PrebuildKey(planetId, prebuildId), out inc) ? inc : 0;
        }

        /// <summary>M2: drop pending points when a prebuild is removed before it becomes an entity.</summary>
        public static void ClearPrebuild(int planetId, int prebuildId)
        {
            if (prebuildId > 0 && planetId >= 0)
            {
                prebuildInc.TryRemove(PrebuildKey(planetId, prebuildId), out _);
            }
        }

        /// <summary>M2: snapshot for the save writer (deterministic order).</summary>
        public static List<KeyValuePair<long, byte>> SnapshotPrebuildInc()
        {
            var list = new List<KeyValuePair<long, byte>>(prebuildInc);
            list.Sort(delegate(KeyValuePair<long, byte> a, KeyValuePair<long, byte> b)
            {
                return a.Key.CompareTo(b.Key);
            });
            return list;
        }

        /// <summary>M2: drop every pending prebuild (new game / load / save snapshot).</summary>
        public static void ClearAllPrebuilds()
        {
            prebuildInc.Clear();
        }

        /// <summary>
        /// v0.22.0 (Q-H5): a machine changed recipe. Drop the product pool plus the batch/quality
        /// bookkeeping but KEEP buildingInc (the building itself keeps its quality points).
        /// </summary>
        public static void ClearMachineQuality(int planetId, int entityId)
        {
            if (planetId < 0 || entityId <= 0 || entityId > MaxEntityId)
            {
                return;
            }
            ClearPool(planetId, entityId);
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId >= quality.Capacity)
            {
                return;
            }
            lock (quality.SyncRoot)
            {
                if (entityId < quality.inputLevel.Length)
                {
                    quality.inputLevel[entityId] = -1;
                }
                if (entityId < quality.pendingLevel.Length)
                {
                    quality.pendingLevel[entityId] = -1;
                }
                if (entityId < quality.wasReplicating.Length)
                {
                    quality.wasReplicating[entityId] = 0;
                }
                if (entityId < quality.pickedSinceTick.Length)
                {
                    quality.pickedSinceTick[entityId] = 0;
                }
            }
        }

        /// <summary>Save/load: grow the arrays of a planet to hold at least capacity entities.</summary>
        public static void EnsureCapacity(int planetId, int capacity)
        {
            if (capacity <= 0)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            quality.EnsureCapacity(capacity);
        }

        /// <summary>Save/load: restore an exact pool snapshot (spec section 4.2).</summary>
        public static void SetPool(int planetId, int entityId, int poolInc, int poolCount)
        {
            if (entityId < 0 || entityId > MaxEntityId)
            {
                return;
            }
            PlanetQuality quality = GetOrCreate(planetId);
            quality.EnsureCapacity(entityId + 1);
            quality.poolInc[entityId] = poolInc < 0 ? 0 : poolInc;
            quality.poolCount[entityId] = poolCount < 0 ? 0 : poolCount;
        }

        /// <summary>
        /// R-3 hook called from the MinerComponent.InternalUpdate transpiler: quality points
        /// written on one mined item (v0.9.0 multi-roll: 0..floor(buildingInc/2) points).
        /// Never throws into the miner hot path.
        /// </summary>
        public static int MinerOutputInc(PlanetFactory factory, int entityId)
        {
            try
            {
                if (!QualityConfig.Enabled.Value || factory == null || factory.planet == null)
                {
                    return 0;
                }
                int level = QualityRules.RollMinerQuality(factory.planet.id, entityId);
                Diag.Probes.RecordMinerCall(entityId, level);
                if (level > 0)
                {
                    Diag.Probes.RecordMinerHit(entityId, level);
                }
                return level;
            }
            catch (System.Exception e)
            {
                QualityEnv.WarnOnce("miner.roll", e);
                return 0;
            }
        }


        /// <summary>
        /// v0.16.0 (Bug 1 "big miner loses quality"): R-3 hook for the station-type vein collector
        /// (large mining machine, item 2316). Its owned miner keeps `insertTarget == 0` because
        /// `PlanetFactory.CreateEntityLogicComponents` only calls `SetMinerInsertTarget` when the
        /// connected entity is not a station (asm_full.cs:208341-208346), so the mined items never
        /// pass through `factory.InsertInto` and the P0_Miner transpiler never runs for them.
        /// `StationComponent.UpdateVeinCollection` drains `minerPool[minerId].productCount` into
        /// `station.storage[0]` instead (asm_full.cs:77689-77722). Return the per-item quality level
        /// for one such transfer; the caller multiplies it by the transferred count. Never throws
        /// into the station tick.
        /// </summary>
        public static int MinerCollectorIncLevel(PlanetFactory factory, int entityId, int transferCount)
        {
            try
            {
                if (!QualityConfig.Enabled.Value || factory == null || factory.planet == null
                    || entityId <= 0 || transferCount <= 0)
                {
                    return 0;
                }
                int level = QualityRules.RollMinerQuality(factory.planet.id, entityId);
                Diag.Probes.RecordMinerCall(entityId, level);
                if (level > 0)
                {
                    Diag.Probes.RecordMinerHit(entityId, level);
                }
                return level;
            }
            catch (System.Exception e)
            {
                QualityEnv.WarnOnce("miner.collector.roll", e);
                return 0;
            }
        }


        public static void ClearEntity(int planetId, int entityId)
        {
            PlanetQuality quality = Get(planetId);
            if (quality == null || entityId < 0)
            {
                return;
            }
            if (entityId < quality.inputLevel.Length)
            {
                quality.inputLevel[entityId] = -1;
            }
            if (entityId < quality.pendingLevel.Length)
            {
                quality.pendingLevel[entityId] = -1;
            }
            if (entityId < quality.wasReplicating.Length)
            {
                quality.wasReplicating[entityId] = 0;
            }
            if (entityId < quality.buildingInc.Length)
            {
                quality.buildingInc[entityId] = 0;
            }
            if (entityId < quality.storageBase.Length)
            {
                quality.storageBase[entityId] = 0;
            }
            // v0.16.1 (C-2 / C-3): drop this entity's splitter output rules / sorter threshold.
            ClearFilterEntity(planetId, entityId);
            // v0.22.0 (Q-C8): drop the recycler account when a pool id is freed/reused.
            ClearRecyclerState(planetId, entityId);
            ClearSprayerTank(planetId, entityId);
            if (entityId < quality.poolCount.Length)
            {
                quality.poolInc[entityId] = 0;
                quality.poolCount[entityId] = 0;
            }
            if (entityId < quality.pickedSinceTick.Length)
            {
                quality.pickedSinceTick[entityId] = 0;
            }
        }
    }
}
