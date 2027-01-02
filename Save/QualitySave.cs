using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DSPCore;

namespace DSPQualitySystem.Save
{
    /// <summary>
    /// Quality persistence, DSPCore 0.2.0 sidecar edition (v0.21.0).
    ///
    /// The quality JSON document keeps the v0.20.x schema (version 1: per-planet buildings /
    /// pools / inputs / storages / splittersV2 / sorters / recyclers), but it is no longer
    /// appended to the player's .dsv. Plugin.Awake registers this adapter through
    /// ModContext.Save(...): DSPCore's SaveRuntime invokes ExportSidecar/ImportSidecar to store
    /// the document in this mod's block of &lt;save&gt;.dspcore (and rotates/deletes that file with
    /// autosaves and save deletion). IntoOtherSave clears all in-memory/runtime quality state for
    /// a new game, a save without DSPQualitySystem data, or a rejected block.
    ///
    /// Old .dsv trailers and BepInEx\config\DSPQualitySystem sidecars from v0.20.1 and earlier are
    /// intentionally NOT read or migrated (old save compatibility is out of scope).
    /// </summary>
    public static class QualitySave
    {
        public const int SchemaVersion = SaveGuard.SchemaVersion;

        /// <summary>v0.16.1: one-time notice when a pre-v0.16.1 splitter flag node is ignored.</summary>
        private static bool _legacySplitterNodeLogged;

        /// <summary>
        /// DSPCore save export callback (BinaryWriter over DSPCore's per-mod sidecar buffer).
        /// Builds the unchanged quality document from live memory and frames it through
        /// QualitySidecarCodec. Never throws into DSPCore's save loop.
        /// </summary>
        public static void ExportSidecar(BinaryWriter writer)
        {
            if (writer == null)
            {
                return;
            }

            try
            {
                int planetCount;
                int buildingCount;
                int poolCount;
                int storageCount;
                int splitterCount;
                int sorterCount;
                int prebuildCount;
                string json = BuildDocument(CurrentData(), out planetCount, out buildingCount, out poolCount,
                    out storageCount, out splitterCount, out sorterCount, out prebuildCount);
                QualitySidecarCodec.Write(writer, json);

                var log = Plugin.Log;
                if (log != null)
                {
                    log.LogInfo("[QSystem][save] DSPCore sidecar quality block written ('"
                        + SafeGameName(CurrentData()) + "'): planets=" + planetCount
                        + " buildings=" + buildingCount + " pools=" + poolCount
                        + " storages=" + storageCount + " splitters=" + splitterCount
                        + " sorters=" + sorterCount + " prebuilds=" + prebuildCount
                        + " bytes=" + Encoding.UTF8.GetByteCount(json));
                }
            }
            catch (Exception e)
            {
                // Never let the mod break a save: DSPCore keeps the other mods' blocks and the .dsv.
                QualityEnv.WarnOnce("save.write", e);
            }
        }

