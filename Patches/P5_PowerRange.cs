using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// v0.18.0 (issue 1b): power node buildings scale their supply geometry with quality points.
    ///
    /// Vanilla builds every power node through
    /// <c>PlanetFactory.AddEntityDataWithComponents -&gt; PowerSystem.NewNodeComponent(entityId,
    /// desc.powerConnectDistance, desc.powerCoverRadius)</c>, which copies those two prefab numbers into
    /// the persistent <c>PowerSystem.nodePool[nodeId].connectDistance/.coverRadius</c> fields. The
    /// power network re-reads them every frame (node.connDistance2 / node.coverRadius2), so rewriting
    /// them is enough to grow both the cable reach and the supply circle of a tesla tower / wireless
    /// power tower / substation.
    ///
    /// The quality points of the brand new entity only exist *after* the factory bound them (our
    /// <c>P1_BuildCapture.AddEntityData_Bind</c> postfix), therefore the range is applied from three
    /// places, all idempotent (desc value x factor, never the current stored value x factor):
    ///   1. right after the entity binding above (a freshly built node),
    ///   2. once per planet from a <c>PowerSystem.GameTick</c> prefix, which covers every node of a
    ///      game that was loaded with quality data already on disk (and any planet loading later),
    ///   3. <see cref="ResetState"/> on import / new game so (2) runs again for a re-loaded save.
    /// </summary>
    internal static class P5_PowerRange
    {
        private static bool _armed;
        private static string _reason;
        private static long _applied;
        private static long _planets;
        private static int _logged;

        /// <summary>
        /// Planets whose whole node pool has already been re-applied. v0.22.0 (Q-H6): only touched
        /// from Plugin.Tick (main thread) - the old PowerSystem.GameTick prefix ran this on factory
        /// worker threads and called Unity's RefreshPowerNodes from there.
        /// </summary>
        private static readonly HashSet<int> PlanetsDone = new HashSet<int>();

        /// <summary>v0.22.0: quality of the prebuild whose entity is being created on this thread.</summary>
        [ThreadStatic] private static int _pendingEntity;
        [ThreadStatic] private static int _pendingQuality;

        internal static bool Armed
        {
            get { return _armed; }
        }

        internal static void Apply(Harmony harmony)
        {
            try
            {
                if (QualityConfig.PowerRangeBonus == null || !QualityConfig.PowerRangeBonus.Value)
                {
                    Disable("powerRangeBonus disabled");
                    return;
                }

                // Every member below is public in the shipped Assembly-CSharp; check them once so a game
                // update renames one, the feature switches itself off instead of throwing in a tick.
                string missing = MissingMember();
                if (missing != null)
                {
                    Disable(missing);
                    return;
                }

                MethodInfo node = typeof(PowerSystem).GetMethod("NewNodeComponent",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(int), typeof(float), typeof(float) }, null);
                MethodInfo create = typeof(PlanetFactory).GetMethod("CreateEntityLogicComponents",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(int), typeof(PrefabDesc), typeof(int) }, null);
                if (node == null || create == null)
                {
                    Disable("NewNodeComponent/CreateEntityLogicComponents not found");
                    return;
                }

                harmony.Patch(create, prefix: new HarmonyMethod(
                    typeof(P5_PowerRange).GetMethod("CapturePendingQuality",
                        BindingFlags.NonPublic | BindingFlags.Static)));
                harmony.Patch(node, prefix: new HarmonyMethod(
                    typeof(P5_PowerRange).GetMethod("NewNodeComponentPrefix",
                        BindingFlags.NonPublic | BindingFlags.Static)));
                _armed = true;
                P5Common.Info("[QSystem][powerrange] armed: NewNodeComponent prefix scales conn/cover"
                    + " before OnNodeAdded (qualities the node can connect to neighbours); loaded"
                    + " saves are swept from the main-thread Tick");
            }
            catch (Exception e)
            {
                Disable("install failed: " + e.Message);
                P5Common.WarnOnce("powerrange.install", e.ToString());
            }
        }

        private static string MissingMember()
        {
            if (typeof(PowerSystem).GetField("nodePool") == null)
            {
                return "PowerSystem.nodePool missing";
            }
            if (typeof(PlanetFactory).GetField("entityPool") == null)
            {
                return "PlanetFactory.entityPool missing";
            }
            if (typeof(EntityData).GetField("powerNodeId") == null)
            {
                return "EntityData.powerNodeId missing";
            }
            if (typeof(PrefabDesc).GetField("isPowerNode") == null)
            {
                return "PrefabDesc.isPowerNode missing";
            }
            if (typeof(PrefabDesc).GetField("powerConnectDistance") == null)
            {
                return "PrefabDesc.powerConnectDistance missing";
            }
            if (typeof(PrefabDesc).GetField("powerCoverRadius") == null)
            {
                return "PrefabDesc.powerCoverRadius missing";
            }
            return null;
        }

        /// <summary>
        /// v0.22.0 (Q-H6): remember the prebuild quality while the new entity's logic components
        /// (including NewNodeComponent) are being created. The quality is not bound to buildingInc
        /// until the AddEntityDataWithComponents postfix, i.e. AFTER the node exists, so the node
        /// prefix reads the pending prebuild receipt instead.
        /// </summary>
        private static void CapturePendingQuality(PlanetFactory __instance, int entityId, int prebuildId)
        {
            _pendingEntity = -1;
            _pendingQuality = 0;
            if (!_armed || __instance == null || __instance.planet == null || prebuildId <= 0)
            {
                return;
            }
            int inc = QualityData.GetPrebuildInc(__instance.planetId, prebuildId);
            if (inc > 0)
            {
                _pendingEntity = entityId;
                _pendingQuality = inc;
            }
        }

        /// <summary>
        /// Scale the two numbers BEFORE the vanilla body stores them, so OnNodeAdded builds the
        /// neighbour connections with the enlarged range. The old GameTick sweep applied the factor
        /// after OnNodeAdded had already connected the node with the vanilla distance.
        /// </summary>
        private static void NewNodeComponentPrefix(PowerSystem __instance, int entityId, ref float conn,
            ref float cover)
        {
            if (!_armed || _pendingEntity != entityId || _pendingQuality <= 0)
            {
                return;
            }
            float factor = QualityMath.FeatureFactorFrom(_pendingQuality,
                QualityConfig.PowerRangeBonus != null && QualityConfig.PowerRangeBonus.Value,
                QualityConfig.SpeedBonusIsCurve, QualityConfig.SpeedPerPointClamped,
                QualityConfig.MaxSpeedBonusClamped);
            if (!(factor > 0f) || float.IsNaN(factor))
            {
                factor = 1f;
            }
            if (factor > 1f)
            {
                conn *= factor;
                cover *= factor;
                _applied++;
            }
            _pendingEntity = -1;
            _pendingQuality = 0;
        }

        /// <summary>
        /// v0.22.0 (Q-H6): one-shot per planet sweep for nodes that were loaded from a save (their
        /// quality was restored after the node was created). Runs on the main thread from
        /// Plugin.Tick, never from a PowerSystem worker tick, so writing PlanetsDone and calling
        /// RefreshPowerNodes is safe.
        /// </summary>
        public static void Tick()
        {
            if (!_armed)
            {
                return;
            }
            try
            {
                GameData data = GameMain.data;
                if (data == null || data.factories == null)
                {
                    return;
                }
                for (int i = 0; i < data.factories.Length; i++)
                {
                    PlanetFactory factory = data.factories[i];
                    if (factory == null || factory.planet == null || factory.powerSystem == null)
                    {
                        continue;
                    }
                    int planetId = factory.planetId;
                    if (planetId < 0 || !PlanetsDone.Add(planetId))
                    {
                        continue;
                    }
                    _planets++;
                    PowerSystem powerSystem = factory.powerSystem;
                    if (powerSystem.nodePool == null)
                    {
                        continue;
                    }
                    int cursor = powerSystem.nodeCursor;
                    for (int nodeId = 0; nodeId < cursor && nodeId < powerSystem.nodePool.Length; nodeId++)
                    {
                        PowerNodeComponent node = powerSystem.nodePool[nodeId];
                        if (node.id != nodeId || node.entityId <= 0)
                        {
                            continue;
                        }
                        ApplyOne(factory, planetId, node.entityId, nodeId);
                    }
                    RefreshModel(factory);
                }
            }
            catch (Exception e)
            {
                P5Common.WarnOnce("powerrange.tick", e.ToString());
            }
        }

        /// <summary>
        /// v0.18.0: called from <c>P1_BuildCapture.AddEntityData_Bind</c> once a freshly built entity got
        /// its quality points. Cheap no-op for anything that is not a power node.
        /// </summary>
        internal static void ApplyForEntity(PlanetFactory factory, int planetId, int entityId)
        {
            if (!_armed || factory == null || entityId <= 0)
            {
                return;
            }
            try
            {
                EntityData[] pool = factory.entityPool;
                if (pool == null || entityId >= pool.Length)
                {
                    return;
                }
                int nodeId = pool[entityId].powerNodeId;
                if (nodeId <= 0)
                {
                    return;
                }
                ApplyOne(factory, planetId, entityId, nodeId);
                RefreshModel(factory);
            }
            catch (Exception e)
            {
                P5Common.WarnOnce("powerrange.entity", e.ToString());
            }
        }

        private static void ApplyOne(PlanetFactory factory, int planetId, int entityId, int nodeId)
        {
            PowerSystem powerSystem = factory.powerSystem;
            if (powerSystem == null || powerSystem.nodePool == null
                || nodeId < 0 || nodeId >= powerSystem.nodePool.Length)
            {
                return;
            }
            if (powerSystem.nodePool[nodeId].entityId != entityId)
            {
                return;
            }

            EntityData[] pool = factory.entityPool;
            if (pool == null || entityId <= 0 || entityId >= pool.Length)
            {
                return;
            }
            ItemProto proto = LDB.items.Select(pool[entityId].protoId);
            if (proto == null || proto.prefabDesc == null || !proto.prefabDesc.isPowerNode)
            {
                return;
            }
            PrefabDesc desc = proto.prefabDesc;
            float factor = QualityData.PowerRangeFactor(planetId, entityId);
            if (!(factor > 0f) || float.IsNaN(factor))
            {
                factor = 1f;
            }

            // Idempotent: always rebuild from the prefab numbers, so applying twice (build + planet
            // sweep) or reloading a save written by this version can never compound the bonus.
            float connect = desc.powerConnectDistance * factor;
            float cover = desc.powerCoverRadius * factor;
            powerSystem.nodePool[nodeId].connectDistance = connect;
            powerSystem.nodePool[nodeId].coverRadius = cover;
            _applied++;
            if (factor > 1f)
            {
                P5Common.Debug(ref _logged, "[QSystem][powerrange] eid=" + entityId + " node=" + nodeId
                    + " points=" + QualityData.GetBuildingInc(planetId, entityId)
                    + " factor=" + factor.ToString("0.###")
                    + " conn=" + connect.ToString("0.##") + " cover=" + cover.ToString("0.##"));
            }
        }

        private static void RefreshModel(PlanetFactory factory)
        {
            try
            {
                PlanetData planet = factory.planet;
                if (planet != null && planet.factoryLoaded && planet.factoryModel != null)
                {
                    planet.factoryModel.RefreshPowerNodes();
                }
            }
            catch (Exception)
            {
                // Visual refresh only; the network logic reads nodePool directly.
            }
        }

        internal static void ResetState()
        {
            try
            {
                PlanetsDone.Clear();
                _applied = 0;
                _planets = 0;
                _logged = 0;
            }
            catch (Exception)
            {
            }
        }

        private static void Disable(string reason)
        {
            _armed = false;
            _reason = reason;
            P5Common.Info("[QSystem][powerrange] NOT ARMED (vanilla node range): " + reason);
        }

        internal static string Describe()
        {
            return "armed=" + _armed + " reason=" + (_reason ?? "-")
                + " planets=" + _planets + " applied=" + _applied;
        }
    }
}
