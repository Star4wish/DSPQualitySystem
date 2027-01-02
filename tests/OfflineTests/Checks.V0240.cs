using System;
using System.Collections.Generic;
using System.Text;
using DSPQualitySystem;
using DSPQualitySystem.Save;

namespace DSPQualitySystem.OfflineTests
{
    internal static partial class Program
    {
        private static void CheckMinerCap7Table()
        {
            int[] expected = { 0, 0, 1, 1, 2, 2, 3, 3, 5, 5, 7 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert(QualityMath.MinerRollsOf(i) == expected[i],
                    "miner cap-7 mismatch at level " + i + ": got " + QualityMath.MinerRollsOf(i));
                Assert(QualityMath.MinerMaxInc(i) == expected[i],
                    "miner max-inc mismatch at level " + i);
            }
            Assert(QualityMath.MinerRollsOf(12) == 7, "levels above 10 clamp to 7");
            Assert(QualityMath.MinerRollsOf(-1) == 0, "negative level gives 0");
        }

        private static void CheckSprayerCatalystAbilityAndTank()
        {
            // Effective spray ability table: Mk.I 1->4, Mk.II 2->6, Mk.III 4->9
            Assert(QualityMath.EffectiveSprayAbility(1141, 1, 0, 10) == 1, "Mk.I @ 0 = 1");
            Assert(QualityMath.EffectiveSprayAbility(1141, 1, 10, 10) == 4, "Mk.I @ 10 = 4");
            Assert(QualityMath.EffectiveSprayAbility(1142, 2, 0, 10) == 2, "Mk.II @ 0 = 2");
            Assert(QualityMath.EffectiveSprayAbility(1142, 2, 10, 10) == 6, "Mk.II @ 10 = 6");
            Assert(QualityMath.EffectiveSprayAbility(1143, 4, 0, 10) == 4, "Mk.III @ 0 = 4");
            Assert(QualityMath.EffectiveSprayAbility(1143, 4, 4, 10) == 6, "Mk.III @ 4 = 6");
            Assert(QualityMath.EffectiveSprayAbility(1143, 4, 8, 10) == 8, "Mk.III @ 8 = 8");
            Assert(QualityMath.EffectiveSprayAbility(1143, 4, 10, 10) == 9, "Mk.III @ 10 = 9");
            Assert(QualityMath.EffectiveSprayAbility(1143, 4, 10, 6) == 6, "clamped by maxLevel");

            Assert(QualityMath.CatalystTankAvgQuality(0, 0) == 0, "empty tank avg = 0");
            Assert(QualityMath.CatalystTankAvgQuality(100, 10) == 10, "exact avg 10");
            Assert(QualityMath.CatalystTankAvgQuality(15, 2) == 8, "half-up avg 7.5 -> 8");

            // Tank ledger add / dilute / consume / JSON round trip
            QualityData.ClearAllSprayerTanks();
            QualityData.AddSprayerCatalyst(5, 100, 10, 0);
            Assert(QualityData.PlanetIdsWithSprayerTanks().Count == 0, "0-Q into empty tank creates no entry");

            QualityData.AddSprayerCatalyst(5, 100, 16, 10);
            Assert(QualityData.GetSprayerCatalystQuality(5, 100) == 10, "16 uses @ 10 = avg 10");

            QualityData.AddSprayerCatalyst(5, 100, 16, 0);
            Assert(QualityData.GetSprayerCatalystQuality(5, 100) == 5, "diluted 16@10 + 16@0 = avg 5");

            QualityData.ConsumeSprayerCatalyst(5, 100, 8, 24);
            Assert(QualityData.GetSprayerTankState(5, 100).Uses == 24, "24 uses remain");
            Assert(QualityData.GetSprayerCatalystQuality(5, 100) == 5, "pro-rata consume preserves avg");

            var sb = new StringBuilder("{\"buildings\":[]");
            Assert(QualityData.AppendSprayerTanksJson(sb, 5) == 1, "one tank written");
            var parsed = JsonLite.Parse(sb.ToString() + "}") as Dictionary<string, object>;
            Assert(parsed != null, "valid sprayerTanks JSON");

            QualityData.ClearAllSprayerTanks();
            Assert(QualityData.ApplySprayerTanksJson(5, parsed) == 1, "one tank restored");
            Assert(QualityData.GetSprayerTankState(5, 100).Uses == 24, "restored uses = 24");
            Assert(QualityData.GetSprayerCatalystQuality(5, 100) == 5, "restored avg = 5");

            QualityData.ConsumeSprayerCatalyst(5, 100, 24, 0);
            Assert(QualityData.PlanetIdsWithSprayerTanks().Count == 0, "empty tank removed");
        }

