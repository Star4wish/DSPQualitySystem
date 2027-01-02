using System;

namespace DSPQualitySystem
{
    /// <summary>
    /// v0.12.0 (task-16): pure helpers for the five "A class" quality bonuses. Every bonus reuses the
    /// shared curve table of <see cref="QualityMath.SpeedBonusFrom"/> (0/2.5/5/7.5/10/15/20/30/40/60/
    /// 100 %, 10 points = 2.00x); only the sprayer turns the same table into a bonus-point chance.
    /// No game references here so the offline tests exercise the exact same math.
    /// </summary>
    public static partial class QualityMath
    {
        /// <summary>
        /// Factor for a quality-driven extra bonus. Disabled or 0 points returns exactly 1f so the
        /// patched code path is a no-op and the vanilla value is preserved bit for bit.
        /// </summary>
        public static float FeatureFactorFrom(int points, bool enabled, bool curve, float percentPerPoint,
            float maxBonusPercent)
        {
            if (!enabled || points <= 0)
            {
                return 1f;
            }
            return SpeedFactorFor(points, curve, percentPerPoint, maxBonusPercent);
        }

        /// <summary>
        /// v0.12.0 sprayer: percent chance (0..100) for one quality point bonus, using the shared curve
        /// table. 0 points = 0 %, 10 points = 100 % (guaranteed +1 point per spray application).
        /// </summary>
        public static float SprayChancePercent(int points)
        {
            if (points <= 0)
            {
                return 0f;
            }
            double bonus = SpeedBonusFrom(points);
            if (bonus < 0.0)
            {
                return 0f;
            }
            if (bonus > 100.0)
            {
                return 100f;
            }
            return (float)bonus;
        }

        /// <summary>
        /// v0.12.0 sprayer: one spray application outcome. When the chance roll hits, the sprayed item
        /// gets one extra quality point (never above maxInc). The original sprayed value is returned
        /// unchanged for 0 points, a failed roll or an already maxed item; the input is never lowered.
        /// </summary>
        public static int SprayBonus(int sprayedInc, int points, Func<float, bool> rollPercent, int maxInc)
        {
            if (sprayedInc <= 0 || maxInc > 0 && sprayedInc >= maxInc)
            {
                return sprayedInc;
            }
            float chance = SprayChancePercent(points);
            if (chance <= 0f || rollPercent == null)
            {
                return sprayedInc;
            }
            if (!rollPercent(chance))
            {
                return sprayedInc;
            }
            return sprayedInc + 1;
        }

        /// <summary>
        /// v0.22.0 (§1 dynamic product slots): sum every produced[] slot, whatever the length.
        /// Extracted from P0_Assembler so the "6-product recipe" case is offline-testable.
        /// </summary>
        public static long ProducedTotal(int[] produced)
        {
            if (produced == null)
            {
                return 0;
            }
            long sum = 0;
            for (int i = 0; i < produced.Length; i++)
            {
                if (produced[i] > 0)
                {
                    sum += produced[i];
                }
            }
            return sum;
        }

        /// <summary>
        /// v0.22.0 (Q-M1): clamp an int before a conv.u1 byte narrowing. The miner injects
        /// level*count (max 10*4=40 today) and the sprayer injects stack*inc; a modded stack could
        /// exceed 255, and conv.u1 would wrap it modulo 256 into a tiny inc.
        /// </summary>
        public static int ClampByte(int value)
        {
            if (value < 0)
            {
                return 0;
            }
            return value > 255 ? 255 : value;
        }

