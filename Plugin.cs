using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using DSPCore;
using DSPQualitySystem.Save;
using HarmonyLib;

namespace DSPQualitySystem
{
    /// <summary>
    /// DSP Quality System entry point, migrated to DSPCore 0.2.0 (v0.21.0).
    ///
    /// Boot order is owned by DSPCore:
    ///   DspCore.Bind(this)            -> ModContext (GUID, ConfigFile, localization, save, patches)
    ///   Mod.SetDisplayName / Text     -> native mod settings page labels and tooltips
    ///   OptionsSection("quality")     -> 16 player switches in the original cfg section/defaults
    ///   Mod.Save(...)                 -> quality data in the DSPCore .dspcore sidecar
    ///   Mod.Patch(...)                -> game-level Harmony hooks under DSPCore patch tracking
    ///   Lifecycle.OnUpdate/OnDestroy  -> per-frame tick and teardown (no MonoBehaviour.Update)
    ///
    /// Gameplay math and the game-level Harmony patches are unchanged: DSPCore has no
    /// equivalent for rewriting the inc tables, assembler/miner/filter/dismantle hooks, UI badges
    /// or the golden halo. Those stay documented as game hooks, not old-framework dependencies.
    /// </summary>
    [BepInPlugin(GUID, "DSP Quality System", VERSION)]
    [BepInDependency(DSPCorePlugin.PluginGuid)]
    [BepInProcess("DSPGAME.exe")]
    public class Plugin : BaseUnityPlugin
    {
        public const string GUID = "dsp.qualitysystem";
        public const string VERSION = "0.24.0";

        internal static ManualLogSource Log;
        internal static ModContext Mod;
        internal static Harmony Harmony;

        private bool _startupReported;
        private int _pollTicks;

        private void Awake()
        {
            Log = Logger;

            try
            {
                Mod = DspCore.Bind(this);
                Mod.SetDisplayName(QualityLocalization.TitleKey);
                // Gameplay/balance-changing mod: keep local + platform achievements, block only
                // competitive galaxy/leaderboard uploads through DSPCore's achievement policy.
                Mod.SetCompetitiveUploadBlocked();
                QualityLocalization.Register(Mod);
                QualityConfig.Init(Mod);

                Log.LogInfo("[QSystem] === DSP Quality System v" + VERSION + " ===");
                Log.LogInfo("[QSystem] framework: DSPCore " + DspCore.Version + " (bound GUID=" + Mod.Guid
                    + ", config=" + (Mod.Config == null ? "<none>" : Mod.Config.ConfigFilePath) + ")");
                LogBuildInfo();
                LogConfig();

                // v0.9.0 rule announcement: one grep-able line so a live log proves which
                // upgrade rules this build runs (multi-roll miner + high-point extra upgrade).
                Log.LogInfo("[QSystem] rule: miner rolls = floor(points/2) + (lv>=8?1:0) + (lv>=10?1:0), cap=7;"
                    + " extra upgrade above=" + QualityConfig.ExtraUpgradeAboveClamped
                    + " guaranteed +2 at=" + QualityConfig.DoubleUpgradeAtClamped);
                // v0.15.0: the table rewrite is unconditional now (the old `enabled` key became an
                // internal constant, so there is no runtime toggle to listen to any more).
                Patches.P0_Tables.Apply("Awake");
            }
            catch (Exception e)
            {
                ReportStartupError("Awake (DSPCore bind/config/tables)", e);
            }

            try
            {
                // v0.21.0: quality persistence moves from the retired .dsv trailer to DSPCore's
                // sidecar save system. Export writes the same JSON document into this mod's block
                // of <save>.dspcore; Import restores it in CoreLoadOrder.Postload; IntoOtherSave
                // clears in-memory/runtime quality state on a new game, a foreign save or a
                // missing/corrupt block.
                // [临时兼容项目 — 待回滚] DSPCore 开发者尚未将最新 0.3.0 (ModContext.Save.Register)
                // 上传至 R2；此处临时走 DspCoreCompat 双 ABI 兼容 R2 版 ModExtensions.Save。
                // 待 R2 DSPCore 更新后应删除 DspCoreCompat.cs 并恢复直接调用 Mod.Save.Register(...)。
                DspCoreCompat.RegisterSave(
                    Mod,
                    QualitySave.ImportSidecar,
                    QualitySave.ExportSidecar,
                    QualitySave.IntoOtherSave);
                Log.LogInfo("[QSystem][save] DSPCore sidecar save handler registered (GUID=" + Mod.Guid
                    + ", abi=" + DspCoreCompat.SaveAbiName + ", order=Postload)");
            }
            catch (Exception e)
            {
                ReportStartupError("DSPCore save registration", e);
            }

            try
            {
                Harmony = new Harmony(GUID);
                Patches.PatchRegistry.InstallAll(Mod, Harmony, gameObject);
                Lifecycle.OnUpdate(Tick);
                Lifecycle.OnDestroyed(OnDestroyed);
            }
            catch (Exception e)
            {
                ReportStartupError("DSPCore patch/lifecycle registration", e);
            }
        }