        /// <summary>
        /// DSPCore save import callback (BinaryReader over this mod's sidecar block). Mirrors the
        /// former GameData.Import postfix: reset runtime bookkeeping, clear memory, then restore the
        /// unchanged JSON document if its frame and save-identity guard are valid.
        /// </summary>
        public static void ImportSidecar(BinaryReader reader)
        {
            ResetRuntimeState();
            QualityData.ClearAll();
            if (reader == null)
            {
                return;
            }

            try
            {
                string json;
                string reason;
                if (!QualitySidecarCodec.TryRead(reader, out json, out reason))
                {
                    WarnSidecarIgnored(CurrentData(), reason);
                    return;
                }

                var root = JsonLite.Parse(json) as Dictionary<string, object>;
                if (root == null)
                {
                    WarnSidecarIgnored(CurrentData(), "root is not an object");
                    return;
                }

                GameData data = CurrentData();
                // The block is keyed by mod GUID, but a copied/renamed sidecar can still point at
                // another world. A gameName/seed mismatch discards the whole document rather than
                // applying points to the wrong galaxy.
                bool renamed;
                string guardError = SaveGuard.ValidateDocument(root, SafeGameName(data), SeedOf(data),
                    out renamed);
                if (guardError != null)
                {
                    WarnSidecarIgnored(data, guardError);
                    return;
                }
                if (renamed)
                {
                    var renameLog = Plugin.Log;
                    if (renameLog != null)
                    {
                        renameLog.LogInfo("[QSystem][save] sidecar gameName differs but the galaxy seed"
                            + " matches (autosave rotation/rename): quality data kept");
                    }
                }

                int planetCount;
                int buildingCount;
                int poolCount;
                int storageCount;
                int splitterCount;
                int sorterCount;
                int applied = ApplyDocument(root, data, out planetCount, out buildingCount, out poolCount,
                    out storageCount, out splitterCount, out sorterCount);
                if (applied < 0)
                {
                    WarnSidecarIgnored(data, "missing planets object");
                    return;
                }

                var log = Plugin.Log;
                if (log != null)
                {
                    log.LogInfo("[QSystem][save] DSPCore sidecar quality block used ('"
                        + SafeGameName(data) + "'): planets=" + planetCount + " entries=" + applied
                        + " buildings=" + buildingCount + " pools=" + poolCount
                        + " storages=" + storageCount + " splitters=" + splitterCount
                        + " sorters=" + sorterCount + " bytes=" + Encoding.UTF8.GetByteCount(json));
                }
            }
            catch (Exception e)
            {
                // v0.22.0 (Q-C8): never leave a half-applied document in memory. Clear the partial
                // state so the first production tick after a broken sidecar starts from zero.
                try
                {
                    QualityData.ClearAll();
                    ResetRuntimeState();
                }
                catch (Exception)
                {
                }
                QualityEnv.WarnOnce("save.read", e);
            }
        }

