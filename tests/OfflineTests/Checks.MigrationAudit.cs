using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DSPQualitySystem.Save;

namespace DSPQualitySystem.OfflineTests
{
    /// <summary>
    /// v0.21.0: offline migration audit. Verifies the DSPCore 0.3.0 adoption at the source,
    /// project, manifest and (when built) PE-metadata level, without launching the game.
    /// </summary>
    internal static partial class Program
    {
        private const string ExpectedDspCoreSha256 =
            "6C438A3042DDC9305547763DA9E377075DAE1778BCDDBA18CB132896E8CF906E";

        private static void CheckMigrationBindingsAudit()
        {
            string root = MigrationRepoRoot();
            Assert(root != null, "migration audit: cannot locate DSPQualitySystem.csproj above the test binary");

            string plugin = MigrationRead(root, "Plugin.cs");
            Assert(plugin.Contains("[BepInDependency(DSPCorePlugin.PluginGuid)]"),
                "migration audit: Plugin must depend on DSPCorePlugin.PluginGuid");
            Assert(plugin.Contains("DspCore.Bind(this)"),
                "migration audit: Plugin.Awake must bind via DspCore.Bind(this)");
            Assert(plugin.Contains("Mod.SetDisplayName(") && plugin.Contains("Mod.SetCompetitiveUploadBlocked()"),
                "migration audit: mod display name and competitive-upload policy must go through ModContext");
            Assert(plugin.Contains("DspCoreCompat.RegisterSave(")
                && plugin.Contains("QualitySave.ImportSidecar")
                && plugin.Contains("QualitySave.ExportSidecar")
                && plugin.Contains("QualitySave.IntoOtherSave"),
                "migration audit: save adapter must be registered through DspCoreCompat.RegisterSave");
            string compat = MigrationRead(root, "DspCoreCompat.cs");
            Assert(compat.Contains("typeof(ModContext).GetProperty(\"Save\"")
                && compat.Contains("\"Register\"")
                && compat.Contains("typeof(ModExtensions)")
                && compat.Contains("\"Save\"")
                && compat.Contains("\"IntoOtherSave\""),
                "migration audit: DspCoreCompat must support both ModContext.Save.Register and ModExtensions.Save");
            Assert(plugin.Contains("Lifecycle.OnUpdate(Tick)") && plugin.Contains("Lifecycle.OnDestroyed(OnDestroyed)"),
                "migration audit: tick and teardown must use DSPCore Lifecycle");
            Assert(!plugin.Contains("private void Update()"),
                "migration audit: MonoBehaviour.Update must be replaced by Lifecycle.OnUpdate");
            Assert(File.Exists(Path.Combine(root, "Patches", "PatchRegistry.cs")),
                "migration audit: patch installation must live in Patches/PatchRegistry.cs");

            string patchRegistry = MigrationRead(root, "Patches/PatchRegistry.cs");
            Assert(patchRegistry.Contains("mod.Patch(") && patchRegistry.Contains("Plugin.GUID + \":game-hooks\""),
                "migration audit: PatchRegistry must register the Harmony install through ModContext.Patch");
            Assert(patchRegistry.Contains("harmony.PatchAll(typeof(Plugin).Assembly)"),
                "migration audit: game-level Harmony patches must still be installed");
            Assert(patchRegistry.Contains("P5_TenPointHalo.Install(host)"),
                "migration audit: halo install must stay wired after the patch migration");

            string qualitySave = MigrationRead(root, "Save/QualitySave.cs");
            Assert(qualitySave.Contains("public static void ExportSidecar(BinaryWriter writer)")
                && qualitySave.Contains("public static void ImportSidecar(BinaryReader reader)")
                && qualitySave.Contains("public static void IntoOtherSave()"),
                "migration audit: QualitySave must expose the three DSPCore save callbacks");
            Assert(qualitySave.Contains("QualitySidecarCodec.Write(writer, json)")
                && qualitySave.Contains("QualitySidecarCodec.TryRead(reader, out json, out reason)"),
                "migration audit: sidecar callbacks must use the tested frame codec");
            Assert(!qualitySave.Contains("SaveEmbedded") && !qualitySave.Contains("ReadEmbedded")
                && !qualitySave.Contains("LoadLegacy") && !qualitySave.Contains("Paths.ConfigPath")
                && !qualitySave.Contains("QualityBlobCodec"),
                "migration audit: old .dsv trailer / BepInEx sidecar code must be gone");
            Assert(!File.Exists(Path.Combine(root, "Save", "QualityBlobCodec.cs"))
                && !File.Exists(Path.Combine(root, "Patches", "P1_SaveHooks.cs")),
                "migration audit: retired trailer codec and GameData.Export/Import hooks must be deleted");

            string halo = MigrationRead(root, "Patches/P5_TenPointHalo.cs");
            Assert(halo.Contains("public static void Shutdown()"),
                "migration audit: halo HUD must expose lifecycle teardown");

            // No production .cs file may reference old framework namespaces or the retired codec.
            var csFiles = new List<string>();
            foreach (string path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative = path.Substring(root.Length + 1).Replace('\\', '/');
                if (relative.StartsWith("tests/", StringComparison.Ordinal)
                    || relative.StartsWith("bin/", StringComparison.Ordinal)
                    || relative.StartsWith("obj/", StringComparison.Ordinal)
                    || relative.Contains("/bin/") || relative.Contains("/obj/"))
                {
                    continue;
                }
                csFiles.Add(relative);
                string text = File.ReadAllText(path, Encoding.UTF8);
                Assert(!text.Contains("using CommonAPI") && !text.Contains("using LDBTool"),
                    "migration audit: production source must not use CommonAPI/LDBTool: " + relative);
                Assert(!text.Contains("QualityBlobCodec") && !text.Contains("GameData_Export_EmbedQuality")
                    && !text.Contains("GameData_Import_ReadQuality"),
                    "migration audit: retired save trailer hooks must not remain: " + relative);
            }
            Assert(csFiles.Count > 40, "migration audit: production source enumeration seems incomplete: " + csFiles.Count);
        }