        /// <summary>
        /// v0.21.0: formerly MonoBehaviour.Update; now driven by DSPCore's Lifecycle.OnUpdate.
        /// All per-frame work (startup poll, dev hotkeys, halo refresh, storage pump, queued
        /// diagnostic forwarding) keeps its original try/catch WarnOnce isolation.
        /// </summary>
        private void Tick()
        {
            try
            {
                QualityEnv.FlushDiagnostics();

                if (!_startupReported)
                {
                    PollStartup();
                }
                HandleHotkeys();

                // v0.22.0 (§3.3d): consume-priority hotkey + HUD badge (player-facing).
                Patches.P4_ConsumePriority.Tick();
                // v0.22.0 (Q-H6): main-thread one-shot power range sweep for loaded saves.
                Patches.P5_PowerRange.Tick();

                // v0.11.9 (task-19): refresh the golden ring overlay for this frame.
                // (v0.15.0 removed the outline tick.)
                Patches.P5_TenPointHalo.Tick();

                // v0.13.0: container re-shaping pump (dirty queue + incremental sweep + collapse).
                // v0.16.1: the splitter/sorter quality filter needs no per-frame tick (the rules are
                // read from the side table inside the patches and the windows refresh themselves).
                StorageGrids.Tick();
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("plugin.update", e);
            }
        }

        /// <summary>
        /// v0.21.0: DSPCore Lifecycle.OnDestroyed callback. Releases the halo HUD objects and
        /// removes this plugin's Harmony patches (game-level patches are still Harmony).
        /// </summary>
        private void OnDestroyed()
        {
            try
            {
                Patches.P5_TenPointHalo.Shutdown();
                Patches.P6_ItemQualityBadges.Shutdown();
                Patches.P5_SorterFilterUi.Shutdown();
                Patches.P4_ConsumePriority.Shutdown();
                var harmony = Harmony;
                Harmony = null;
                if (harmony != null)
                {
                    harmony.UnpatchSelf();
                }
                QualityEnv.FlushDiagnostics();
                if (Log != null)
                {
                    Log.LogInfo("[QSystem] DSPCore lifecycle OnDestroyed: Harmony hooks removed, halo released");
                }
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("plugin.destroy", e);
            }
        }

        private static void ReportStartupError(string context, Exception e)
        {
            try
            {
                if (Log != null)
                {
                    Log.LogError("[QSystem] " + context + " failed: " + e);
                }
            }
            catch (Exception)
            {
                // logging must never mask the original failure
            }

            try
            {
                if (Mod != null)
                {
                    Mod.ReportException(e, new ErrorDiagnosticContext(context));
                }
            }
            catch (Exception)
            {
                // BepInEx log already carries the failure
            }
        }

        private void PollStartup()
        {
            _pollTicks++;
            if (_pollTicks % 30 != 0)
            {
                return;
            }

            try
            {
                if (LDB.items == null)
                {
                    return;
                }

                var protoArray = LDB.items.dataArray;
                if (protoArray == null || protoArray.Length < 100)
                {
                    return;
                }

                _startupReported = true;
                Log.LogInfo("[QSystem] LDB ready (items=" + protoArray.Length + "), running startup report.");
                Patches.P0_Tables.Apply("LDB ready");
                Diag.StartupAudit.Run();
                Log.LogInfo("[QSystem] === startup report complete ===");
            }
            catch (Exception e)
            {
                _startupReported = true;
                Log.LogError("[QSystem] startup report failed: " + e);
            }
        }

