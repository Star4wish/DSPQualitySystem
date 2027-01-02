using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// M1: keep QualityEnv.CurrentPlanetId in sync with the factory that is ticking.
    /// AssemblerComponent has no factory/planet reference, so its patches rely on this scope.
    ///
    /// v0.22.0 (Q-C1): the scope is [ThreadStatic] now. Every entry point is covered with a
    /// Prefix + Finalizer pair so an exception inside the vanilla body can never leave a stale
    /// planet id on the thread:
    ///   * serial FactorySystem.GameTick -> enter from the FactorySystem, exit in Finalizer;
    ///   * PowerSystem.GameTick -> enter from its factory (workers and the main thread);
    ///   * CargoTraffic.SpraycoaterGameTick -> enter from the traffic's factory;
    ///   * the GameLogic scatter entry points (_assembler_parallel, _spraycoater_parallel,
    ///     _fractionator_parallel and their siblings) are worker threads: their Prefix opens a
    ///     clean scope and their Finalizer closes it. The component hooks themselves enter the exact
    ///     planet from their own arguments (AssemblerComponent via productRegister/consumeRegister,
    ///     FractionatorComponent via PlanetFactory, SpraycoaterComponent via CargoTraffic).
    /// </summary>
    [HarmonyPatch(typeof(FactorySystem), "GameTick", new[] { typeof(long), typeof(bool) })]
    internal static class FactorySystem_GameTick_Scope
    {
        private static void Prefix(FactorySystem __instance)
        {
            try
            {
                QualityEnv.Enter(__instance);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("env.enter", e);
            }
        }

        private static void Finalizer()
        {
            QualityEnv.Exit();
        }
    }

    [HarmonyPatch]
    internal static class FactorySystem_LabTick_Scope
    {
        private static readonly string[] Names =
        {
            "GameTickLabProduceMode", "GameTickLabResearchMode", "GameTickLabOutputToNext"
        };

        private static IEnumerable<MethodBase> TargetMethods()
        {
            var args = new[] { typeof(long), typeof(bool) };
            for (int i = 0; i < Names.Length; i++)
            {
                MethodInfo method = typeof(FactorySystem).GetMethod(Names[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
                if (method != null)
                {
                    yield return method;
                }
            }
        }

        private static void Prefix(FactorySystem __instance)
        {
            try
            {
                QualityEnv.Enter(__instance);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("env.lab", e);
            }
        }

        private static void Finalizer()
        {
            QualityEnv.Exit();
        }
    }

    [HarmonyPatch(typeof(PowerSystem), "GameTick", new[]
    {
        typeof(long), typeof(bool), typeof(bool), typeof(int)
    })]
    internal static class PowerSystem_GameTick_Scope
    {
        private static void Prefix(PowerSystem __instance)
        {
            try
            {
                QualityEnv.Enter(__instance == null ? null : __instance.factory);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("env.power", e);
            }
        }

        private static void Finalizer()
        {
            QualityEnv.Exit();
        }
    }

    [HarmonyPatch(typeof(CargoTraffic), "SpraycoaterGameTick")]
    internal static class CargoTraffic_SpraycoaterGameTick_Scope
    {
        private static void Prefix(CargoTraffic __instance)
        {
            try
            {
                QualityEnv.Enter(__instance);
            }
            catch (Exception e)
            {
                QualityEnv.WarnOnce("env.spraycoater", e);
            }
        }

        private static void Finalizer()
        {
            QualityEnv.Exit();
        }
    }

    /// <summary>
    /// Worker-thread scatter entry points. They iterate many planets per call, so the Prefix only
    /// clears this thread's scope; the per-component hooks enter the real planet from their own
    /// arguments. The Finalizer guarantees the worker thread never keeps a stale id afterwards.
    /// </summary>
    [HarmonyPatch]
    internal static class GameLogic_Parallel_Scope
    {
        private static readonly string[] Names =
        {
            "_assembler_parallel", "_spraycoater_parallel", "_fractionator_parallel",
            "_miner_parallel", "_splitter_parallel", "_monitor_parallel", "_piler_parallel",
            "_ejector_parallel", "_silo_parallel", "_inserter_parallel",
            "FactorySystemLabProduceMode_Parallel", "FactorySystemLabOutputToNext_Parallel"
        };

        private static IEnumerable<MethodBase> TargetMethods()
        {
            var args4 = new[] { typeof(int), typeof(int), typeof(int), typeof(int) };
            var args2 = new[] { typeof(int), typeof(int) };
            for (int i = 0; i < Names.Length; i++)
            {
                MethodInfo method = typeof(GameLogic).GetMethod(Names[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args4, null)
                    ?? typeof(GameLogic).GetMethod(Names[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args2, null);
                if (method != null)
                {
                    yield return method;
                }
            }
        }

        private static void Prefix()
        {
            QualityEnv.BeginWorkerScope();
        }

        private static void Finalizer()
        {
            QualityEnv.Exit();
        }
    }
}
