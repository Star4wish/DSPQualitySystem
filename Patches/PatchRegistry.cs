using System;
using System.Reflection;
using DSPCore;
using HarmonyLib;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// v0.21.0: game-level Harmony patches stay (DSPCore has no equivalent for rewriting the
    /// quality math hooks), but the assembly is installed through DSPCore's conditional patch
    /// platform so the boot order, patch inventory and per-feature diagnostics are owned by
    /// ModContext.Patch. The apply callback runs immediately because DSPCore's runtime is already
    /// initialized when this plugin loads (BepInDependency on DSPCorePlugin.PluginGuid).
    /// </summary>
    internal static class PatchRegistry
    {
        internal static void InstallAll(ModContext mod, Harmony harmony, UnityEngine.GameObject host)
        {
            mod.Patch(
                id: Plugin.GUID + ":game-hooks",
                apply: () => InstallGameHooks(harmony, host),
                p => p.Description = "DSP Quality System 游戏级 Harmony 补丁（品质数表 / 生产采集 / 建造 / 过滤 / 视觉）");
        }

        private static void InstallGameHooks(Harmony harmony, UnityEngine.GameObject host)
        {
            var log = Plugin.Log;
            try
            {
                harmony.PatchAll(typeof(Plugin).Assembly);
                int patched = 0;
                var names = new System.Text.StringBuilder();
                foreach (MethodBase method in harmony.GetPatchedMethods())
                {
                    patched++;
                    if (names.Length > 0)
                    {
                        names.Append(", ");
                    }
                    names.Append(method.DeclaringType == null ? "?" : method.DeclaringType.Name)
                        .Append('.').Append(method.Name);
                }
                if (log != null)
                {
                    log.LogInfo("[QSystem] Harmony PatchAll OK, harmony=" + typeof(Harmony).Assembly.GetName().Version
                        + " patchedMethods=" + patched);
                    log.LogInfo("[QSystem] patched: " + names);
                }

                // P3 stage 1: register the speed Prefixes manually so a binding failure on the
                // older runtime HarmonyX can be isolated instead of aborting the whole PatchAll.
                Patches.P3_Speed.Apply(harmony);
                LogInfo(log, "[QSystem][speed] " + Patches.P3_Speed.Describe());

                // P3 stage 2a (v0.11.0): charge-cap postfix on StationComponent.SetPCState (the old
                // power prefix was retired); same per-target isolation, shapes validated first.
                Patches.P3_StationCharge.Apply(harmony);
                LogInfo(log, "[QSystem][charge] " + Patches.P3_StationCharge.Describe());

                // P3 stage 2d: dismantled buildings refund their quality points as inc on the
                // returned item (manual registration keeps the count above unchanged).
                Patches.P3_Dismantle.Apply(harmony);
                LogInfo(log, "[QSystem][dismantle] " + Patches.P3_Dismantle.Describe());

                // P4: keep building items with different quality points in separate backpack grids
                // (manual registration; the vanilla merge is the fallback on any failure).
                Patches.P4_Isolation.Apply(harmony);
                LogInfo(log, "[QSystem][isolation] " + Patches.P4_Isolation.Describe());

                // v0.11.5: generic preference - hand build and blueprint paste consume the highest
                // quality building item first; the placed building inherits that item's points.
                // (v0.15.0 removed the separate blueprint-carried-quality hook that used to run
                // before this one.)
                Patches.P4_ConsumePriority.Apply(harmony);
                LogInfo(log, "[QSystem][consume] " + Patches.P4_ConsumePriority.Describe());

                // v0.20.0 (issue 1): the battlefield analysis base keeps its own build/repair drone
                // target cache; vanilla PreLaunchDrone indexes prebuildPool with it unchecked. The
                // guard drops stale entries before the vanilla body runs (normal caches untouched).
                Patches.P1_ConstructionGuard.Apply(harmony);
                LogInfo(log, "[QSystem][construction] " + Patches.P1_ConstructionGuard.Describe());

                // v0.18.0 (issue 4): a white ghost pre-build that was placed before its materials
                // existed now inherits the points of the items the construction module pays for it
                // later (vanilla drops that TakeTailItems inc). Registered right after the consume
                // layer, which it guards with PayWindowActive.
                Patches.P1_DeferredPay.Apply(harmony);
                LogInfo(log, "[QSystem][deferred] " + Patches.P1_DeferredPay.Describe());

                // v0.20.0 (issue 3): gas-giant orbital collectors wrote storage[].count only; the
                // station storage inc gets the rolled quality of the collected items.
                Patches.StationComponent_UpdateCollection_OutputInc.ResetState();
                LogInfo(log, "[QSystem][collector] " + Patches.StationComponent_UpdateCollection_OutputInc.Describe());

                // v0.20.0 (issue 2): OrbitalRing's own production buildings drain produced[] into
                // its shared/elevator storage without points; installed only when the mod is loaded.
                Patches.P8_OrbitalRingCompat.Apply(harmony);
                LogInfo(log, "[QSystem][orbitalring] " + Patches.P8_OrbitalRingCompat.Describe());

                // v0.12.0 (task-16): the five "A class" facility bonuses. Every switch is independent
                // and a disabled switch means the patch is never registered at all, so the vanilla
                // code path stays untouched (byte-identical) instead of merely multiplying by 1.
                Patches.P5_LabSpeed.Apply(harmony);
                LogInfo(log, "[QSystem][lab] " + Patches.P5_LabSpeed.Describe());
                Patches.P5_TurretFireRate.Apply(harmony);
                LogInfo(log, "[QSystem][turret] " + Patches.P5_TurretFireRate.Describe());
                Patches.P5_PowerGen.Apply(harmony);
                LogInfo(log, "[QSystem][powergen] " + Patches.P5_PowerGen.Describe());
                // v0.18.0 (issue 1b): power node buildings (tesla / wireless tower / substation) scale
                // their connect distance and cover radius with the same per-point curve.
                Patches.P5_PowerRange.Apply(harmony);
                LogInfo(log, "[QSystem][powerrange] " + Patches.P5_PowerRange.Describe());
                Patches.P5_Launcher.Apply(harmony);
                LogInfo(log, "[QSystem][launcher] " + Patches.P5_Launcher.Describe());

                // Blind-spot fix #1: matrix synthesis mode on research labs.
                Patches.P0_LabAssemble.Apply(harmony);
                LogInfo(log, "[QSystem][labassemble] " + Patches.P0_LabAssemble.Describe());

                // Differentiated building-class bonuses (station speed/carry, exchanger, battle base).
                Patches.P9_ClassBonuses.Apply(harmony);
                LogInfo(log, "[QSystem][classbonus] " + Patches.P9_ClassBonuses.Describe());

                // Scheme 1: proliferator bottle quality raises effective spray ability.
                // Must be registered BEFORE P5_Sprayer so the boosted incAbility is active during spray.
                Patches.P6_SprayerCatalyst.Apply(harmony);
                LogInfo(log, "[QSystem][spraycat] " + Patches.P6_SprayerCatalyst.Describe());

                Patches.P5_Sprayer.Apply(harmony);
                LogInfo(log, "[QSystem][sprayer] " + Patches.P5_Sprayer.Describe());

                // v0.13.0 (task-17 / C-1): storage containers gain extra usable grids from the
                // building's quality points. The extra grids only exist in memory; a save-shave
                // prefix keeps the vanilla container shape in the .dsv. Default off since v0.19.2.
                Patches.P4_StorageGrids.Apply(harmony);
                LogInfo(log, "[QSystem][storage] " + Patches.P4_StorageGrids.Describe());

                // v0.16.1 (C-2): per-output-port splitter quality filter. The rules are edited from
                // the filter area of the vanilla splitter window; with no rule the distribution loop
                // is the untouched vanilla one.
                Patches.P5_SplitterFilter.Apply(harmony);
                LogInfo(log, "[QSystem][splitterfilter] " + Patches.P5_SplitterFilter.Describe());
                // v0.17.0 (C-2 UI / C-3 UI): the per-port rule editor lives in the footer of the
                // vanilla item picker (opened by a splitter filter circle or a sorter filter button),
                // so nothing covers the splitter window any more.
                Patches.P5_QualityFilterPicker.Apply(harmony);
                LogInfo(log, "[QSystem][filterpicker] " + Patches.P5_QualityFilterPicker.Describe());

                // v0.16.1 (C-3): the same "item + minimum quality points" filter applied to sorters
                // (item part stays the vanilla InserterComponent.filter, only the threshold is ours).
                Patches.P5_SorterFilter.Apply(harmony);
                LogInfo(log, "[QSystem][sorterfilter] " + Patches.P5_SorterFilter.Describe());
                // v0.16.1 (C-3 UI): filter-button caption shows the threshold (Lead hotfix: same).
                Patches.P5_SorterFilterUi.Apply(harmony);
                LogInfo(log, "[QSystem][sorterfilter] " + Patches.P5_SorterFilterUi.Describe());

                // v0.19.2: keep the splitter per-port rules and the sorter minimum points inside
                // vanilla's "copy building settings" clipboard, so Shift-copy (and the panel copy
                // button) carries them to the new building.
                Patches.P6_FilterCopy.Apply(harmony);
                LogInfo(log, "[QSystem][filtercopy] " + Patches.P6_FilterCopy.Describe());

                // v0.14.0 (P6): per-item quality badges on item icons (player backpack, opened
                // storage containers, held-item tip). Pure display: nothing is saved; false = the
                // patch is not registered and no badge object is ever created.
                Patches.P6_ItemQualityBadges.Apply(harmony);
                LogInfo(log, "[QSystem][badges] " + Patches.P6_ItemQualityBadges.Describe());

                // (v0.19.0 tried a P6_DescPanel that scaled the vanilla building panel texts; it was
                // rolled back - the panel got visually messy and AssemblerUI already covers it.)

                // v0.19.0: one spray item = one spray use for all three proliferator marks
                // (vanilla Mk.I/II/III = 12/24/60 uses per item, read live from ItemProto.HpMax).
                // Old saves are folded on load so a legacy tank value never explodes.
                Patches.P6_SprayCount.Apply(harmony);
                LogInfo(log, "[QSystem][spraycount] " + Patches.P6_SprayCount.Describe());

                // (v0.19.1 tried to scale the number of spray uses one proliferator carries by the
                // quality points of that item; rolled back - it never matched what players see in
                // the tank and the flat "1 item = 1 spray" behaviour is the one that was asked for.)

                // v0.19.0 (quality recycler, design A): items carrying quality points are fed into
                // the proliferator input of a spray coater, are consumed there and their points are
                // poured into the tank as spray uses (4 points = 3 uses of a 3-point Mk.III item).
                // Vanilla spraying is untouched: harvested ticks simply skip the vanilla refill.
                Patches.P7_Recycler.Apply(harmony);
                LogInfo(log, "[QSystem][recycler] " + Patches.P7_Recycler.Describe());

                // v0.16.0 (Bug 2): keep the quality of the items consumed by the Shift+click
                // instant-build path (vanilla discards the TakeTailItems inc there).
                Patches.InstantBuildCapture.Apply(harmony);
                LogInfo(log, "[QSystem][build] " + Patches.InstantBuildCapture.Describe());

                // v0.11.9 (task-19): golden ring above max-quality buildings. Purely a HUD object
                // owned by the plugin; no building material or renderer is modified.
                // (v0.15.0 deleted the screen-space outline overlay that used to be installed here.)
                Patches.P5_TenPointHalo.Install(host);
                LogInfo(log, "[QSystem][halo] " + Patches.P5_TenPointHalo.Describe());
            }
            catch (Exception e)
            {
                ReportFailure("Harmony PatchAll / game hooks", e);
            }
        }

        internal static void ReportFailure(string context, Exception e)
        {
            try
            {
                var log = Plugin.Log;
                if (log != null)
                {
                    log.LogError("[QSystem] " + context + " failed: " + e);
                }
            }
            catch (Exception)
            {
                // logging must never mask the original failure
            }

            try
            {
                if (Plugin.Mod != null)
                {
                    Plugin.Mod.ReportException(e, new ErrorDiagnosticContext(context));
                }
            }
            catch (Exception)
            {
                // BepInEx log already carries the failure
            }
        }

        private static void LogInfo(BepInEx.Logging.ManualLogSource log, string message)
        {
            if (log != null)
            {
                log.LogInfo(message);
            }
        }
    }
}
