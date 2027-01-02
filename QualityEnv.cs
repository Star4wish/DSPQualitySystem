using System;
using System.Collections.Concurrent;
using DSPCore;

namespace DSPQualitySystem
{
    /// <summary>
    /// Tracks which planet's factory is currently ticking (M1). Struct components such as
    /// AssemblerComponent carry no factory reference, so patches need this ambient scope.
    ///
    /// v0.22.0 (Q-C1) THREADING: the game runs the serial FactorySystem.GameTick on the main
    /// thread and the parallel facility ticks (GameLogic._assembler_parallel / _spraycoater_parallel /
    /// _fractionator_parallel) on worker threads, several planets at the same time. The scope is
    /// therefore [ThreadStatic] (one planet id per thread), never a process-wide static. The
    /// parallel entry points open a worker scope (BeginWorkerScope) and the component hooks either
    /// resolve the planet from their own arguments (factory / CargoTraffic / register arrays) or
    /// fall back to the last planet seen *on that thread*. A worker thread can never read another
    /// planet's id any more.
    ///
    /// _warned is a ConcurrentDictionary: WarnOnce is called from parallel worker threads.
    /// </summary>
    public static class QualityEnv
    {
        [ThreadStatic] private static int _planetId;
        [ThreadStatic] private static int _lastPlanetId;

        /// <summary>Thread-local identity cache for register-array -> planet resolution.</summary>
        [ThreadStatic] private static int[] _registerKey;
        [ThreadStatic] private static int _registerPlanetId;

        /// <summary>Thread-local identity cache for LabComponent[] -> planet resolution.</summary>
        [ThreadStatic] private static object _labPoolKey;
        [ThreadStatic] private static int _labPoolPlanetId;

        private static readonly ConcurrentDictionary<string, byte> _warned =
            new ConcurrentDictionary<string, byte>();

        private struct PendingWarning
        {
            public string Key;
            public string Message;
        }

        // v0.21.0: once-per-key warnings also become DSPCore diagnostics. Patch callbacks may run
        // on parallel factory worker threads, while DSPCore's diagnostic list is main-thread only;
        // the warning is queued and flushed from Plugin's DSPCore Lifecycle.OnUpdate tick.
        private static readonly ConcurrentQueue<PendingWarning> PendingDiagnostics =
            new ConcurrentQueue<PendingWarning>();

        /// <summary>The planet id of the tick scope on THIS thread, or -1 between ticks.</summary>
        public static int AmbientPlanetId
        {
            get { return _planetId; }
        }

        public static int CurrentPlanetId
        {
            get
            {
                if (_planetId > 0)
                {
                    return _planetId;
                }

                // Parallel worker threads start each scatter task with BeginWorkerScope (id=-1) and
                // the component hooks enter the real planet from their own arguments. The last id
                // seen on this thread is only a fallback for components that cannot resolve it.
                if (_lastPlanetId > 0)
                {
                    return _lastPlanetId;
                }

                try
                {
                    PlanetData local = GameMain.localPlanet;
                    if (local != null)
                    {
                        _lastPlanetId = local.id;
                        return local.id;
                    }
                }
                catch (Exception)
                {
                    // GameMain not ready yet; treat as "no planet".
                }

                return -1;
            }
        }

        public static void Enter(FactorySystem system)
        {
            if (system == null || system.planet == null)
            {
                _planetId = -1;
                return;
            }
            Enter(system.planet.id);
        }

        public static void Enter(PlanetFactory factory)
        {
            if (factory == null || factory.planet == null)
            {
                _planetId = -1;
                return;
            }
            Enter(factory.planet.id);
        }

        public static void Enter(CargoTraffic traffic)
        {
            if (traffic == null || traffic.factory == null || traffic.factory.planet == null)
            {
                _planetId = -1;
                return;
            }
            Enter(traffic.factory.planet.id);
        }

        public static void Enter(int planetId)
        {
            _planetId = planetId;
            if (planetId > 0)
            {
                _lastPlanetId = planetId;
            }
        }

        /// <summary>
        /// v0.22.0 (Q-C1): resolve the planet of an AssemblerComponent.InternalUpdate call from its
        /// productRegister/consumeRegister arguments. Those arrays belong to exactly one
        /// FactoryProductionStat (per factory), so the reference identifies the planet even on a
        /// parallel worker thread. Result is cached per thread because a worker processes many
        /// assemblers of the same planet in one batch.
        /// </summary>
        public static int EnterFromRegisters(int[] productRegister, int[] consumeRegister)
        {
            if (productRegister != null && ReferenceEquals(_registerKey, productRegister)
                && _registerPlanetId > 0)
            {
                Enter(_registerPlanetId);
                return _registerPlanetId;
            }

            try
            {
                GameData data = GameMain.data;
                if (data != null && data.factories != null && data.statistics != null
                    && data.statistics.production != null
                    && data.statistics.production.factoryStatPool != null)
                {
                    FactoryProductionStat[] stats = data.statistics.production.factoryStatPool;
                    for (int i = 0; i < data.factories.Length; i++)
                    {
                        PlanetFactory factory = data.factories[i];
                        if (factory == null || factory.planet == null)
                        {
                            continue;
                        }

                        int index = factory.index;
                        if (index < 0 || index >= stats.Length || stats[index] == null)
                        {
                            continue;
                        }

                        FactoryProductionStat stat = stats[index];
                        bool match = productRegister != null
                            ? ReferenceEquals(stat.productRegister, productRegister)
                            : consumeRegister != null && ReferenceEquals(stat.consumeRegister, consumeRegister);
                        if (!match)
                        {
                            continue;
                        }

                        int planetId = factory.planet.id;
                        _registerKey = productRegister;
                        _registerPlanetId = planetId;
                        Enter(planetId);
                        return planetId;
                    }
                }
            }
            catch (Exception)
            {
                // fall through to the thread-local fallback
            }

            return CurrentPlanetId;
        }

