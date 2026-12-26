using System;

namespace DSPQualitySystem
{
    /// <summary>
    /// v0.11.2 (task-13 A): the shared per-point bonus curve. Split out of QualityMath.cs so the
    /// main math file stays under the project file-size convention.
    ///
    /// Point  0    1    2     3     4     5     6     7     8     9     10
    /// Bonus  0  2.5  5.0   7.5  10.0  15.0  20.0  30.0  40.0  60.0  100.0  (percent)
    /// So 10 points = x2.00 speed / charge cap, and the shape starts nearly flat, climbs in the
    /// middle and pays off hard at the top (matches the user's requested curve).
    /// </summary>
    public static partial class QualityMath
    {
        public const int CurveMaxPoints = 10;

        /// <summary>Classic exponential-ish curve shipped up to v0.21.0.</summary>
        private static readonly double[] CurveBonusPercent =
        {
            0.0, 2.5, 5.0, 7.5, 10.0, 15.0, 20.0, 30.0, 40.0, 60.0, 100.0
        };

        /// <summary>
        /// v0.22.0 (§3.3b) smooth curve: 0/5/10/15/22/30/40/52/65/80/100 %. The early/mid game
        /// (1-6 points) is stronger than the classic curve while the last step still dominates.
        /// </summary>
        private static readonly double[] SmoothBonusPercent =
        {
            0.0, 5.0, 10.0, 15.0, 22.0, 30.0, 40.0, 52.0, 65.0, 80.0, 100.0
        };

        /// <summary>
        /// Selected curve. QualityConfig.Init sets this from the qualityCurve option (default
        /// "smooth"); the default here matches that shipped default so an early call (or an
        /// offline test that does not link QualityConfig) gets the same numbers.
        /// </summary>
        public static bool UseSmoothCurve = true;

        /// <summary>v0.11.2: cumulative bonus percent for a building level under the active curve.</summary>
        public static double SpeedBonusFrom(int points)
        {
            return SpeedBonusFrom(points, UseSmoothCurve);
        }

        /// <summary>v0.22.0: explicit curve selection (true = smooth, false = classic).</summary>
        public static double SpeedBonusFrom(int points, bool smooth)
        {
            if (points <= 0)
            {
                return 0.0;
            }
            double[] table = smooth ? SmoothBonusPercent : CurveBonusPercent;
            if (points >= CurveMaxPoints)
            {
                return table[CurveMaxPoints];
            }
            return table[points];
        }

        /// <summary>v0.22.0: a copy of the active percent table, for diagnostics and tests.</summary>
        public static double[] BonusCurveTable(bool smooth)
        {
            return (double[])(smooth ? SmoothBonusPercent : CurveBonusPercent).Clone();
        }

        /// <summary>
        /// v0.18.0 (issue 2): the building upgrade chance now rides the very same per-point curve as
        /// the speed / charge / power / lab / turret bonuses instead of the old flat 1.5% per point
        /// line. So the chance fed into each upgrade roll becomes
        ///   points 1..10 -> 2.5 / 5 / 7.5 / 10 / 15 / 20 / 30 / 40 / 60 / 100  (percent)
        /// Only the chance changes: the roll count structure (a second roll above 6 points, the
        /// deterministic +2 at 10 points, the single roll for the fractionator) is untouched, so the
        /// random stream shape stays the one the v0.11.1 spec describes.
        /// </summary>
        public static float UpgradeCurveChance(int buildingInc)
        {
            double bonus = SpeedBonusFrom(buildingInc);
            return bonus <= 0.0 ? 0f : ClampPercent((float)bonus);
        }

        /// <summary>
        /// v0.11.2: factor used by speed stage 1 and charge stage 2a. curve=true uses the shared
        /// per-point table above; curve=false keeps the legacy linear formula for A/B comparison.
        /// Returns exactly 1f when no bonus applies.
        /// </summary>
        public static float SpeedFactorFor(int buildingInc, bool curve, float percentPerPoint,
            float maxBonusPercent)
        {
            if (curve)
            {
                double bonus = SpeedBonusFrom(buildingInc);
                return bonus <= 0.0 ? 1f : (float)(1.0 + bonus / 100.0);
            }
            return SpeedFactor(buildingInc, percentPerPoint, maxBonusPercent);
        }
    }
}