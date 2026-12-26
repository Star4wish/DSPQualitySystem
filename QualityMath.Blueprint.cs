using System;

namespace DSPQualitySystem
{
    /// <summary>
    /// Pure helpers for the "prefer the highest quality building item" consumption feature (v0.11.5).
    /// The building item that actually pays for a building decides its quality.
    ///
    /// v0.15.0: the blueprint-carried-quality experiment was removed, so the blueprint marker helper
    /// (<c>ShouldApplyBlueprintInc</c>) is gone. Only the generic consumption helpers below remain; they
    /// are game-independent and fully offline testable.
    /// </summary>
    public static partial class QualityMath
    {
        /// <summary>
        /// Points per item of a grid/stack; 0 for an empty or invalid stack.
        ///
        /// v0.17.1: this is also the one true conversion between a vanilla cargo/storage inc (the
        /// TOTAL point pool of the whole stack: merging stacks does inc += inc,
        /// Assembly-CSharp.cs:28583) and the per-item points every quality rule in this mod talks
        /// about. Belt rules must compare PerItemPoints(cargo.inc, cargo.stack) against their
        /// minimum, never the raw total - otherwise a cheap multi-piece stack carrying a few stray
        /// points passes any threshold.
        /// </summary>
        public static int PerItemPoints(int totalInc, int count)
        {
            if (count <= 0 || totalInc <= 0)
            {
                return 0;
            }
            return totalInc / count;
        }

        /// <summary>
        /// Index of the best matching grid: highest exact points per item (fractional levels are
        /// compared by cross-multiplication, not by truncated per-item points), ties -> lowest index.
        /// Returns -1 when nothing matches or the arrays are unusable.
        /// </summary>
        public static int ChooseBestMatchGrid(int[] itemIds, int[] counts, int[] incs, int itemId)
        {
            if (itemIds == null || counts == null || incs == null || itemId <= 0)
            {
                return -1;
            }
            int length = itemIds.Length;
            if (counts.Length < length)
            {
                length = counts.Length;
            }
            if (incs.Length < length)
            {
                length = incs.Length;
            }
            int best = -1;
            int bestInc = 0;
            int bestCount = 0;
            for (int i = 0; i < length; i++)
            {
                if (itemIds[i] != itemId || counts[i] <= 0)
                {
                    continue;
                }
                int inc = incs[i] < 0 ? 0 : incs[i];
                if (best < 0)
                {
                    best = i;
                    bestInc = inc;
                    bestCount = counts[i];
                    continue;
                }
                long candidate = (long)inc * bestCount;
                long current = (long)bestInc * counts[i];
                if (candidate > current)
                {
                    best = i;
                    bestInc = inc;
                    bestCount = counts[i];
                }
            }
            return best;
        }

        /// <summary>
        /// v0.22.0 (§3.3d): lowest per-item points matching grid (ties -> lowest index). Used by the
        /// "prefer low quality" consume mode.
        /// </summary>
        public static int ChooseLowestMatchGrid(int[] itemIds, int[] counts, int[] incs, int itemId)
        {
            if (itemIds == null || counts == null || incs == null || itemId <= 0)
            {
                return -1;
            }
            int length = itemIds.Length;
            if (counts.Length < length)
            {
                length = counts.Length;
            }
            if (incs.Length < length)
            {
                length = incs.Length;
            }
            int best = -1;
            int bestInc = 0;
            int bestCount = 0;
            for (int i = 0; i < length; i++)
            {
                if (itemIds[i] != itemId || counts[i] <= 0)
                {
                    continue;
                }
                int inc = incs[i] < 0 ? 0 : incs[i];
                if (best < 0)
                {
                    best = i;
                    bestInc = inc;
                    bestCount = counts[i];
                    continue;
                }
                long candidate = (long)inc * bestCount;
                long current = (long)bestInc * counts[i];
                if (candidate < current)
                {
                    best = i;
                    bestInc = inc;
                    bestCount = counts[i];
                }
            }
            return best;
        }