        private static void CheckMigrationConfigAudit()
        {
            string root = MigrationRepoRoot();
            string config = MigrationRead(root, "QualityConfig.cs");
            string localization = MigrationRead(root, "QualityLocalization.cs");

            Assert(config.Contains("using DSPCore;"), "migration audit: QualityConfig must use DSPCore");
            Assert(config.Contains("mod.OptionsSection(Section).ShowInSettings()"),
                "migration audit: the [quality] section must be an OptionsSection exposed on the Mod settings page");
            Assert(!config.Contains("cfg.Bind(") && !config.Contains(".BoxedValue") && !config.Contains("FindEntry("),
                "migration audit: QualityConfig must not hand-bind BepInEx ConfigEntry values");
            Assert(MigrationRead(root, "Patches/P6_ItemQualityBadges.cs").Contains("QualityConfig.ItemQualityBadges.OnChanged(OnSettingChanged)"),
                "migration audit: badge toggle must subscribe to DSPCore OptionEntry.Changed");

            int present = 0;
            for (int i = 0; i < QualityConfigText.PlayerEntries.Length; i++)
            {
                QualityConfigText.CfgEntry entry = QualityConfigText.PlayerEntries[i];
                string kind;
                string literal;
                if (entry.TypeName == "Boolean")
                {
                    kind = "Bool";
                    literal = entry.DefaultText;
                }
                else if (entry.TypeName == "Int32")
                {
                    kind = "Int";
                    literal = entry.DefaultText;
                }
                else if (entry.TypeName == "Single")
                {
                    kind = "Float";
                    literal = entry.DefaultText + "f";
                }
                else if (entry.TypeName == "String")
                {
                    kind = "String";
                    literal = "\"" + entry.DefaultText + "\"";
                }
                else
                {
                    Assert(false, "migration audit: unknown cfg type " + entry.TypeName);
                    continue;
                }

                string expected = "Present(quality.Bind" + kind + "(\"" + entry.Key + "\", " + literal + ",";
                Assert(config.Contains(expected),
                    "migration audit: option binding/default must stay literal and preserved: " + expected);
                Assert(localization.Contains("Option(mod, \"" + entry.Key + "\""),
                    "migration audit: missing DSPCore localization registration for option: " + entry.Key);
            }

            foreach (string line in config.Split('\n'))
            {
                if (line.Contains("Present(quality.Bind"))
                {
                    present++;
                }
            }
            Assert(present == 20, "migration audit: expected 20 DSPCore option bindings, got " + present);
            Assert(QualityConfigText.PlayerEntries.Length == 20,
                "migration audit: player cfg must keep exactly 20 entries (16 + spray/curve/consume x4)");
            Assert(localization.Contains("mod.Localization.SetText(TitleKey, \"zh-CN\"") && localization.Contains("mod.Localization.SetText(TitleKey, \"en-US\""),
                "migration audit: mod title must be registered in both zh-CN and en-US via ModContext.Text");
            Assert(localization.Contains("mod.Localization.SetDefaultLanguage(\"zh-CN\")"),
                "migration audit: localization default language must be registered through DSPCore");
            Assert(localization.Contains("OptionNameKey") && localization.Contains("OptionTipKey")
                && config.Contains("entry.DisplayName(QualityLocalization.OptionNameKey(key))")
                && config.Contains(".Tooltip(QualityLocalization.OptionTipKey(key))")
                && config.Contains(".ShowInSettings();"),
                "migration audit: option labels/tooltips must use DSPCore localization keys");
        }