        /// <summary>
        /// Resolve the planet of a LabComponent.UpdateOutputToNext(LabComponent[]) call from the
        /// labPool array identity.
        /// </summary>
        public static int EnterFromLabPool(LabComponent[] labPool)
        {
            if (labPool != null && ReferenceEquals(_labPoolKey, labPool) && _labPoolPlanetId > 0)
            {
                Enter(_labPoolPlanetId);
                return _labPoolPlanetId;
            }

            try
            {
                GameData data = GameMain.data;
                if (data != null && data.factories != null && labPool != null)
                {
                    for (int i = 0; i < data.factories.Length; i++)
                    {
                        PlanetFactory factory = data.factories[i];
                        if (factory == null || factory.planet == null || factory.factorySystem == null)
                        {
                            continue;
                        }
                        if (!ReferenceEquals(factory.factorySystem.labPool, labPool))
                        {
                            continue;
                        }
                        int planetId = factory.planet.id;
                        _labPoolKey = labPool;
                        _labPoolPlanetId = planetId;
                        Enter(planetId);
                        return planetId;
                    }
                }
            }
            catch (Exception)
            {
            }

            return CurrentPlanetId;
        }

        /// <summary>
        /// v0.22.0 (Q-C1): called from the Prefix of every parallel scatter entry. Clears the thread's
        /// scope so a previous scatter batch can never leak its planet into a component hook that
        /// failed to enter; the component hooks re-enter with their own arguments.
        /// </summary>
        public static void BeginWorkerScope()
        {
            _planetId = -1;
        }

        public static void Exit()
        {
            _planetId = -1;
        }

        /// <summary>
        /// v0.22.0 (Q-C1): drop all runtime environment state (new game / save load / destroy).
        /// Thread statics are per thread; worker threads also call BeginWorkerScope on every tick.
        /// The dedup set is cleared so a new world reports its warnings again.
        /// </summary>
        public static void ResetRuntimeState()
        {
            _planetId = -1;
            _lastPlanetId = -1;
            _registerKey = null;
            _registerPlanetId = -1;
            _labPoolKey = null;
            _labPoolPlanetId = -1;
            _warned.Clear();
        }

        /// <summary>Hot-path safe warning: only the first occurrence of each key is logged.</summary>
        public static void WarnOnce(string key, Exception e)
        {
            try
            {
                if (!_warned.TryAdd(key, 0))
                {
                    return;
                }
                string message = "[QSystem][patch] " + key + " failed: " + e;
                var log = Plugin.Log;
                if (log != null)
                {
                    log.LogWarning(message);
                }
                PendingDiagnostics.Enqueue(new PendingWarning { Key = key, Message = message });
            }
            catch (Exception)
            {
                // never let diagnostics break the game
            }
        }

        /// <summary>Same once-per-key warning without an exception (v0.12.1 diagnostics).</summary>
        public static void WarnOnce(string key, string message)
        {
            try
            {
                if (!_warned.TryAdd(key, 0))
                {
                    return;
                }
                PendingDiagnostics.Enqueue(new PendingWarning { Key = key, Message = message });
                var log = Plugin.Log;
                if (log != null)
                {
                    log.LogWarning("[QSystem] " + message);
                }
            }
            catch (Exception)
            {
                // never let diagnostics break the game
            }
        }

        /// <summary>
        /// v0.21.0: drain queued warnings into DSPCore's diagnostic registry (main thread only).
        /// Called from the Lifecycle.OnUpdate tick. Never throws into the game loop.
        /// </summary>
        public static void FlushDiagnostics()
        {
            try
            {
                PendingWarning warning;
                while (PendingDiagnostics.TryDequeue(out warning))
                {
                    try
                    {
                        if (Plugin.Mod != null)
                        {
                            Plugin.Mod.Warn("qualitysystem." + warning.Key, warning.Message);
                        }
                    }
                    catch (Exception)
                    {
                        // Diagnostics must never affect gameplay; the BepInEx log already has the line.
                    }
                }
            }
            catch (Exception)
            {
                // never let diagnostics break the game
            }
        }

        /// <summary>v0.13.0: plain info line, safe to call before/after the plugin log exists.</summary>
        public static void LogInfo(string message)
        {
            try
            {
                var log = Plugin.Log;
                if (log != null)
                {
                    log.LogInfo(message);
                }
            }
            catch (Exception)
            {
                // never let diagnostics break the game
            }
        }
    }
}