        /// <summary>
        /// v0.22.0 (Q-C6): whole-stack spray bonus. <paramref name="sprayedInc"/> is the vanilla
        /// stack total (itemCount * ability), <paramref name="stack"/> the number of items in that
        /// cargo. One successful roll adds one point PER ITEM (+stack), capped at
        /// min(stack * maxPerItem, 255) because the result is narrowed to a byte by the caller.
        /// Points are never lowered.
        /// </summary>
        public static int SprayBonusStack(int sprayedInc, int stack, int points,
            Func<float, bool> rollPercent, int maxPerItem)
        {
            if (sprayedInc <= 0 || stack <= 0 || maxPerItem <= 0)
            {
                return sprayedInc;
            }
            int maxTotal = stack * maxPerItem;
            if (maxTotal > 255)
            {
                maxTotal = 255;
            }
            if (sprayedInc >= maxTotal)
            {
                return sprayedInc;
            }
            float chance = SprayChancePercent(points);
            if (chance <= 0f || rollPercent == null)
            {
                return sprayedInc;
            }
            if (!rollPercent(chance))
            {
                return sprayedInc;
            }
            int after = sprayedInc + stack;
            return after > maxTotal ? maxTotal : after;
        }

        /// <summary>
        /// Effective spray ability when a proliferator bottle itself carries quality points:
        /// Mk.I (1141 / base 1): 1..4, Mk.II (1142 / base 2): 2..6, Mk.III (1143 / base 4): 4..9.
        /// Result is clamped to [0, maxLevel].
        /// </summary>
        public static int EffectiveSprayAbility(int incItemId, int baseAbility, int catalystQuality, int maxLevel)
        {
            if (baseAbility <= 0)
            {
                return 0;
            }
            int q = ClampLevel(catalystQuality, IncPerItemMax);
            if (q <= 0)
            {
                return ClampLevel(baseAbility, maxLevel);
            }
            int bonus;
            if (incItemId == 1141 || baseAbility == 1)
            {
                bonus = (q * 3) / 10;
            }
            else if (incItemId == 1142 || baseAbility == 2)
            {
                bonus = (q * 4) / 10;
            }
            else
            {
                bonus = (q * 5) / 10;
            }
            return ClampLevel(baseAbility + bonus, maxLevel);
        }

        /// <summary>Half-up average quality (0..10) stored in a sprayer's catalyst tank.</summary>
        public static int CatalystTankAvgQuality(long qualitySum, int uses)
        {
            if (uses <= 0 || qualitySum <= 0)
            {
                return 0;
            }
            long avg = (qualitySum + (uses >> 1)) / uses;
            if (avg < 0)
            {
                return 0;
            }
            return avg > IncPerItemMax ? IncPerItemMax : (int)avg;
        }

        /// <summary>Half-strength multiplier: 1 + (factor - 1) * 0.5 (10 pts = 1.50x).</summary>
        public static float HalfCurveFactor(float factor)
        {
            if (factor <= 1f || float.IsNaN(factor) || float.IsInfinity(factor))
            {
                return 1f;
            }
            return 1f + (factor - 1f) * 0.5f;
        }

        /// <summary>Vein depletion rate reduced by the building's quality factor (10 pts = 50% consumption).</summary>
        public static float VeinMiningRateFrom(float miningRate, float factor)
        {
            if (miningRate <= 0f || factor <= 1f || float.IsNaN(factor))
            {
                return miningRate;
            }
            return miningRate / factor;
        }

        /// <summary>Fuel energy deduction reduced by thermal efficiency factor (10 pts = 2.00x efficiency).</summary>
        public static long FuelEnergyDeduction(long energy, float factor)
        {
            if (energy <= 0L)
            {
                return 0L;
            }
            if (factor <= 1f || float.IsNaN(factor))
            {
                return energy;
            }
            long reduced = (long)(energy / (double)factor);
            return reduced < 1L ? 1L : reduced;
        }

        /// <summary>Probability (%) that a ray receiver skips consuming 1 catalystPoint tick (10 pts = 50%).</summary>
        public static float GammaLensSaveChance(float factor)
        {
            if (factor <= 1f || float.IsNaN(factor))
            {
                return 0f;
            }
            return ClampPercent((float)((1.0 - 1.0 / factor) * 100.0));
        }

        /// <summary>Half-up average quality across ALL active planetary shield generators (0-point included).</summary>
        public static int ShieldAverageQuality(int qualitySum, int totalGenerators)
        {
            if (totalGenerators <= 0 || qualitySum <= 0)
            {
                return 0;
            }
            return ClampLevel((qualitySum + (totalGenerators >> 1)) / totalGenerators, IncPerItemMax);
        }
    }
}
