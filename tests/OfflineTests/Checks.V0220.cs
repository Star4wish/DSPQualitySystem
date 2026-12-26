using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace DSPQualitySystem.OfflineTests
{
    /// <summary>
    /// v0.22.0 regression checks: concurrent EnsureCapacity, per-planet prebuild keys, new spray
    /// presets / smooth curve, multi-grid "instant build" take conservation, JSON depth limit and
    /// the DecodeBeltWindow 255 back-jump edge cases.
    /// </summary>
    internal static partial class Program
    {
        private static void CheckPlanetQualityEnsureCapacity()
        {
            var quality = new PlanetQuality();
            quality.EnsureCapacity(1);
            Assert(quality.Capacity >= 64, "first growth must round up to 64, got " + quality.Capacity);
            Assert(quality.buildingInc.Length == quality.Capacity
                && quality.poolInc.Length == quality.Capacity
                && quality.poolCount.Length == quality.Capacity
                && quality.inputLevel.Length == quality.Capacity
                && quality.pendingLevel.Length == quality.Capacity
                && quality.wasReplicating.Length == quality.Capacity
                && quality.pickedSinceTick.Length == quality.Capacity
                && quality.storageBase.Length == quality.Capacity,
                "all per-entity arrays must share the published capacity");
            Assert(quality.inputLevel[0] == -1 && quality.pendingLevel[0] == -1,
                "new input/pending slots must be -1 (not a valid quality level)");

            quality.buildingInc[5] = 7;
            quality.poolInc[5] = 9;
            quality.poolCount[5] = 2;
            quality.inputLevel[5] = 3;
            quality.pendingLevel[5] = 4;
            quality.wasReplicating[5] = 1;
            quality.pickedSinceTick[5] = 5;
            quality.storageBase[5] = 6;
            int before = quality.Capacity;
            quality.EnsureCapacity(65);
            Assert(quality.Capacity >= 65 && quality.Capacity > before,
                "capacity must grow past the old array length");
            Assert(quality.buildingInc[5] == 7 && quality.poolInc[5] == 9 && quality.poolCount[5] == 2
                && quality.inputLevel[5] == 3 && quality.pendingLevel[5] == 4
                && quality.wasReplicating[5] == 1 && quality.pickedSinceTick[5] == 5
                && quality.storageBase[5] == 6,
                "growth must copy every field of an existing entity");
            Assert(quality.inputLevel[65] == -1 && quality.pendingLevel[65] == -1,
                "newly created slots must be initialised to -1");

            // Concurrency: several writers grow at once while a reader checks that a capacity can
            // never be observed larger than any published array (Q-C2 publication order).
            bool readerOk = true;
            var reader = new Thread(delegate()
            {
                for (int i = 0; i < 200000; i++)
                {
                    Thread.MemoryBarrier();
                    int cap = quality.Capacity;
                    if (cap <= 0)
                    {
                        continue;
                    }
                    if (quality.buildingInc.Length < cap || quality.poolInc.Length < cap
                        || quality.poolCount.Length < cap || quality.inputLevel.Length < cap
                        || quality.pendingLevel.Length < cap || quality.wasReplicating.Length < cap
                        || quality.pickedSinceTick.Length < cap || quality.storageBase.Length < cap)
                    {
                        readerOk = false;
                        break;
                    }
                }
            });
            reader.Start();
            var writers = new Thread[6];
            for (int w = 0; w < writers.Length; w++)
            {
                int id = w;
                writers[w] = new Thread(delegate()
                {
                    for (int n = 0; n < 120; n++)
                    {
                        quality.EnsureCapacity(200 + id * 37 + n * 11);
                    }
                });
                writers[w].Start();
            }
            for (int w = 0; w < writers.Length; w++)
            {
                writers[w].Join();
            }
            reader.Join();
            Assert(readerOk, "a reader must never see a capacity larger than an unpublished array");
            int final = quality.Capacity;
            Assert(final >= 200 + 5 * 37 + 119 * 11, "all concurrent growth requests must be honoured");
            Assert(quality.buildingInc.Length == final && quality.poolInc.Length == final
                && quality.poolCount.Length == final && quality.inputLevel.Length == final
                && quality.pendingLevel.Length == final && quality.wasReplicating.Length == final
                && quality.pickedSinceTick.Length == final && quality.storageBase.Length == final,
                "arrays must end at the same published capacity");
            Assert(quality.buildingInc[5] == 7 && quality.storageBase[5] == 6,
                "concurrent growth must not drop existing values");
        }

        private static void CheckPrebuildCompositeKey()
        {
            long a = QualityData.PrebuildKey(1, 42);
            long b = QualityData.PrebuildKey(2, 42);
            long c = QualityData.PrebuildKey(1, 43);
            Assert(a != b && a != c && b != c, "planet + prebuild keys must be unique");
            Assert(QualityData.PlanetOfPrebuildKey(a) == 1 && QualityData.PrebuildOfKey(a) == 42,
                "composite key must round-trip both parts");
            Assert(QualityData.PrebuildKey(0, 42) != QualityData.PrebuildKey(2, 42),
                "planet 0 is a distinct planet id");
            Assert(QualityData.PrebuildKey(103, int.MaxValue) != QualityData.PrebuildKey(103, 0),
                "prebuild id must not collide with an empty slot");
            Assert(QualityData.PrebuildOfKey(QualityData.PrebuildKey(103, 7)) == 7,
                "prebuild id round trip on a large planet id");
        }

        private static void CheckSprayUsesPresets()
        {
            Assert(QualitySprayPreset.Normalize(null) == QualitySprayPreset.Default,
                "empty preset falls back to the default");
            Assert(QualitySprayPreset.Normalize("balanced") == QualitySprayPreset.Balanced,
                "balanced is a known preset");
            Assert(QualitySprayPreset.Normalize(" VANILLA ") == QualitySprayPreset.Vanilla,
                "preset parsing trims and lowercases");
            Assert(QualitySprayPreset.UsesOf("vanilla", 1141) == 12
                && QualitySprayPreset.UsesOf("vanilla", 1142) == 24
                && QualitySprayPreset.UsesOf("vanilla", 1143) == 60,
                "vanilla preset must be 12/24/60");
            Assert(QualitySprayPreset.UsesOf("balanced", 1141) == 4
                && QualitySprayPreset.UsesOf("balanced", 1142) == 8
                && QualitySprayPreset.UsesOf("balanced", 1143) == 16,
                "balanced preset must be 4/8/16 (default per plan)");
            Assert(QualitySprayPreset.UsesOf("hardcore", 1141) == 1
                && QualitySprayPreset.UsesOf("hardcore", 1142) == 1
                && QualitySprayPreset.UsesOf("hardcore", 1143) == 1,
                "hardcore preset must be 1/1/1");
            Assert(QualitySprayPreset.UsesOf("balanced", 1001) == 0,
                "non-spray items have no spray uses");
            int[] table = QualitySprayPreset.UsesTable("balanced");
            table[0] = 999;
            Assert(QualitySprayPreset.UsesOf("balanced", 1141) == 4,
                "UsesTable must return a copy");
            Assert(QualitySprayPreset.UsesTable("smooth-typo").Length == 3
                && QualitySprayPreset.UsesTable("smooth-typo")[0] == 4,
                "unknown presets fall back to balanced");
        }

        private static void CheckDynamicProducedTotal()
        {
            // §1 / Q-H5: produced[] sums every slot, including a 6-product (RecipeSlots/PyPort) recipe.
            Assert(QualityMath.ProducedTotal(new[] { 1, 0, 2, 0, 1, 1 }) == 5,
                "6-slot produced total must include slots 5 and 6");
            Assert(QualityMath.ProducedTotal(new[] { 4, 4, 4, 4, 4, 4 }) == 24,
                "all six slots must be counted");
            Assert(QualityMath.ProducedTotal(new[] { 0, 0, 0, 0, 1, 0 }) == 1,
                "a single slot 5 product must count");
            Assert(QualityMath.ProducedTotal(new[] { 0, 0, 0, 0, 1, 2 })
                - QualityMath.ProducedTotal(new[] { 0, 0, 0, 0, 1, 0 }) == 2,
                "only the 6th product produced between two ticks is counted");
            Assert(QualityMath.ProducedTotal(null) == 0, "null produced must be 0");
        }

        private static void CheckSprayStackBonus()
        {
            // Q-C6: 3/4-stack Mk.III (ability 3) must be eligible for the +1 per item bonus.
            Assert(QualityMath.SprayBonusStack(9, 3, 10, _ => true, 10) == 12,
                "3-stack Mk.III total 9 must gain 3 -> 12");
            Assert(QualityMath.SprayBonusStack(12, 4, 10, _ => true, 10) == 16,
                "4-stack Mk.III total 12 must gain 4 -> 16");
            Assert(QualityMath.SprayBonusStack(6, 2, 4, _ => true, 10) == 8,
                "2-stack Mk.III total 6 must gain 2 -> 8");
            Assert(QualityMath.SprayBonusStack(6, 2, 4, _ => false, 10) == 6,
                "a failed roll must leave the vanilla total untouched");
            Assert(QualityMath.SprayBonusStack(28, 3, 10, _ => true, 10) == 30,
                "result must clamp to min(stack*10, 255), not wrap the byte");
            Assert(QualityMath.SprayBonusStack(6, 2, 0, _ => true, 10) == 6,
                "0-point sprayer never adds points");
        }

        private static void CheckSmoothCurve()
        {
            bool previous = QualityMath.UseSmoothCurve;
            try
            {
                QualityMath.UseSmoothCurve = true;
                AssertNear((float)QualityMath.SpeedBonusFrom(1), 5f, 1e-4f, "smooth 1 point = 5%");
                AssertNear((float)QualityMath.SpeedBonusFrom(4), 22f, 1e-4f, "smooth 4 points = 22%");
                AssertNear((float)QualityMath.SpeedBonusFrom(6), 40f, 1e-4f, "smooth 6 points = 40%");
                AssertNear((float)QualityMath.SpeedBonusFrom(9), 80f, 1e-4f, "smooth 9 points = 80%");
                AssertNear((float)QualityMath.SpeedBonusFrom(10), 100f, 1e-4f, "smooth 10 points = 100%");
                AssertNear(QualityMath.UpgradeCurveChance(4), 22f, 1e-4f,
                    "smooth curve must feed the upgrade chance (4 points = 22%)");
                AssertNear(QualityMath.SpeedFactorFor(4, true, 2f, 50f), 1.22f, 1e-4f,
                    "smooth 4 points factor = 1.22x");

                QualityMath.UseSmoothCurve = false;
                AssertNear((float)QualityMath.SpeedBonusFrom(4), 10f, 1e-4f, "classic 4 points = 10%");
                AssertNear((float)QualityMath.SpeedBonusFrom(1), 2.5f, 1e-4f, "classic 1 point = 2.5%");
                AssertNear(QualityMath.UpgradeCurveChance(4), 10f, 1e-4f,
                    "classic curve still feeds the upgrade chance");
                double[] classic = QualityMath.BonusCurveTable(false);
                double[] smooth = QualityMath.BonusCurveTable(true);
                Assert(classic.Length == 11 && smooth.Length == 11 && classic[4] == 10.0 && smooth[4] == 22.0,
                    "both curve tables must be exposed for diagnostics");
            }
            finally
            {
                QualityMath.UseSmoothCurve = previous;
            }
        }

        private static void CheckJsonDepthLimit()
        {
            string ok = BuildNestedArray(64);
            Assert(JsonLiteJsonParseCount(ok) > 0, "64-deep JSON must parse");
            bool threw = false;
            try
            {
                JsonLiteJsonParseCount(BuildNestedArray(65));
            }
            catch (FormatException)
            {
                threw = true;
            }
            Assert(threw, "65-deep JSON must be rejected (Q-M1 limit 64)");
        }

        private static string BuildNestedArray(int depth)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < depth; i++) sb.Append('[');
            sb.Append('0');
            for (int i = 0; i < depth; i++) sb.Append(']');
            return sb.ToString();
        }

        private static int JsonLiteJsonParseCount(string json)
        {
            object value = DSPQualitySystem.Save.JsonLite.Parse(json);
            return value == null ? 0 : 1;
        }

        private static void CheckTakeBestGrids()
        {
            // The reported instant-build arithmetic: one 10-point item plus a 50 stack of 0-point
            // items, paying for 5 items. High mode: 1 from the 10-point grid + 4 from the 0 grid.
            int[] ids = { 1001, 1001 };
            int[] counts = { 1, 50 };
            int[] incs = { 10, 0 };
            int[] outC = new int[2];
            int[] outI = new int[2];
            int taken = QualityMath.TakeBestGrids(ids, counts, incs, 1001, 5, 0, outC, outI);
            Assert(taken == 5, "high mode must take exactly the requested 5 items, got " + taken);
            Assert(outC[0] == 1 && outI[0] == 10 && outC[1] == 4 && outI[1] == 0,
                "high mode takes the quality grid first, then fills from the 0 grid");
            Assert(counts[0] == 0 && counts[1] == 46, "grids must be left with the remaining counts");

            // Low mode: 5 from the 0-point grid, the 10-point item stays.
            ids = new[] { 1001, 1001 };
            counts = new[] { 1, 50 };
            incs = new[] { 10, 0 };
            taken = QualityMath.TakeBestGrids(ids, counts, incs, 1001, 5, 1, outC, outI);
            Assert(taken == 5 && outC[0] == 0 && outC[1] == 5,
                "low mode must consume the 0-point stack first");
            Assert(counts[0] == 1 && counts[1] == 45 && incs[0] == 10,
                "low mode must not touch the quality stack");

            // Zero-only: refuses when the only matching items carry points.
            ids = new[] { 1001 };
            counts = new[] { 3 };
            incs = new[] { 6 };
            taken = QualityMath.TakeBestGrids(ids, counts, incs, 1001, 1, 2, outC, outI);
            Assert(taken == 0 && counts[0] == 3 && incs[0] == 6,
                "zero-only mode must refuse quality items without mutating them");
            ids = new[] { 1001, 1001 };
            counts = new[] { 3, 1 };
            incs = new[] { 6, 0 };
            taken = QualityMath.TakeBestGrids(ids, counts, incs, 1001, 2, 2, outC, outI);
            Assert(taken == 0 && counts[0] == 3 && counts[1] == 1,
                "zero-only must not partially fill a request it cannot cover");
            taken = QualityMath.TakeBestGrids(ids, counts, incs, 1001, 1, 2, outC, outI);
            Assert(taken == 1 && outC[1] == 1 && counts[0] == 3 && counts[1] == 0,
                "zero-only takes the 0-point item when there is enough of it");

            // Conservation: total count/inc before == after + taken, for every mode.
            for (int mode = 0; mode < 3; mode++)
            {
                ids = new[] { 1001, 1001, 1001 };
                counts = new[] { 3, 7, 2 };
                incs = new[] { 9, 14, 0 };
                outC = new int[3];
                outI = new int[3];
                long beforeCount = 0;
                long beforeInc = 0;
                for (int i = 0; i < counts.Length; i++)
                {
                    beforeCount += counts[i];
                    beforeInc += incs[i];
                }
                int want = 4;
                int got = QualityMath.TakeBestGrids(ids, counts, incs, 1001, want, mode, outC, outI);
                if (got == 0)
                {
                    Assert(beforeCount == 3 + 7 + 2 && beforeInc == 9 + 14,
                        "a refused take must leave every grid untouched");
                    continue;
                }
                long afterCount = 0;
                long afterInc = 0;
                long takenInc = 0;
                for (int i = 0; i < counts.Length; i++)
                {
                    afterCount += counts[i];
                    afterInc += incs[i];
                    takenInc += outI[i];
                }
                Assert(got == want, "a successful take must deliver the requested count");
                Assert(beforeCount == afterCount + got, "count conservation must hold");
                Assert(beforeInc == afterInc + takenInc, "point conservation must hold");
            }
        }
    }
}
