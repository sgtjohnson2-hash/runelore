using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace runelore
{
    /// <summary>
    /// Teleportation and portals (conjuration). Both lead to the caster's anchor: "attune" sets it where the caster
    /// stands, and AI mods can set it with <see cref="RuneloreApi.SetAnchor"/> before casting.
    /// </summary>
    public static class Portals
    {
        public const string AnchorKey = "runeloreAnchor";
        public const string OpenPairKey = "runelorePortalPair";

        /// <summary>Open portal pairs on this server run (pair id -> the two portal entity ids and the caster).</summary>
        internal static readonly Dictionary<long, (long a, long b, long caster)> Open = new();
        static long nextPair = 1;
        internal static long NewPairId() => (DateTime.UtcNow.Ticks & 0x7fffffffffff) * 16 + nextPair++ % 16;

        public static Vec3d? Anchor(Entity e)
        {
            var t = e.WatchedAttributes.GetTreeAttribute(AnchorKey);
            if (t == null) return null;
            return new Vec3d(t.GetDouble("x"), t.GetDouble("y"), t.GetDouble("z"));
        }

        public static void SetAnchor(Entity e, Vec3d at)
        {
            var t = new TreeAttribute();
            t.SetDouble("x", at.X); t.SetDouble("y", at.Y); t.SetDouble("z", at.Z);
            e.WatchedAttributes[AnchorKey] = t;
            e.WatchedAttributes.MarkPathDirty(AnchorKey);
        }

        /// <summary>The caster's open portal pair, if any.</summary>
        public static long OpenPairOf(Entity caster) =>
            Open.FirstOrDefault(kv => kv.Value.caster == caster.EntityId).Key;

        /// <summary>Close the caster's portals (both ends). True if one was open.</summary>
        public static bool Close(ICoreAPI api, Entity caster)
        {
            long pair = OpenPairOf(caster);
            if (pair == 0) return false;
            ClosePair(api, pair);
            return true;
        }

        internal static void ClosePair(ICoreAPI api, long pair)
        {
            if (!Open.TryGetValue(pair, out var p)) return;
            Open.Remove(pair);
            foreach (var id in new[] { p.a, p.b })
                if (api.World.GetEntityById(id) is EntityPortal e && e.Alive) e.Die(EnumDespawnReason.Removed);
        }

        /// <summary>A spot near a target where a person can stand (two free blocks over something solid).</summary>
        internal static Vec3d Standable(IBlockAccessor ba, Vec3d near)
        {
            var bp = new BlockPos((int)Math.Floor(near.X), (int)Math.Floor(near.Y), (int)Math.Floor(near.Z), 0);
            for (int dy = 0; dy <= 6; dy++)
                foreach (int sign in new[] { 1, -1 })
                {
                    var p = bp.AddCopy(0, dy * sign, 0);
                    if (Free(ba, p) && Free(ba, p.UpCopy()) && ba.GetBlock(p.DownCopy()).SideSolid[BlockFacing.UP.Index])
                        return new Vec3d(near.X, p.Y, near.Z);
                }
            int h = ba.GetTerrainMapheightAt(bp);
            return new Vec3d(near.X, h + 1, near.Z);
        }

        static bool Free(IBlockAccessor ba, BlockPos p)
        {
            var b = ba.GetBlock(p);
            return (b.CollisionBoxes == null || b.CollisionBoxes.Length == 0) && !b.IsLiquid();
        }
    }

    /// <summary>"attune": the caster's anchor (where teleport and portals lead) is set where they stand.</summary>
    public class SpellAttune : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null)
            {
                Portals.SetAnchor(spawnedBy, spawnedBy.Pos.XYZ);
                Tell("runelore:attune-done");
            }
            Die();
        }
        public override void OnTouchEntity(Entity entity) { }
    }

    /// <summary>"teleport": the caster alone steps to their anchor.</summary>
    public class SpellTeleport : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null)
            {
                if (Portals.Anchor(spawnedBy) is Vec3d to)
                {
                    Burst(spawnedBy.Pos.XYZ);
                    var caster = spawnedBy;
                    caster.TeleportToDouble(to.X, to.Y, to.Z, () =>
                    {
                        // Arrived; if the anchor is inside something, step up to open ground the proper way
                        // (setting the position directly leaves the body listed in the old chunk, and the save holds two)
                        var stand = Portals.Standable(caster.World.BlockAccessor, to);
                        if (stand.SquareDistanceTo(caster.Pos.XYZ) > 0.01) caster.TeleportToDouble(stand.X, stand.Y, stand.Z);
                        Burst(stand);
                    });
                }
                else Tell("runelore:no-anchor");
            }
            Die();
        }

        void Burst(Vec3d at) => World.PlaySoundAt(new AssetLocation("runelore:sounds/spellcast"), at.X, at.Y, at.Z, null, true, 24f);
        public override void OnTouchEntity(Entity entity) { }
    }

    /// <summary>"closeportal": the caster shuts their open portal, both ends.</summary>
    public class SpellClosePortal : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null && !Portals.Close(Api, spawnedBy)) Tell("runelore:no-portal");
            Die();
        }
        public override void OnTouchEntity(Entity entity) { }
    }

    /// <summary>
    /// "portal": a door opens two blocks ahead of the caster and a second one at the caster's anchor. Anyone and
    /// anything that walks into either comes out of the other, until the caster closes it (closeportal, or casting
    /// portal again), the caster dies, or it fades (effect.lifetime seconds).
    /// </summary>
    public class SpellPortal : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null) OpenPortal();
            Die();
        }

        void OpenPortal()
        {
            var api = (ICoreServerAPI)Api;
            // One portal per caster: casting again moves it
            Portals.Close(api, spawnedBy);
            if (Portals.Anchor(spawnedBy) is not Vec3d far) { Tell("runelore:no-anchor"); return; }
            var ba = World.BlockAccessor;
            var ahead = spawnedBy.Pos.XYZ.AheadCopy(2, 0, spawnedBy.Pos.Yaw);
            var near = Portals.Standable(ba, ahead);
            float lifetime = F("lifetime", 300);
            long pair = Portals.NewPairId();
            var caster = spawnedBy;
            var type = World.GetEntityType(new AssetLocation("runelore", "portal"));
            if (type == null) { World.Logger.Error("[Runelore] No portal entity type"); return; }

            EntityPortal Make(Vec3d at, Vec3d dest)
            {
                var e = (EntityPortal)World.ClassRegistry.CreateEntity(type);
                e.Pos.SetPos(at);
                e.Pos.Yaw = caster.Pos.Yaw;
                e.Setup(pair, caster.EntityId, dest, World.ElapsedMilliseconds + (long)(lifetime * 1000));
                World.SpawnEntity(e);
                return e;
            }

            // The far side may be anywhere: load it, then open both ends together
            api.WorldManager.LoadChunkColumnPriority((int)far.X / GlobalConstants.ChunkSize, (int)far.Z / GlobalConstants.ChunkSize, new ChunkLoadOptions
            {
                OnLoaded = () =>
                {
                    if (!caster.Alive) return;
                    var farStand = Portals.Standable(World.BlockAccessor, far);
                    var a = Make(near, farStand);
                    var b = Make(farStand, near);
                    Portals.Open[pair] = (a.EntityId, b.EntityId, caster.EntityId);
                    World.PlaySoundAt(new AssetLocation("runelore:sounds/spellcast"), near.X, near.Y, near.Z, null, true, 32f);
                }
            });
        }

        public override void OnTouchEntity(Entity entity) { }
    }

    /// <summary>One end of a portal pair. Server: sends whoever steps in to the other end. Client: a swirl of light.</summary>
    public class EntityPortal : Entity
    {
        public override bool ApplyGravity => false;
        public override bool IsInteractable => false;
        public override bool ShouldDespawn => !Alive;

        long Pair => WatchedAttributes.GetLong("pair");
        long Caster => WatchedAttributes.GetLong("caster");
        Vec3d Dest => new(WatchedAttributes.GetDouble("dx"), WatchedAttributes.GetDouble("dy"), WatchedAttributes.GetDouble("dz"));
        long Expires => WatchedAttributes.GetLong("expires");

        readonly Dictionary<long, long> lastSentMs = new();
        long nextCheck;

        public void Setup(long pair, long caster, Vec3d dest, long expiresMs)
        {
            WatchedAttributes.SetLong("pair", pair);
            WatchedAttributes.SetLong("caster", caster);
            WatchedAttributes.SetDouble("dx", dest.X);
            WatchedAttributes.SetDouble("dy", dest.Y);
            WatchedAttributes.SetDouble("dz", dest.Z);
            WatchedAttributes.SetLong("expires", expiresMs);
        }

        static readonly SimpleParticleProperties swirl = new(1, 2, ColorUtil.ToRgba(180, 140, 90, 230), new Vec3d(), new Vec3d(), new Vec3f(-0.3f, 0.2f, -0.3f), new Vec3f(0.3f, 0.8f, 0.3f), 1.2f, -0.05f, 0.3f, 0.6f, EnumParticleModel.Quad)
        {
            WithTerrainCollision = false,
            VertexFlags = 200,
        };

        public override void OnGameTick(float dt)
        {
            base.OnGameTick(dt);
            if (!Alive) return;
            if (World.Side == EnumAppSide.Client)
            {
                // A ring of light, two blocks tall
                for (int i = 0; i < 6; i++)
                {
                    double a = World.Rand.NextDouble() * Math.PI * 2, y = World.Rand.NextDouble() * 2.2;
                    swirl.MinPos.Set(Pos.X + Math.Cos(a) * 0.8, Pos.Y + y, Pos.Z + Math.Sin(a) * 0.8);
                    swirl.Color = i % 2 == 0 ? ColorUtil.ToRgba(200, 120, 80, 240) : ColorUtil.ToRgba(200, 240, 200, 120);
                    World.SpawnParticles(swirl);
                }
                return;
            }

            long now = World.ElapsedMilliseconds;
            if (now < nextCheck) return;
            nextCheck = now + 250;

            // Closed, faded, its caster gone, or left over from before a restart: it goes out
            if (!Portals.Open.ContainsKey(Pair) || now > Expires || World.GetEntityById(Caster) is not Entity c || !c.Alive)
            {
                Portals.ClosePair(Api, Pair);
                Die(EnumDespawnReason.Removed);
                return;
            }

            var dest = Dest;
            foreach (var e in World.GetEntitiesAround(Pos.XYZ.AddCopy(0, 1, 0), 0.9f, 1.2f, e => e.Alive && e is not EntityPortal && e is not BaseRuneEnt && !e.Teleporting))
            {
                // Just arrived through the other end: give them a moment to step clear
                if (lastSentMs.TryGetValue(e.EntityId, out var t) && now - t < 3000) continue;
                if (e.WatchedAttributes.GetLong("runelorePortalArrived", 0) > now - 3000 && e.WatchedAttributes.GetLong("runelorePortalArrivedPair", 0) == Pair) continue;
                lastSentMs[e.EntityId] = now;
                e.WatchedAttributes.SetLong("runelorePortalArrived", now);
                e.WatchedAttributes.SetLong("runelorePortalArrivedPair", Pair);
                World.PlaySoundAt(new AssetLocation("runelore:sounds/spellcast"), Pos.X, Pos.Y, Pos.Z, null, true, 16f);
                if (e is EntityPlayer ep && ep.Player is IServerPlayer sp)
                    sp.Entity.TeleportToDouble(dest.X, dest.Y, dest.Z);
                else
                    e.TeleportToDouble(dest.X, dest.Y, dest.Z);
            }
        }
    }
}