        private static void CheckRecyclerDisassemble25AndQueue()
        {
            Assert(QualityRecyclerMath.IsValidDisassembleRecipe(1201, new[] { 1101 }, new[] { 2 },
                new[] { 1201 }, new[] { 1 }, false), "normal gear recipe valid");
            Assert(!QualityRecyclerMath.IsValidDisassembleRecipe(1120, new[] { 1120 }, new[] { 1 },
                new[] { 1120 }, new[] { 1 }, false), "self-ref rejected");
            Assert(!QualityRecyclerMath.IsValidDisassembleRecipe(1121, new[] { 1120 }, new[] { 1 },
                new[] { 1121 }, new[] { 1 }, true), "fractionate rejected");
            Assert(!QualityRecyclerMath.IsValidDisassembleRecipe(1114, new[] { 1116 }, new[] { 2 },
                new[] { 1114, 1120 }, new[] { 1, 2 }, false), "multi-output rejected");

            Assert(QualityRecyclerMath.RollDisassembleCount(4, 1, 1, _ => false) == 1,
                "4 ing / 1 res * 1 * 0.25 = exact 1");
            Assert(QualityRecyclerMath.RollDisassembleCount(8, 2, 3, _ => false) == 3,
                "8 ing / 2 res * 3 * 0.25 = exact 3");

            var rng = new Random(202701);
            int total = 0;
            const int trials = 100000;
            for (int i = 0; i < trials; i++)
            {
                total += QualityRecyclerMath.RollDisassembleCount(1, 1, 1, p => rng.NextDouble() < p);
            }
            double rate = (double)total / trials;
            Assert(rate > 0.24 && rate < 0.26, "25% rate out of tolerance: " + rate);

            // Queue enqueue / merge / consume / JSON round trip + legacy p/o compat
            QualityData.ClearAllRecyclers();
            QualityData.EnqueueRecyclerOutput(3, 55, 1101, 2, 7);
            QualityData.EnqueueRecyclerOutput(3, 55, 1101, 3, 7);
            RecyclerOutputItem head;
            Assert(QualityData.PeekRecyclerOutput(3, 55, out head) && head.Count == 5 && head.Quality == 7,
                "identical trailing output entries must merge");

            QualityData.EnqueueRecyclerOutput(3, 55, 1102, 1, 7);
            QualityData.AddRecyclerPoints(3, 55, 2);

            var sb = new StringBuilder("{\"buildings\":[]");
            Assert(QualityData.AppendRecyclersJson(sb, 3) == 1, "one recycler written");
            string json = sb.ToString() + "}";
            Assert(json.Contains("\"q\":[") && json.Contains("\"p\":2") && !json.Contains("\"o\":"),
                "recycler JSON keeps q and p, omits o: " + json);

            var doc = JsonLite.Parse(json) as Dictionary<string, object>;
            QualityData.ClearAllRecyclers();
            Assert(QualityData.ApplyRecyclersJson(3, doc) == 1, "restored 1 recycler");
            Assert(QualityData.GetRecyclerState(3, 55).Points == 2, "restored legacy points");
            Assert(QualityData.PeekRecyclerOutput(3, 55, out head) && head.ItemId == 1101 && head.Count == 5 && head.Quality == 7,
                "restored head output item");

            QualityData.ConsumeRecyclerOutput(3, 55, 4);
            Assert(QualityData.PeekRecyclerOutput(3, 55, out head) && head.Count == 1, "4 consumed, 1 left");
            QualityData.ConsumeRecyclerOutput(3, 55, 1);
            Assert(QualityData.PeekRecyclerOutput(3, 55, out head) && head.ItemId == 1102 && head.Count == 1,
                "advanced to second queued item");
            QualityData.ConsumeRecyclerOutput(3, 55, 1);
            Assert(!QualityData.HasRecyclerOutput(3, 55), "queue emptied");

            // Legacy p+o without q
            var legacy = JsonLite.Parse("{\"recyclers\":[{\"e\":9,\"p\":3,\"o\":4}]}") as Dictionary<string, object>;
            Assert(QualityData.ApplyRecyclersJson(4, legacy) == 1 && QualityData.GetRecyclerState(4, 9).Points == 3
                && !QualityData.HasRecyclerOutput(4, 9), "legacy p/o tolerated");
            QualityData.ClearAllRecyclers();
        }

        private static void CheckClassBonusesAndShieldAvg()
        {
            AssertNear(QualityMath.HalfCurveFactor(1f), 1f, 1e-5f, "half factor @ 1.0 = 1.0");
            AssertNear(QualityMath.HalfCurveFactor(2f), 1.5f, 1e-5f, "half factor @ 2.0 = 1.5");
            AssertNear(QualityMath.HalfCurveFactor(1.4f), 1.2f, 1e-5f, "half factor @ 1.4 = 1.2");

            AssertNear(QualityMath.VeinMiningRateFrom(1f, 2f), 0.5f, 1e-5f, "10-pt miner halves vein cost");
            AssertNear(QualityMath.VeinMiningRateFrom(0.5f, 1f), 0.5f, 1e-5f, "0-pt miner keeps vein cost");

            Assert(QualityMath.FuelEnergyDeduction(1000L, 2f) == 500L, "10-pt generator halves fuel burn");
            Assert(QualityMath.FuelEnergyDeduction(1L, 2f) == 1L, "minimum deduction is 1 when energy > 0");
            Assert(QualityMath.FuelEnergyDeduction(0L, 2f) == 0L, "0 energy stays 0");

            AssertNear(QualityMath.GammaLensSaveChance(1f), 0f, 1e-4f, "0-pt lens save = 0%");
            AssertNear(QualityMath.GammaLensSaveChance(2f), 50f, 1e-4f, "10-pt lens save = 50%");

            // Shield bug fix: 1 ten-point + 19 zero-point generators -> avg = round(10/20) = 1 (NOT 10!)
            Assert(QualityMath.ShieldAverageQuality(10, 20) == 1, "1x10 + 19x0 = avg 1 (half-up 0.5)");
            Assert(QualityMath.ShieldAverageQuality(10, 100) == 0, "1x10 + 99x0 = avg 0");
            Assert(QualityMath.ShieldAverageQuality(200, 20) == 10, "20x10 = avg 10");
            Assert(QualityMath.ShieldAverageQuality(0, 5) == 0, "all 0 = avg 0");
            Assert(QualityMath.ShieldAverageQuality(10, 0) == 0, "0 generators = avg 0");
        }
    }
}
