using System;

namespace DSPQualitySystem
{
    /// <summary>
    /// v0.22.0 (§3.3a): spray uses granted by one catalyst item (Mk.I / Mk.II / Mk.III).
    /// The original mod hard-coded 1/1/1 (60x vanilla consumption on Mk.III), which starved long
    /// production chains and PyPort. The three presets are exactly the ones agreed in the plan:
    ///   vanilla  = 12 / 24 / 60  (identical to the base game)
    ///   balanced =  4 /  8 / 16  (default: scarcity without killing the line)
    ///   hardcore =  1 /  1 /  1  (the old behaviour)
    /// Game-free so the offline tests pin the table.
    /// </summary>
    public static class QualitySprayPreset
    {
        public const string Vanilla = "vanilla";
        public const string Balanced = "balanced";
        public const string Hardcore = "hardcore";
        public const string Default = Balanced;

        private static readonly int[] VanillaUses = { 12, 24, 60 };
        private static readonly int[] BalancedUses = { 4, 8, 16 };
        private static readonly int[] HardcoreUses = { 1, 1, 1 };

        public const int SprayItemMk1 = 1141;
        public const int SprayItemMk2 = 1142;
        public const int SprayItemMk3 = 1143;

        /// <summary>Normalize a config string; unknown/empty values fall back to the default.</summary>
        public static string Normalize(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return Default;
            }
            string s = value.Trim().ToLowerInvariant();
            if (s == Vanilla || s == Balanced || s == Hardcore)
            {
                return s;
            }
            return Default;
        }

        /// <summary>Spray uses per catalyst item (1141/1142/1143); 0 for any other item.</summary>
        public static int UsesOf(string preset, int itemId)
        {
            int index = itemId == SprayItemMk1 ? 0 : itemId == SprayItemMk2 ? 1 : itemId == SprayItemMk3 ? 2 : -1;
            if (index < 0)
            {
                return 0;
            }
            return Table(preset)[index];
        }

        /// <summary>All three values in Mk.I/Mk.II/Mk.III order.</summary>
        public static int[] UsesTable(string preset)
        {
            int[] source = Table(preset);
            return (int[])source.Clone();
        }

        private static int[] Table(string preset)
        {
            string s = Normalize(preset);
            if (s == Vanilla)
            {
                return VanillaUses;
            }
            if (s == Hardcore)
            {
                return HardcoreUses;
            }
            return BalancedUses;
        }
    }
}