        /// <summary>
        /// Debug probes (spec section 6.2): F5 assemblers, F7 pick ring, F8 tables, F9 building inc,
        /// F10/F11 quality injection, F12 miner stats, F6 aimed miner.
        ///
        /// v0.15.0: these hotkeys are developer tools and no longer exist in the player config; they
        /// only run when the DSPQS_DEV environment variable is "1" (see QualityConfig.DevMode).
        /// </summary>
        private void HandleHotkeys()
        {
            if (!QualityConfig.DevMode)
            {
                return;
            }

            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F5))
            {
                Diag.Probes.DumpAssemblers();
            }
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F7))
            {
                Diag.Probes.DumpPicks();
            }
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F8))
            {
                Diag.Probes.DumpTables();
            }
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F9))
            {
                Diag.Probes.DumpBuildingInc();
            }
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F10))
            {
                Diag.Probes.InjectHandItemQuality();
            }
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F11))
            {
                Diag.Probes.InjectAimedBuildingQuality();
            }
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F12))
            {
                Diag.Probes.DumpMinerStats();
            }
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F6))
            {
                Diag.Probes.DumpAimedMiner();
            }
        }

        private void LogBuildInfo()
        {
            try
            {
                string location = Assembly.GetExecutingAssembly().Location;
                string stamp = "-";
                if (!string.IsNullOrEmpty(location) && File.Exists(location))
                {
                    stamp = File.GetLastWriteTime(location).ToString("yyyy-MM-dd HH:mm:ss");
                }

                Log.LogInfo("[QSystem] build: dll=" + location);
                Log.LogInfo("[QSystem] build: mtime=" + stamp + " assembly=" + typeof(Plugin).Assembly.GetName().Version);
                Log.LogInfo("[QSystem] env: game=" + UnityEngine.Application.version + " unity=" + UnityEngine.Application.unityVersion);
            }
            catch (Exception e)
            {
                Log.LogWarning("[QSystem] build info failed: " + e.Message);
            }
        }

        /// <summary>
        /// v0.15.0: only the 16 player-facing keys are printed, in the same groups as the cfg file
        /// (isolation / bonus switches / visualisation). The balance values that became internal
        /// constants are summarised on one extra line so a log still proves which numbers run.
        /// </summary>
        private void LogConfig()
        {
            Log.LogInfo("[QSystem] cfg isolateBuildingStacks=" + QualityConfig.IsolateBuildingStacks.Value
                + " isolateStorageContainers=" + QualityConfig.IsolateStorageContainers.Value
                + " | speedBonus=" + QualityConfig.SpeedBonus.Value
                + " chargeBonus=" + QualityConfig.ChargeBonus.Value
                + " labSpeedBonus=" + QualityConfig.LabSpeedBonus.Value
                + " turretFireRateBonus=" + QualityConfig.TurretFireRateBonus.Value
                + " powerGenBonus=" + QualityConfig.PowerGenBonus.Value
                + " launcherSpeedBonus=" + QualityConfig.LauncherSpeedBonus.Value
                + " sprayerIncBonus=" + QualityConfig.SprayerIncBonus.Value
                + " | itemQualityBadges=" + QualityConfig.ItemQualityBadges.Value
                + " itemQualityBadgeStyle=" + QualityConfig.ItemQualityBadgeStyleNormalized
                + " itemQualityBadgeMinPoints=" + QualityConfig.ItemQualityBadgeMinPointsClamped
                + " tenPointMarkerStyle=" + QualityConfig.MarkerStyleName
                + " tenPointHaloSize=" + QualityConfig.TenPointHaloSizeClamped.ToString("F2")
                + " tenPointHaloPulse=" + QualityConfig.HaloPulseEnabled
                + " tenPointHaloSpin=" + QualityConfig.HaloSpinClamped.ToString("F1")
                + " | sprayUsesPreset=" + QualityConfig.SprayUsesPresetNormalized
                + " qualityCurve=" + (QualityConfig.QualityCurveIsSmooth ? "smooth" : "classic")
                + " consumePriorityMode=" + QualityConfig.ConsumePriorityModeNormalized
                + " consumePriorityHotkey=" + QualityConfig.ConsumePriorityHotkeyText);

            // v0.15.0: former cfg keys that are now internal constants (kept off the player surface).
            Log.LogInfo("[QSystem] cfg builtin=(internal constants, no longer user-editable) enabled="
                + QualityConfig.EnabledValue
                + " incPerPoint=" + QualityConfig.IncPerPointValue
                + " powerPerPoint=" + QualityConfig.PowerPerPointValue
                + " buildingChancePerPoint=" + QualityConfig.BuildingChancePerPointValue.ToString("F2")
                + " minerChancePerPoint=" + QualityConfig.MinerChancePerPointValue.ToString("F2")
                + " maxUpgradeChance=" + QualityConfig.MaxUpgradeChanceValue
                + " maxQuality=" + QualityConfig.MaxQualityValue
                + " giveDismantleInc=" + QualityConfig.GiveDismantleIncValue
                + " speedPerPoint=" + QualityConfig.SpeedPerPointValue.ToString("F2")
                + " maxSpeedBonus=" + QualityConfig.MaxSpeedBonusValue.ToString("F2")
                + " chargePerPoint=" + QualityConfig.ChargePerPointValue.ToString("F2")
                + " maxChargeBonus=" + QualityConfig.MaxChargeBonusValue.ToString("F2")
                + " speedBonusMode=" + QualityConfig.SpeedBonusModeValue
                + " extraUpgradeAbove=" + QualityConfig.ExtraUpgradeAboveValue
                + " doubleUpgradeAt=" + QualityConfig.DoubleUpgradeAtValue
                + " preferHighQualityConsume=" + QualityConfig.PreferHighQualityConsumeValue
                + " tenPointHaloColor=" + QualityConfig.TenPointHaloColorValue
                + " tenPointHaloLift=" + QualityConfig.TenPointHaloLiftValue.ToString("F2")
                + " tenPointHaloMax=" + QualityConfig.TenPointHaloMaxValue
                + " storageQualityGrids=" + QualityConfig.StorageQualityGridsValue
                + " storageQualityGridsPerPoint=" + QualityConfig.StorageQualityGridsPerPointValue.ToString("F2")
                + " storageQualityGridsMax=" + QualityConfig.StorageQualityGridsMaxValue
                + " splitterQualityFilter=" + QualityConfig.SplitterQualityFilterValue
                + " sorterQualityFilter=" + QualityConfig.SorterQualityFilterValue
                + " debugProbes=" + QualityConfig.DevMode + " (env DSPQS_DEV=1 enables debug hotkeys/probes)");
        }
    }
}
