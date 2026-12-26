namespace DSPQualitySystem
{
    /// <summary>
    /// v0.22.0 (Q-C7): per-planet composite keys. prebuildId / entityId / storageId are independent
    /// counters on every planet, so a key must always carry the planet id. Kept in a game-free file
    /// so the offline tests can pin the packing contract.
    /// </summary>
    public static partial class QualityData
    {
        /// <summary>((long)planetId &lt;&lt; 32) | (uint)prebuildId.</summary>
        public static long PrebuildKey(int planetId, int prebuildId)
        {
            return ((long)planetId << 32) | (uint)prebuildId;
        }

        /// <summary>Planet id part of a composite prebuild key.</summary>
        public static int PlanetOfPrebuildKey(long key)
        {
            return (int)(key >> 32);
        }

        /// <summary>Prebuild id part of a composite prebuild key.</summary>
        public static int PrebuildOfKey(long key)
        {
            return (int)(key & 0xFFFFFFFFL);
        }
    }
}
