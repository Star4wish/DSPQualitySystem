using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DSPQualitySystem
{
    /// <summary>
    /// Persisted catalyst quality ledger for one spray coater tank.
    /// Tracks total (quality * uses) weighted by spray uses so mixed-quality bottles dilute accurately.
    /// </summary>
    public struct SprayerTankState
    {
        public long QualitySum;
        public int Uses;
    }

    public static partial class QualityData
    {
        private const int MaxSprayerTankUses = 1 << 20;

        private static readonly Dictionary<int, Dictionary<int, SprayerTankState>> SprayerTanksByPlanet =
            new Dictionary<int, Dictionary<int, SprayerTankState>>();

        private static readonly object SprayerTankSync = new object();

        private static Dictionary<int, SprayerTankState> GetOrCreateSprayerTankMap(int planetId)
        {
            Dictionary<int, SprayerTankState> map;
            if (!SprayerTanksByPlanet.TryGetValue(planetId, out map) || map == null)
            {
                map = new Dictionary<int, SprayerTankState>();
                SprayerTanksByPlanet[planetId] = map;
            }
            return map;
        }

        /// <summary>
        /// Add spray uses carrying <paramref name="perItemQuality"/> points (0..10) into a sprayer's
        /// tank ledger. If no entry exists and quality is 0, nothing is created (keeps saves clean).
        /// If an entry already exists and quality is 0, uses are still added so the average dilutes.
        /// </summary>
        public static void AddSprayerCatalyst(int planetId, int entityId, int addedUses, int perItemQuality)
        {
            if (planetId < 0 || entityId <= 0 || addedUses <= 0)
            {
                return;
            }

            int q = QualityMath.ClampLevel(perItemQuality, QualityMath.IncPerItemMax);
            lock (SprayerTankSync)
            {
                Dictionary<int, SprayerTankState> map;
                SprayerTankState state = default(SprayerTankState);
                bool exists = SprayerTanksByPlanet.TryGetValue(planetId, out map)
                    && map != null
                    && map.TryGetValue(entityId, out state);

                if (!exists && q <= 0)
                {
                    return;
                }

                if (map == null)
                {
                    map = GetOrCreateSprayerTankMap(planetId);
                }

                long newUses = (long)state.Uses + addedUses;
                long newSum = state.QualitySum + (long)addedUses * q;
                if (newUses > MaxSprayerTankUses)
                {
                    newSum = (newSum * MaxSprayerTankUses + (newUses >> 1)) / newUses;
                    newUses = MaxSprayerTankUses;
                }

                state.Uses = (int)newUses;
                state.QualitySum = newSum < 0 ? 0 : newSum;
                map[entityId] = state;
            }
        }

        /// <summary>
        /// Consume <paramref name="consumedUses"/> pro-rata from the tank ledger and clamp/rescale
        /// to <paramref name="remainingTankUses"/>. Removes the entry when the tank is empty or has
        /// zero remaining quality.
        /// </summary>
        public static void ConsumeSprayerCatalyst(int planetId, int entityId, int consumedUses, int remainingTankUses)
        {
            if (planetId < 0 || entityId <= 0)
            {
                return;
            }

            lock (SprayerTankSync)
            {
                Dictionary<int, SprayerTankState> map;
                if (!SprayerTanksByPlanet.TryGetValue(planetId, out map) || map == null)
                {
                    return;
                }

                if (remainingTankUses <= 0)
                {
                    RemoveSprayerTankLocked(map, planetId, entityId);
                    return;
                }

                SprayerTankState state;
                if (!map.TryGetValue(entityId, out state))
                {
                    return;
                }

                if (state.Uses <= 0 || state.QualitySum <= 0)
                {
                    RemoveSprayerTankLocked(map, planetId, entityId);
                    return;
                }

                if (consumedUses > 0)
                {
                    if (consumedUses >= state.Uses)
                    {
                        RemoveSprayerTankLocked(map, planetId, entityId);
                        return;
                    }
                    long deduct = (state.QualitySum * consumedUses + (state.Uses >> 1)) / state.Uses;
                    state.QualitySum -= deduct;
                    state.Uses -= consumedUses;
                }

                if (state.Uses > remainingTankUses)
                {
                    state.QualitySum = (state.QualitySum * remainingTankUses + (state.Uses >> 1)) / state.Uses;
                    state.Uses = remainingTankUses;
                }

                if (state.Uses <= 0 || state.QualitySum <= 0)
                {
                    RemoveSprayerTankLocked(map, planetId, entityId);
                }
                else
                {
                    map[entityId] = state;
                }
            }
        }

        private static void RemoveSprayerTankLocked(Dictionary<int, SprayerTankState> map, int planetId, int entityId)
        {
            map.Remove(entityId);
            if (map.Count == 0)
            {
                SprayerTanksByPlanet.Remove(planetId);
            }
        }

        public static int GetSprayerCatalystQuality(int planetId, int entityId)
        {
            SprayerTankState state = GetSprayerTankState(planetId, entityId);
            return QualityMath.CatalystTankAvgQuality(state.QualitySum, state.Uses);
        }

        public static SprayerTankState GetSprayerTankState(int planetId, int entityId)
        {
            if (planetId < 0 || entityId <= 0)
            {
                return default(SprayerTankState);
            }

            lock (SprayerTankSync)
            {
                Dictionary<int, SprayerTankState> map;
                if (!SprayerTanksByPlanet.TryGetValue(planetId, out map) || map == null)
                {
                    return default(SprayerTankState);
                }
                SprayerTankState state;
                return map.TryGetValue(entityId, out state) ? state : default(SprayerTankState);
            }
        }

        public static void ClearSprayerTank(int planetId, int entityId)
        {
            lock (SprayerTankSync)
            {
                Dictionary<int, SprayerTankState> map;
                if (!SprayerTanksByPlanet.TryGetValue(planetId, out map) || map == null)
                {
                    return;
                }
                RemoveSprayerTankLocked(map, planetId, entityId);
            }
        }

        public static void ClearSprayerTankPlanet(int planetId)
        {
            lock (SprayerTankSync)
            {
                SprayerTanksByPlanet.Remove(planetId);
            }
        }

        public static void ClearAllSprayerTanks()
        {
            lock (SprayerTankSync)
            {
                SprayerTanksByPlanet.Clear();
            }
        }

        public static List<int> PlanetIdsWithSprayerTanks()
        {
            lock (SprayerTankSync)
            {
                return new List<int>(SprayerTanksByPlanet.Keys);
            }
        }

        public static List<int> SprayerTankEntityIds(int planetId)
        {
            lock (SprayerTankSync)
            {
                Dictionary<int, SprayerTankState> map;
                if (!SprayerTanksByPlanet.TryGetValue(planetId, out map) || map == null)
                {
                    return new List<int>();
                }
                return new List<int>(map.Keys);
            }
        }

        /// <summary>
        /// Append the sprayerTanks node of one planet, or nothing when empty:
        /// <c>,"sprayerTanks":[{"e":12,"q":160,"u":16}]</c>.
        /// </summary>
        public static int AppendSprayerTanksJson(StringBuilder sb, int planetId)
        {
            lock (SprayerTankSync)
            {
                Dictionary<int, SprayerTankState> map;
                if (sb == null || !SprayerTanksByPlanet.TryGetValue(planetId, out map) || map == null || map.Count == 0)
                {
                    return 0;
                }

                var ids = new List<int>(map.Keys);
                ids.Sort();
                int written = 0;
                sb.Append(",\"sprayerTanks\":[");
                for (int i = 0; i < ids.Count; i++)
                {
                    SprayerTankState state;
                    if (!map.TryGetValue(ids[i], out state) || state.Uses <= 0 || state.QualitySum <= 0)
                    {
                        continue;
                    }
                    if (written > 0)
                    {
                        sb.Append(',');
                    }
                    sb.Append("{\"e\":").Append(ids[i].ToString(CultureInfo.InvariantCulture))
                        .Append(",\"q\":").Append(state.QualitySum.ToString(CultureInfo.InvariantCulture))
                        .Append(",\"u\":").Append(state.Uses.ToString(CultureInfo.InvariantCulture))
                        .Append('}');
                    written++;
                }
                sb.Append(']');
                if (written == 0)
                {
                    int cut = sb.Length - ",\"sprayerTanks\":[]".Length;
                    if (cut >= 0)
                    {
                        sb.Length = cut;
                    }
                }
                return written;
            }
        }

        public static int ApplySprayerTanksJson(int planetId, Dictionary<string, object> planetNode)
        {
            if (planetId < 0)
            {
                return 0;
            }

            lock (SprayerTankSync)
            {
                SprayerTanksByPlanet.Remove(planetId);
                if (planetNode == null)
                {
                    return 0;
                }

                object node;
                if (!planetNode.TryGetValue("sprayerTanks", out node) || node == null)
                {
                    return 0;
                }

                var list = node as List<object>;
                if (list == null)
                {
                    return 0;
                }

                Dictionary<int, SprayerTankState> map = GetOrCreateSprayerTankMap(planetId);
                int applied = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    var entry = list[i] as Dictionary<string, object>;
                    if (entry == null)
                    {
                        continue;
                    }
                    int entityId = ReadSprayerTankInt(entry, "e");
                    long qSum = ReadSprayerTankLong(entry, "q");
                    int uses = ReadSprayerTankInt(entry, "u");
                    if (entityId <= 0 || uses <= 0 || qSum <= 0)
                    {
                        continue;
                    }
                    long maxSum = (long)uses * QualityMath.IncPerItemMax;
                    if (qSum > maxSum)
                    {
                        qSum = maxSum;
                    }
                    map[entityId] = new SprayerTankState { QualitySum = qSum, Uses = uses };
                    applied++;
                }

                if (map.Count == 0)
                {
                    SprayerTanksByPlanet.Remove(planetId);
                }
                return applied;
            }
        }

        private static int ReadSprayerTankInt(Dictionary<string, object> entry, string key)
        {
            long value = ReadSprayerTankLong(entry, key);
            if (value > int.MaxValue) return int.MaxValue;
            if (value < int.MinValue) return int.MinValue;
            return (int)value;
        }

        private static long ReadSprayerTankLong(Dictionary<string, object> entry, string key)
        {
            object value;
            if (!entry.TryGetValue(key, out value) || value == null)
            {
                return 0L;
            }
            if (value is long) return (long)value;
            if (value is int) return (int)value;
            if (value is double) return (long)(double)value;
            string text = value as string;
            long parsed;
            if (text != null && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return 0L;
        }
    }
}