        /// <summary>
        /// v0.22.0 (§3.3d): a grid with ZERO quality points only. Used by the "only 0-point items"
        /// consume mode; a stack with any total inc (even a remainder that truncates to 0 per item)
        /// is rejected because the taken item could still carry points.
        /// </summary>
        public static int ChooseZeroMatchGrid(int[] itemIds, int[] counts, int[] incs, int itemId)
        {
            if (itemIds == null || counts == null || incs == null || itemId <= 0)
            {
                return -1;
            }
            int length = itemIds.Length;
            if (counts.Length < length)
            {
                length = counts.Length;
            }
            if (incs.Length < length)
            {
                length = incs.Length;
            }
            for (int i = 0; i < length; i++)
            {
                if (itemIds[i] == itemId && counts[i] > 0 && incs[i] <= 0)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// v0.22.0 (Q-C5 / §3.3d): consume exactly <paramref name="need"/> items of
        /// <paramref name="itemId"/> from the best grids according to <paramref name="mode"/>
        /// (0 = highest per-item points, 1 = lowest, 2 = only grids with zero points).
        /// Mutates counts/incs to the remaining state and returns the total number taken (0 when
        /// the grids cannot cover the request, in which case nothing is mutated). Per-grid taken
        /// amounts/points are written to outCounts/outIncs. This is the pure core of the
        /// instant-build pay path, so multi-grid conservation is offline-testable.
        /// </summary>
        public static int TakeBestGrids(int[] itemIds, int[] counts, int[] incs, int itemId, int need,
            int mode, int[] outCounts, int[] outIncs)
        {
            if (itemIds == null || counts == null || incs == null || outCounts == null
                || outIncs == null || itemId <= 0 || need <= 0)
            {
                return 0;
            }
            int length = itemIds.Length;
            if (counts.Length < length) length = counts.Length;
            if (incs.Length < length) length = incs.Length;
            if (outCounts.Length < length) length = outCounts.Length;
            if (outIncs.Length < length) length = outIncs.Length;
            for (int i = 0; i < length; i++)
            {
                outCounts[i] = 0;
                outIncs[i] = 0;
            }

            int available = 0;
            for (int i = 0; i < length; i++)
            {
                if (itemIds[i] != itemId || counts[i] <= 0)
                {
                    continue;
                }
                if (mode == 2 && incs[i] > 0)
                {
                    continue;
                }
                available += counts[i];
            }
            if (available < need)
            {
                return 0;
            }

            int remaining = need;
            int totalCount = 0;
            int totalInc = 0;
            for (int guard = 0; guard < length && remaining > 0; guard++)
            {
                int best = mode == 0 ? ChooseBestMatchGrid(itemIds, counts, incs, itemId)
                    : mode == 1 ? ChooseLowestMatchGrid(itemIds, counts, incs, itemId)
                    : ChooseZeroMatchGrid(itemIds, counts, incs, itemId);
                if (best < 0)
                {
                    break;
                }
                int take = remaining < counts[best] ? remaining : counts[best];
                int chunkInc = SplitInc(ref counts[best], ref incs[best], take);
                outCounts[best] = take;
                outIncs[best] = chunkInc;
                if (counts[best] <= 0)
                {
                    incs[best] = 0;
                }
                totalCount += take;
                totalInc += chunkInc;
                remaining -= take;
            }
            return totalCount == need ? totalCount : 0;
        }

        /// <summary>True when the backpack grid has strictly higher points per item than the hand stack.</summary>
        public static bool ShouldSwapHand(int handInc, int handCount, int bestInc, int bestCount)
        {
            if (handCount <= 0 || bestCount <= 0)
            {
                return false;
            }
            long hand = (long)(handInc < 0 ? 0 : handInc) * bestCount;
            long best = (long)(bestInc < 0 ? 0 : bestInc) * handCount;
            return best > hand;
        }

        /// <summary>v0.22.0 (§3.3d): true when the grid has strictly LOWER points per item than the hand.</summary>
        public static bool ShouldSwapHandToLower(int handInc, int handCount, int bestInc, int bestCount)
        {
            if (handCount <= 0 || bestCount <= 0)
            {
                return false;
            }
            long hand = (long)(handInc < 0 ? 0 : handInc) * bestCount;
            long best = (long)(bestInc < 0 ? 0 : bestInc) * handCount;
            return best < hand;
        }
    }
}