        private static void CheckMigrationPackagingAudit()
        {
            string root = MigrationRepoRoot();
            string csproj = MigrationRead(root, "DSPQualitySystem.csproj");
            Assert(csproj.Contains("<Version>0.24.0</Version>")
                && csproj.Contains("<AssemblyVersion>0.24.0.0</AssemblyVersion>"),
                "migration audit: csproj version must be 0.24.0");
            Assert(csproj.Contains("<Reference Include=\"DSPCore\">")
                && csproj.Contains("<HintPath>$(MSBuildThisFileDirectory)refs\\DSPCore.dll</HintPath>"),
                "migration audit: csproj must reference refs\\DSPCore.dll");
            string dspRef = MigrationBlock(csproj, "<Reference Include=\"DSPCore\">", "</Reference>");
            Assert(dspRef.Contains("<Private>false</Private>"),
                "migration audit: DSPCore reference must be Private=false (never copied/packaged)");
            string bepRef = MigrationBlock(csproj, "<Reference Include=\"BepInEx\">", "</Reference>");
            string harmRef = MigrationBlock(csproj, "<Reference Include=\"0Harmony\">", "</Reference>");
            Assert(bepRef.Contains("BepInEx\\core\\BepInEx.dll") && bepRef.Contains("<Private>false</Private>"),
                "migration audit: BepInEx 5.4.17 runtime reference must come from GameDir with Private=false");
            Assert(harmRef.Contains("BepInEx\\core\\0Harmony.dll") && harmRef.Contains("<Private>false</Private>"),
                "migration audit: 0Harmony runtime reference must come from GameDir with Private=false");
            Assert(!csproj.Contains("Include=\"BepInEx.Core\""), "migration audit: old BepInEx.Core package must be removed");
            Assert(!csproj.Contains("CommonAPI") && !csproj.Contains("LDBTool") && !csproj.Contains("DSPModSave")
                && !csproj.Contains("HarmonyX"),
                "migration audit: csproj must not mention CommonAPI/LDBTool/DSPModSave/HarmonyX");

            string refDll = Path.Combine(root, "refs", "DSPCore.dll");
            Assert(File.Exists(refDll), "migration audit: dev reference refs\\DSPCore.dll must exist");
            byte[] refBytes = File.ReadAllBytes(refDll);
            Assert(refBytes.Length == 1835520, "migration audit: refs\\DSPCore.dll size must be the official 1835520 bytes");
            string hash;
            using (SHA256 sha = SHA256.Create())
            {
                hash = BitConverter.ToString(sha.ComputeHash(refBytes)).Replace("-", "");
            }
            Assert(string.Equals(hash, ExpectedDspCoreSha256, StringComparison.Ordinal),
                "migration audit: refs\\DSPCore.dll must be the official DSPCore 0.3.0 DLL, got " + hash);

            string plugin = MigrationRead(root, "Plugin.cs");
            Assert(plugin.Contains("VERSION = \"0.24.0\""), "migration audit: Plugin.VERSION must be 0.24.0");
            string manifest = MigrationRead(root, "tools/r2/manifest.template.json");
            Assert(manifest.Contains("\"DSPModding-DSPCore-0.3.0\"")
                && manifest.Contains("\"xiaoye97-BepInEx-5.4.17\""),
                "migration audit: r2 manifest must depend on BepInEx 5.4.17 and DSPCore 0.3.0");
            Assert(!manifest.Contains("CommonAPI") && !manifest.Contains("LDBTool") && !manifest.Contains("DSPModSave"),
                "migration audit: r2 manifest must not list old frameworks");
            Assert(manifest.Contains("\"version_number\": \"{{VERSION}}\""),
                "migration audit: r2 manifest must keep the version placeholder");

            string dll = Path.Combine(root, "bin", "Release", "DSPQualitySystem.dll");
            if (!File.Exists(dll))
            {
                Console.WriteLine("[AUDIT] bin\\Release\\DSPQualitySystem.dll not built yet; skipping PE metadata check.");
                return;
            }

            var refs = new List<string>();
            Version version;
            using (FileStream fs = File.OpenRead(dll))
            using (var pe = new PEReader(fs))
            {
                Assert(pe.HasMetadata, "migration audit: built DLL must contain CLI metadata");
                MetadataReader md = pe.GetMetadataReader();
                version = md.GetAssemblyDefinition().Version;
                foreach (AssemblyReferenceHandle handle in md.AssemblyReferences)
                {
                    refs.Add(md.GetString(md.GetAssemblyReference(handle).Name));
                }
            }
            Assert(version != null && version.Major == 0 && version.Minor == 24,
                "migration audit: built DLL version must be 0.24.x, got " + version);
            Assert(refs.Contains("DSPCore"), "migration audit: built DLL must reference DSPCore");
            Assert(!refs.Exists(n => n.IndexOf("CommonAPI", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("LDBTool", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("DSPModSave", StringComparison.OrdinalIgnoreCase) >= 0),
                "migration audit: built DLL must not reference CommonAPI/LDBTool/DSPModSave");
            Assert(!refs.Exists(n => string.Equals(n, "DSPCore.Preloader", StringComparison.OrdinalIgnoreCase)),
                "migration audit: plugin must not reference DSPCore.Preloader");
            Console.WriteLine("[AUDIT] built DLL refs: " + string.Join(", ", refs.ToArray()));

            string binDir = Path.GetDirectoryName(dll);
            string[] forbiddenOutputs = { "DSPCore.dll", "DSPCore.Preloader.dll", "BepInEx.dll", "0Harmony.dll" };
            for (int i = 0; i < forbiddenOutputs.Length; i++)
            {
                Assert(!File.Exists(Path.Combine(binDir, forbiddenOutputs[i])),
                    "migration audit: " + forbiddenOutputs[i] + " must not be copied into bin\\Release (Private=false)");
            }
        }

        // ------------------------------------------------------------------ helpers

        private static string MigrationRepoRoot()
        {
            string[] starts = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            for (int s = 0; s < starts.Length; s++)
            {
                if (string.IsNullOrEmpty(starts[s]))
                {
                    continue;
                }
                DirectoryInfo dir = new DirectoryInfo(starts[s]);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "DSPQualitySystem.csproj")))
                    {
                        return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }
            return null;
        }

        private static string MigrationRead(string root, string relativePath)
        {
            string path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert(File.Exists(path), "migration audit: missing file " + relativePath);
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static string MigrationBlock(string text, string startMarker, string endMarker)
        {
            int start = text.IndexOf(startMarker, StringComparison.Ordinal);
            if (start < 0)
            {
                return string.Empty;
            }
            int end = text.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
            return end < 0 ? string.Empty : text.Substring(start, end - start + endMarker.Length);
        }
    }
}