        /// <summary>
        /// DSPCore calls this on a new game or when a loaded save has no exportable block for this
        /// mod (fresh/foreign/legacy save, or a failed block read). Drops all in-memory quality
        /// data and per-world patch bookkeeping, matching the old new-game/import cleanup.
        /// </summary>
        public static void IntoOtherSave()
        {
            try
            {
                QualityData.ClearAll();
                ResetRuntimeState();
                var log = Plugin.Log;
                if (log != null)
                {
                    log.LogInfo("[QSystem][save] new world or no quality sidecar: quality data cleared");
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("save.newgame", e);
            }
        }

        private static void ResetRuntimeState()
        {
            // Container shave/sort state, filter tables, per-world session caches. All of these
            // ResetState methods are counter/flag resets designed to run on new game / load.
            StorageGrids.ResetRuntime();
            Patches.P4_StorageGrids.ResetState();
            Patches.StationComponent_UpdateVeinCollection_OutputInc.ResetState();
            Patches.StationComponent_UpdateCollection_OutputInc.ResetState();
            Patches.P5_SplitterFilter.ResetState();
            Patches.P5_SorterFilter.ResetState();
            Patches.P5_SorterFilterUi.ResetState();
            Patches.P5_PowerRange.ResetState();
            Patches.P6_FilterCopy.ResetState();
            Patches.P6_ItemQualityBadges.ResetState();
            Patches.P1_DeferredPay.ResetState();
            Patches.P1_ConstructionGuard.ResetState();
            Patches.InstantBuildCapture.ResetState();
            Patches.P8_OrbitalRingCompat.ResetState();
            Patches.P7_Recycler.ResetState();
            Patches.P6_SprayerCatalyst.ResetState();
            Patches.P9_ClassBonuses.ResetState();
            Patches.P0_LabAssemble.ResetState();
            Patches.P5_QualityFilterPicker.ResetState();
            QualityRules.ResetRuntimeState();
            QualityEnv.ResetRuntimeState();
        }

        private static void WarnSidecarIgnored(GameData data, string message)
        {
            var log = Plugin.Log;
            if (log != null)
            {
                log.LogWarning("[QSystem][save] DSPCore sidecar quality block ('"
                    + SafeGameName(data) + "') -> ignored: " + message);
            }
        }
        /// <summary>
        /// Serialize the in-memory data into the unchanged v1 quality JSON document. DSPCore stores
        /// these UTF-8 bytes in this mod's block of the &lt;save&gt;.dspcore sidecar.
        /// </summary>
        private static string BuildDocument(GameData data, out int planetCount, out int buildingCount,
            out int poolCount, out int storageCount, out int splitterCount, out int sorterCount,
            out int prebuildCount)
        {
            var sb = new StringBuilder(8192);
            sb.Append("{\"version\":").Append(SchemaVersion).Append(",\"gameName\":");
            JsonLite.WriteString(sb, SafeGameName(data));
            sb.Append(",\"seed\":").Append(SeedOf(data));
            sb.Append(",\"planets\":{");

            planetCount = 0;
            buildingCount = 0;
            poolCount = 0;
            storageCount = 0;
            splitterCount = 0;
            sorterCount = 0;
            prebuildCount = 0;
            bool firstPlanet = true;
            // v0.22.0 (Q-C8): the save must contain the union of planets that own quality data,
            // filter rules or recycler accounts. Pure-logistics planets (only splitter/sorter
            // rules) and a planet whose only state is a recycler account used to be dropped.
            List<int> planetIds = CollectPlanetIds();
            for (int planetIndex = 0; planetIndex < planetIds.Count; planetIndex++)
            {
                int planetId = planetIds[planetIndex];
                PlanetQuality quality = QualityData.Get(planetId);
                if (quality == null)
                {
                    // The planet only has filter/recycler state; emit an empty node so the
                    // splittersV2/sorters/recyclers append below has a valid parent object.
                    quality = new PlanetQuality { planetId = planetId };
                }

                if (!firstPlanet)
                {
                    sb.Append(',');
                }
                firstPlanet = false;
                planetCount++;

                sb.Append('"').Append(planetId.ToString(CultureInfo.InvariantCulture)).Append("\":{\"buildings\":[");
                bool first = true;
                if (quality.buildingInc != null)
                {
                    for (int entityId = 0; entityId < quality.buildingInc.Length; entityId++)
                    {
                        int inc = quality.buildingInc[entityId];
                        if (inc == 0)
                        {
                            continue;
                        }
                        if (!first)
                        {
                            sb.Append(',');
                        }
                        first = false;
                        sb.Append("{\"e\":").Append(entityId).Append(",\"i\":").Append(inc).Append('}');
                        buildingCount++;
                    }
                }

                sb.Append("],\"pools\":[");
                first = true;
                if (quality.poolInc != null && quality.poolCount != null)
                {
                    int length = Math.Min(quality.poolInc.Length, quality.poolCount.Length);
                    for (int entityId = 0; entityId < length; entityId++)
                    {
                        int poolIncValue = quality.poolInc[entityId];
                        int countValue = quality.poolCount[entityId];
                        if (poolIncValue == 0 && countValue == 0)
                        {
                            continue;
                        }
                        if (!first)
                        {
                            sb.Append(',');
                        }
                        first = false;
                        sb.Append("{\"e\":").Append(entityId)
                            .Append(",\"pi\":").Append(poolIncValue)
                            .Append(",\"pc\":").Append(countValue).Append('}');
                        poolCount++;
                    }
                }

                // v0.19.1 (issue: quality dropped by one level after a save/load cycle): the batch
                // that an assembler read its ingredients at ("inputLevel") is what the next cycle
                // derives its product quality from. It used to live in memory only, so the first
                // batch produced after a load inherited 0 points instead of the real ingredient
                // level. It is a per-entity integer, so it rides in the quality document as "inputs".
                sb.Append("],\"inputs\":[");
                first = true;
                if (quality.inputLevel != null)
                {
                    for (int entityId = 0; entityId < quality.inputLevel.Length; entityId++)
                    {
                        int level = quality.inputLevel[entityId];
                        if (level < 0)
                        {
                            continue;
                        }
                        if (!first)
                        {
                            sb.Append(',');
                        }
                        first = false;
                        sb.Append("{\"e\":").Append(entityId).Append(",\"l\":").Append(level).Append('}');
                    }
                }

                // v0.13.0 (task-17 / C-1): containers whose extra grids could not be emptied back
                // into the vanilla grids for this save. "b" is the vanilla grid count, "cells" the
                // items that live in the extra grids (grid index + full vanilla grid fields). A
                // vanilla client never sees this node: it is inside the DSPCore sidecar document only.
                sb.Append("],\"storages\":[");
                first = true;
                List<StorageGrids.OverflowRecord> stored = StorageGrids.OverflowForPlanet(planetId);
                if (stored != null)
                {
                    for (int i = 0; i < stored.Count; i++)
                    {
                        StorageGrids.OverflowRecord record = stored[i];
                        if (record.cells == null || record.cells.Count == 0)
                        {
                            continue;
                        }
                        if (!first)
                        {
                            sb.Append(',');
                        }
                        first = false;
                        sb.Append("{\"e\":").Append(record.entityId)
                            .Append(",\"b\":").Append(record.baseGrids)
                            .Append(",\"cells\":[");
                        for (int c = 0; c < record.cells.Count; c++)
                        {
                            if (c > 0)
                            {
                                sb.Append(',');
                            }
                            StorageGrids.OverflowCell cell = record.cells[c];
                            sb.Append("{\"g\":").Append(cell.grid)
                                .Append(",\"i\":").Append(cell.itemId)
                                .Append(",\"f\":").Append(cell.filter)
                                .Append(",\"c\":").Append(cell.count)
                                .Append(",\"s\":").Append(cell.stackSize)
                                .Append(",\"q\":").Append(cell.inc).Append('}');
                        }
                        sb.Append("]}");
                        storageCount++;
                    }
                }

                // v0.16.1 (C-2 / C-3): per-port splitter quality rules and per-sorter quality
                // thresholds. These live in the DSPCore sidecar document only; the vanilla splitter/sorter
                // rotation is never modified, so a vanilla client simply ignores this node.
                QualityData.PlanetFilterTable filters = QualityData.FiltersForSave(planetId);
                sb.Append("],\"splittersV2\":[");
                first = true;
                if (filters != null && filters.splitterRuleCount > 0)
                {
                    int entityLimit = filters.capacity;
                    for (int entityId = 0; entityId < entityLimit; entityId++)
                    {
                        int baseIndex = entityId * QualityMath.SplitterPortCount;
                        if (baseIndex + QualityMath.SplitterPortCount > filters.splitterRules.Length)
                        {
                            break;
                        }
                        bool any = false;
                        for (int port = 0; port < QualityMath.SplitterPortCount; port++)
                        {
                            if (!QualityMath.SplitterRuleIsEmpty(filters.splitterRules[baseIndex + port]))
                            {
                                any = true;
                                break;
                            }
                        }
                        if (!any)
                        {
                            continue;
                        }
                        if (!first)
                        {
                            sb.Append(',');
                        }
                        first = false;
                        sb.Append("{\"e\":").Append(entityId).Append(",\"o\":[");
                        bool firstPort = true;
                        for (int port = 0; port < QualityMath.SplitterPortCount; port++)
                        {
                            int packed = filters.splitterRules[baseIndex + port];
                            if (QualityMath.SplitterRuleIsEmpty(packed))
                            {
                                continue;
                            }
                            if (!firstPort)
                            {
                                sb.Append(',');
                            }
                            firstPort = false;
                            sb.Append("{\"p\":").Append(port)
                                .Append(",\"i\":").Append(QualityMath.SplitterRuleItem(packed))
                                .Append(",\"m\":").Append(QualityMath.SplitterRuleMin(packed)).Append('}');
                            splitterCount++;
                        }
                        sb.Append("]}");
                    }
                }

                sb.Append("],\"sorters\":[");
                first = true;
                if (filters != null && filters.sorterRuleCount > 0)
                {
                    for (int entityId = 0; entityId < filters.sorterMin.Length; entityId++)
                    {
                        int min = filters.sorterMin[entityId];
                        if (min <= 0)
                        {
                            continue;
                        }
                        if (!first)
                        {
                            sb.Append(',');
                        }
                        first = false;
                        sb.Append("{\"e\":").Append(entityId).Append(",\"m\":").Append(min).Append('}');
                        sorterCount++;
                    }
                }
                sb.Append(']');
                // v0.19.0 (quality recycler): point remainder + pending bottles of every coater that
                // works as a recycler. Writes nothing when the planet has no recycler state, so the
                // document shape stays identical for saves that never used the feature.
                QualityData.AppendRecyclersJson(sb, planetId);
                QualityData.AppendSprayerTanksJson(sb, planetId);
                sb.Append('}');
            }

            // The container snapshot belongs to this one save; the postfix restores the live
            // container shapes independently, so it is safe to drop the items copy here.
            StorageGrids.ClearSaveSnapshot();
            sb.Append("},\"prebuilds\":[");
            // v0.22.0 (Q-C7): ghost pre-builds wait for their already-paid quality points across
            // a save/load. The old dictionary was runtime-only and each entry lost its planet.
            List<KeyValuePair<long, byte>> prebuilds = QualityData.SnapshotPrebuildInc();
            for (int i = 0; i < prebuilds.Count; i++)
            {
                byte value = prebuilds[i].Value;
                if (value <= 0)
                {
                    continue;
                }
                long key = prebuilds[i].Key;
                if (prebuildCount > 0)
                {
                    sb.Append(',');
                }
                sb.Append("{\"p\":").Append(QualityData.PlanetOfPrebuildKey(key))
                    .Append(",\"i\":").Append(QualityData.PrebuildOfKey(key))
                    .Append(",\"v\":").Append(value).Append('}');
                prebuildCount++;
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>
        /// v0.22.0 (Q-C8): every planet that owns any persistent quality state: building/pool data,
        /// filter rules, or recycler accounts. Sorted for a stable document.
        /// </summary>
        private static List<int> CollectPlanetIds()
        {
            var ids = new SortedSet<int>();
            foreach (KeyValuePair<int, PlanetQuality> pair in QualityData.planets)
            {
                ids.Add(pair.Key);
            }
            List<int> withRules = QualityData.PlanetIdsWithRules();
            for (int i = 0; i < withRules.Count; i++)
            {
                ids.Add(withRules[i]);
            }
            List<int> withRecyclers = QualityData.PlanetIdsWithRecyclers();
            for (int i = 0; i < withRecyclers.Count; i++)
            {
                ids.Add(withRecyclers[i]);
            }
            List<int> withSprayerTanks = QualityData.PlanetIdsWithSprayerTanks();
            for (int i = 0; i < withSprayerTanks.Count; i++)
            {
                ids.Add(withSprayerTanks[i]);
            }
            return new List<int>(ids);
        }

        /// <summary>
        /// Apply a parsed quality document to the in-memory data. Returns the number of applied
        /// entries, or -1 when the document has no usable planets object.
        /// </summary>
        private static int ApplyDocument(Dictionary<string, object> root, GameData data,
            out int planetCount, out int buildingCount, out int poolCount,
            out int storageCount, out int splitterCount, out int sorterCount)
        {
            planetCount = 0;
            buildingCount = 0;
            poolCount = 0;
            storageCount = 0;
            splitterCount = 0;
            sorterCount = 0;

            var planets = GetDict(root, "planets");
            if (planets == null)
            {
                return -1;
            }

            int applied = 0;
            foreach (KeyValuePair<string, object> pair in planets)
            {
                int planetId;
                if (!int.TryParse(pair.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out planetId)
                    || planetId < 0)
                {
                    continue;
                }

                EnsurePlanetCapacity(data, planetId);
                var planet = pair.Value as Dictionary<string, object>;
                if (planet == null)
                {
                    continue;
                }
                planetCount++;

                var buildings = GetList(planet, "buildings");
                if (buildings != null)
                {
                    foreach (object item in buildings)
                    {
                        var entry = item as Dictionary<string, object>;
                        if (entry == null)
                        {
                            continue;
                        }
                        int entityId = GetInt(entry, "e");
                        int inc = GetInt(entry, "i");
                        if (entityId < 0 || inc <= 0)
                        {
                            continue;
                        }
                        QualityData.SetBuildingInc(planetId, entityId, (byte)Math.Min(inc, 255));
                        buildingCount++;
                        applied++;
                    }
                }

                var pools = GetList(planet, "pools");
                if (pools != null)
                {
                    foreach (object item in pools)
                    {
                        var entry = item as Dictionary<string, object>;
                        if (entry == null)
                        {
                            continue;
                        }
                        int entityId = GetInt(entry, "e");
                        if (entityId < 0)
                        {
                            continue;
                        }
                        QualityData.SetPool(planetId, entityId, GetInt(entry, "pi"), GetInt(entry, "pc"));
                        poolCount++;
                        applied++;
                    }
                }

                // v0.19.1: restore the ingredient batch level each assembler read its inputs at,
                // so products made right after a load keep the correct inherited quality.
                var inputs = GetList(planet, "inputs");
                if (inputs != null)
                {
                    foreach (object item in inputs)
                    {
                        var entry = item as Dictionary<string, object>;
                        if (entry == null)
                        {
                            continue;
                        }
                        int entityId = GetInt(entry, "e");
                        int level = GetInt(entry, "l");
                        if (entityId <= 0 || level < 0)
                        {
                            continue;
                        }
                        QualityData.SetInputLevel(planetId, entityId, (short)Math.Min(level, 10));
                        applied++;
                    }
                }

                // v0.13.0 (C-1): containers that kept items in their extra grids for this save.
                var storages = GetList(planet, "storages");
                if (storages != null)
                {
                    foreach (object item in storages)
                    {
                        var entry = item as Dictionary<string, object>;
                        if (entry == null)
                        {
                            continue;
                        }
                        int entityId = GetInt(entry, "e");
                        int baseGrids = GetInt(entry, "b");
                        if (entityId <= 0 || baseGrids <= 0)
                        {
                            continue;
                        }
                        List<StorageGrids.OverflowCell> cells = null;
                        var cellList = GetList(entry, "cells");
                        if (cellList != null)
                        {
                            cells = new List<StorageGrids.OverflowCell>(cellList.Count);
                            foreach (object cellItem in cellList)
                            {
                                var cellEntry = cellItem as Dictionary<string, object>;
                                if (cellEntry == null)
                                {
                                    continue;
                                }
                                var cell = new StorageGrids.OverflowCell();
                                cell.grid = GetInt(cellEntry, "g");
                                cell.itemId = GetInt(cellEntry, "i");
                                cell.filter = GetInt(cellEntry, "f");
                                cell.count = GetInt(cellEntry, "c");
                                cell.stackSize = GetInt(cellEntry, "s");
                                cell.inc = GetInt(cellEntry, "q");
                                if (cell.grid < 0 || cell.itemId <= 0 || cell.count <= 0)
                                {
                                    continue;
                                }
                                cells.Add(cell);
                            }
                        }
                        StorageGrids.ApplyLoadedStorage(planetId, entityId, baseGrids, cells);
                        storageCount++;
                        applied++;
                    }
                }

                // v0.16.1 (C-2 / C-3): per-port splitter rules and per-sorter thresholds.
                var splittersV2 = GetList(planet, "splittersV2");
                if (splittersV2 != null)
                {
                    foreach (object item in splittersV2)
                    {
                        var entry = item as Dictionary<string, object>;
                        if (entry == null)
                        {
                            continue;
                        }
                        int entityId = GetInt(entry, "e");
                        if (entityId <= 0)
                        {
                            continue;
                        }
                        var outs = GetList(entry, "o");
                        if (outs == null)
                        {
                            continue;
                        }
                        foreach (object portItem in outs)
                        {
                            var portEntry = portItem as Dictionary<string, object>;
                            if (portEntry == null)
                            {
                                continue;
                            }
                            int port = GetInt(portEntry, "p");
                            int itemId = GetInt(portEntry, "i");
                            int min = GetInt(portEntry, "m");
                            int packed = QualityMath.PackSplitterRule(itemId, min);
                            if (QualityMath.SplitterRuleIsEmpty(packed))
                            {
                                continue;
                            }
                            QualityData.SetSplitterRule(planetId, entityId, port, packed);
                            splitterCount++;
                            applied++;
                        }
                    }
                }

                var sorters = GetList(planet, "sorters");
                if (sorters != null)
                {
                    foreach (object item in sorters)
                    {
                        var entry = item as Dictionary<string, object>;
                        if (entry == null)
                        {
                            continue;
                        }
                        int entityId = GetInt(entry, "e");
                        int min = GetInt(entry, "m");
                        if (entityId <= 0 || min <= 0 || !QualityMath.ValidateSorterMin(min))
                        {
                            continue;
                        }
                        QualityData.SetSorterMin(planetId, entityId, min);
                        sorterCount++;
                        applied++;
                    }
                }

                // v0.19.0 (quality recycler): restore the per-planet point remainder and the bottles
                // still waiting for a free belt slot. Unknown/absent node = nothing to do, and any
                // value above the threshold is folded into bottles by the reader itself.
                applied += QualityData.ApplyRecyclersJson(planetId, planet);
                applied += QualityData.ApplySprayerTanksJson(planetId, planet);

                // v0.13.0 / v0.15.x trailers carried a boolean "quality first" splitter flag. That
                // semantics was replaced in v0.16.1 by per-port rules, so the node is intentionally
                // ignored (the splitter falls back to vanilla behaviour until the player sets a rule).
                if (!_legacySplitterNodeLogged)
                {
                    var legacy = GetList(planet, "splitters");
                    if (legacy != null && legacy.Count > 0)
                    {
                        _legacySplitterNodeLogged = true;
                        QualityEnv.LogInfo("[QSystem][save] legacy 'splitters' node ignored (pre-v0.16.1 "
                            + "quality-priority flag): set per-port rules in the splitter window");
                    }
                }
            }

            // v0.22.0 (Q-C7): restore pending ghost pre-build quality (root level, per planet).
            var prebuilds = GetList(root, "prebuilds");
            if (prebuilds != null)
            {
                foreach (object item in prebuilds)
                {
                    var entry = item as Dictionary<string, object>;
                    if (entry == null)
                    {
                        continue;
                    }
                    int planetId = GetInt(entry, "p");
                    int prebuildId = GetInt(entry, "i");
                    int value = GetInt(entry, "v");
                    if (planetId < 0 || prebuildId <= 0 || value <= 0)
                    {
                        continue;
                    }
                    QualityData.SetPrebuildInc(planetId, prebuildId, value);
                    applied++;
                }
            }

            // The splitter flag may have been restored before the belt/splitter pools finished
            // importing; a full sweep also re-shapes every container from the restored points.
            StorageGrids.RequestFullSweep();
            return applied;
        }

        /// <summary>
        /// Size the per-entity arrays from the planet factory when it already exists. Import may run
        /// before the factories are populated, in which case QualityData grows the arrays on demand
        /// (SetBuildingInc calls EnsureCapacity(entityId + 1)), so this is a fast path, not a
        /// correctness requirement.
        /// </summary>
        private static void EnsurePlanetCapacity(GameData data, int planetId)
        {
            try
            {
                if (data == null || data.factories == null || data.galaxy == null)
                {
                    return;
                }
                // GameData.factories is indexed by PlanetData.factoryIndex, not by planet id.
                PlanetData planet = data.galaxy.PlanetById(planetId);
                if (planet == null)
                {
                    return;
                }
                int factoryIndex = planet.factoryIndex;
                if (factoryIndex < 0 || factoryIndex >= data.factories.Length)
                {
                    return;
                }
                PlanetFactory factory = data.factories[factoryIndex];
                if (factory != null && factory.entityPool != null)
                {
                    QualityData.EnsureCapacity(planetId, factory.entityPool.Length);
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("save.capacity", e);
            }
        }

        private static GameData CurrentData()
        {
            try
            {
                return GameMain.data;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Galaxy seed used as the identity check. 0 means "not available" (menu, no game data) and
        /// disables the seed check, matching SaveGuard.ValidateSeed.
        /// </summary>
        private static int SeedOf(GameData data)
        {
            try
            {
                if (data == null || data.gameDesc == null)
                {
                    return 0;
                }
                return data.gameDesc.galaxySeed;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static string SafeGameName(GameData data)
        {
            try
            {
                return data != null && data.gameName != null ? data.gameName : "";
            }
            catch (Exception)
            {
                return "";
            }
        }
        private static Dictionary<string, object> GetDict(Dictionary<string, object> source, string key)
        {
            object value;
            if (source != null && source.TryGetValue(key, out value))
            {
                return value as Dictionary<string, object>;
            }
            return null;
        }

        private static List<object> GetList(Dictionary<string, object> source, string key)
        {
            object value;
            if (source != null && source.TryGetValue(key, out value))
            {
                return value as List<object>;
            }
            return null;
        }

        private static int GetInt(Dictionary<string, object> source, string key)
        {
            object value;
            if (source == null || !source.TryGetValue(key, out value) || value == null)
            {
                return 0;
            }
            if (value is long)
            {
                return (int)(long)value;
            }
            if (value is double)
            {
                return (int)Math.Round((double)value);
            }
            if (value is string)
            {
                int parsed;
                if (int.TryParse((string)value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    return parsed;
                }
            }
            return 0;
        }
    }
}
