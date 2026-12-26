using System.Threading;

namespace DSPQualitySystem
{
    /// <summary>
    /// Per-planet quality arrays. This file is deliberately game-free (only arrays and the shared
    /// lock) so the offline test harness links it directly and can exercise the concurrent growth
    /// contract (Q-C2).
    ///
    /// v0.22.0 (Q-C2) PUBLICATION CONTRACT
    ///   * The fast path checks <see cref="Capacity"/> (a volatile int). A reader that sees a large
    ///     enough capacity is guaranteed to see arrays of at least that length: EnsureCapacity
    ///     builds and initialises every array in locals, copies the old data, issues a full barrier
    ///     and only then publishes the capacity.
    ///   * All array references are replaced inside SyncRoot. Writers (patch hot paths that mutate
    ///     one element) synchronise capacity growth through the same lock.
    ///   * v0.22.0 (§1 dynamic product slots): the old fixed 4-slot prevProduced snapshot is gone;
    ///     P0_Assembler now captures the produced[] sum in its Harmony __state before the vanilla
    ///     tick, so any number of product slots is supported without per-entity snapshots.
    /// </summary>
    public class PlanetQuality
    {
        public int planetId;

        /// <summary>Quality points baked into a placed building (0..10).</summary>
        public byte[] buildingInc = new byte[0];

        /// <summary>Accumulated quality points waiting to be attached to products.</summary>
        public int[] poolInc = new int[0];

        /// <summary>Number of products those pool points belong to.</summary>
        public int[] poolCount = new int[0];

        /// <summary>Quality of the material set currently loaded into a machine (0..10, -1 = unset).</summary>
        public short[] inputLevel = new short[0];

        /// <summary>Quality predicted for a batch that may start this tick (-1 = none).</summary>
        public short[] pendingLevel = new short[0];

        /// <summary>AssemblerComponent.replicating snapshot taken before the current tick (0/1).</summary>
        public byte[] wasReplicating = new byte[0];

        /// <summary>
        /// v0.16.0: product items taken out of a machine since the previous assembler tick.
        /// PlanetFactory.PickFrom decrements AssemblerComponent.produced, so the net delta of that
        /// array is "produced - picked"; counting the picks separately restores the real production
        /// amount and keeps the quality pool from starving (see QualityMath.ProducedDelta).
        /// </summary>
        public int[] pickedSinceTick = new int[0];

        /// <summary>
        /// v0.13.0 (C-1): vanilla grid count of a storage container before the quality bonus was
        /// applied (0 = the container has never been seen by the storage-grid rule, or it is not a
        /// storage container at all). Never persisted as a structure field, only used in memory to
        /// restore the vanilla shape before the save writer and to recompute the bonus.
        /// </summary>
        public int[] storageBase = new int[0];

        /// <summary>
        /// v0.20.0 (issue 4): guards <see cref="EnsureCapacity"/> and the pool counters against the
        /// game's parallel factory ticks. Without it two concurrent EnsureCapacity calls could copy
        /// into two different arrays and silently drop the points the other thread had just written.
        /// </summary>
        internal readonly object SyncRoot = new object();

        private int _capacity;

        public int Capacity
        {
            get { return Volatile.Read(ref _capacity); }
        }

        public void EnsureCapacity(int capacity)
        {
            if (capacity <= Volatile.Read(ref _capacity))
            {
                return;
            }

            lock (SyncRoot)
            {
                // Re-check inside the lock: another worker may have grown the arrays meanwhile.
                if (capacity <= _capacity)
                {
                    return;
                }

                int current = _capacity;
                int newCapacity = current < 64 ? 64 : current * 2;
                if (newCapacity < capacity)
                {
                    newCapacity = capacity;
                }

                // Build EVERY array into a local first (Q-C2): nothing is published until all of
                // them exist, are copied and are initialised.
                byte[] newBuildingInc = Grow(buildingInc, newCapacity);
                int[] newPoolInc = Grow(poolInc, newCapacity);
                int[] newPoolCount = Grow(poolCount, newCapacity);
                short[] newInputLevel = Grow(inputLevel, newCapacity);
                for (int i = current; i < newInputLevel.Length; i++)
                {
                    // -1: "no batch observed yet"; 0 is a valid quality level.
                    newInputLevel[i] = -1;
                }

                short[] newPendingLevel = Grow(pendingLevel, newCapacity);
                for (int i = current; i < newPendingLevel.Length; i++)
                {
                    newPendingLevel[i] = -1;
                }

                byte[] newWasReplicating = Grow(wasReplicating, newCapacity);
                int[] newPickedSinceTick = Grow(pickedSinceTick, newCapacity);
                int[] newStorageBase = Grow(storageBase, newCapacity);

                // Publish arrays behind a full fence, then publish the capacity.
                Thread.MemoryBarrier();
                buildingInc = newBuildingInc;
                poolInc = newPoolInc;
                poolCount = newPoolCount;
                inputLevel = newInputLevel;
                pendingLevel = newPendingLevel;
                wasReplicating = newWasReplicating;
                pickedSinceTick = newPickedSinceTick;
                storageBase = newStorageBase;
                Thread.MemoryBarrier();
                Interlocked.Exchange(ref _capacity, newCapacity);
            }
        }

        private static T[] Grow<T>(T[] source, int length)
        {
            var target = new T[length];
            if (source != null && source.Length > 0)
            {
                System.Array.Copy(source, target, source.Length);
            }
            return target;
        }
    }
}
