using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace runelore
{
    /// <summary>Shared helpers for data-driven spells. Parameters come from the spell's attributes.effect object.</summary>
    public abstract class DataSpellEnt : BaseRuneEnt
    {
        protected JsonObject P => ourSpell?.Attributes?["effect"] ?? new JsonObject(new Newtonsoft.Json.Linq.JObject());
        protected float F(string k, float d) => P[k].AsFloat(d);
        protected int I(string k, int d) => P[k].AsInt(d);
        protected string S(string k, string d) => P[k].AsString(d);
        protected bool B(string k, bool d) => P[k].AsBool(d);
        protected bool Server => World.Side == EnumAppSide.Server;

        protected float Mul => spawnedBy != null ? RuneloreApi.DamageMul(spawnedBy, ourSpell?.School ?? "evocation") : 1f;

        protected EnumDamageType DmgType(string def = "PiercingAttack") =>
            Enum.TryParse(S("damageType", def), true, out EnumDamageType t) ? t : EnumDamageType.PiercingAttack;

        protected bool ValidTarget(Entity e, string who)
        {
            if (e == null || !e.Alive || e is not EntityAgent || e.EntityId == EntityId) return false;
            if (e is EntityPlayer ep && ep.Player?.WorldData.CurrentGameMode == EnumGameMode.Spectator) return false;
            bool self = spawnedBy != null && e.EntityId == spawnedBy.EntityId;
            bool ally = !self && spawnedBy != null && RuneloreApi.IsAlly(spawnedBy, e);
            return who switch
            {
                "self" => self,
                "allies" => ally,
                "alliesandself" => self || ally,
                "enemies" => !self && !ally && CanHurt(e),
                "all" => !self,
                _ => !self && !ally && CanHurt(e)
            };
        }

        protected bool CanHurt(Entity target)
        {
            if (spawnedBy is EntityPlayer ep && ep.Player is IServerPlayer sp)
            {
                var sapi = (ICoreServerAPI)Api;
                if (target is EntityPlayer && (!sapi.Server.Config.AllowPvP || !sp.HasPrivilege("attackplayers"))) return false;
                if (target is not EntityPlayer && !sp.HasPrivilege("attackcreatures")) return false;
            }
            return true;
        }

        protected void Hurt(Entity target, float dmg, EnumDamageType type, float knockback = 0)
        {
            if (dmg <= 0 || !CanHurt(target)) return;
            target.ReceiveDamage(new DamageSource
            {
                Source = spawnedBy is EntityPlayer ? EnumDamageSource.Player : EnumDamageSource.Entity,
                SourceEntity = this,
                CauseEntity = spawnedBy,
                Type = type,
                KnockbackStrength = knockback
            }, dmg);
        }

        protected static void Heal(Entity target, float amount)
        {
            if (amount <= 0) return;
            target.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Heal }, amount);
        }

        protected void ApplyEffectTo(Entity target, string key = "applyEffect")
        {
            var fx = RuneEffect.FromJson(P[key], ourSpell.Code);
            if (fx == null) return;
            fx.SourceId = spawnedBy?.EntityId ?? 0;
            RuneloreEffects.Of(target).Apply(fx);
        }

        protected void Tell(string langKey, params object[] args)
        {
            if (spawnedBy is EntityPlayer ep && ep.Player is IServerPlayer sp)
                sp.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get(langKey, args), EnumChatType.Notification);
        }

        protected IEnumerable<Entity> Around(Vec3d at, float r, string who) =>
            World.GetEntitiesAround(at, r, r, e => ValidTarget(e, who));
    }

    /// <summary>
    /// A flying bolt. effect: damage, damageType, radius, lifesteal, knockback, chain, chainRange, applyEffect, ignite.
    /// </summary>
    public class SpellBolt : DataSpellEnt
    {
        bool done;

        public override void OnTouchEntity(Entity entity)
        {
            if (entity == null || entity == spawnedBy) return;
            if (spawnedBy != null && RuneloreApi.IsAlly(spawnedBy, entity)) return;
            Impact(entity);
        }

        public override void OnCollided()
        {
            Impact(null);
        }

        void Impact(Entity? direct)
        {
            if (done || !Server) { if (!Server) return; Die(); return; }
            done = true;
            float dmg = F("damage", 4) * Mul;
            var type = DmgType();
            float radius = F("radius", 0);
            float kb = F("knockback", 0);
            var hit = new List<Entity>();
            if (direct != null && ValidTarget(direct, "enemies")) hit.Add(direct);
            if (radius > 0)
            {
                foreach (var e in Around(Pos.XYZ, radius, "enemies")) if (!hit.Contains(e)) hit.Add(e);
            }
            int chain = I("chain", 0);
            if (chain > 0 && hit.Count > 0)
            {
                Entity last = hit[0];
                float cr = F("chainRange", 6);
                for (int i = 0; i < chain; i++)
                {
                    var next = Around(last.Pos.XYZ, cr, "enemies").Where(e => !hit.Contains(e)).OrderBy(e => e.Pos.SquareDistanceTo(last.Pos.XYZ)).FirstOrDefault();
                    if (next == null) break;
                    hit.Add(next);
                    last = next;
                }
            }
            float healed = 0;
            float lifesteal = F("lifesteal", 0);
            int idx = 0;
            foreach (var e in hit)
            {
                float d = idx == 0 ? dmg : dmg * F("splashFactor", 0.6f);
                Hurt(e, d, type, kb);
                if (B("ignite", false)) e.Ignite();
                ApplyEffectTo(e);
                healed += d * lifesteal;
                idx++;
            }
            if (healed > 0 && spawnedBy != null) Heal(spawnedBy, healed);
            Die();
        }
    }

    /// <summary>
    /// Instant effect around the caster. effect: target (self|allies|alliesandself|enemies|all), radius, heal, damage,
    /// damageType, applyEffect, cleanse (harmful|all), purifyTaint, stopAi, drainHeal (heal caster per enemy hit),
    /// dispelRisen.
    /// </summary>
    public class SpellAura : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null) Fire();
            Die();
        }

        public override void OnTouchEntity(Entity entity) { }

        void Fire()
        {
            string who = S("target", "self");
            float r = F("radius", 0);
            var targets = new List<Entity>();
            if (who == "self" || who == "alliesandself") targets.Add(spawnedBy);
            if (r > 0 && who != "self") targets.AddRange(Around(spawnedBy.Pos.XYZ, r, who).Where(e => !targets.Contains(e)));

            float heal = F("heal", 0) * (spawnedBy?.Stats.GetBlended("healingeffectivness") ?? 1f);
            float dmg = F("damage", 0) * Mul;
            var type = DmgType("Poison");
            string cleanse = S("cleanse", "");
            float purify = F("purifyTaint", 0);
            float drain = F("drainHeal", 0);
            int hits = 0;
            foreach (var t in targets)
            {
                if (heal > 0) Heal(t, heal);
                if (dmg > 0 && t != spawnedBy) { Hurt(t, dmg, type, F("knockback", 0)); hits++; }
                if (cleanse != "") RuneloreEffects.Of(t).Cleanse(cleanse == "harmful");
                if (purify > 0) RuneloreApi.AddTaint(t, -purify);
                if (B("stopAi", false) && t is EntityAgent ag)
                {
                    var ai = ag.GetBehavior<EntityBehaviorTaskAI>();
                    ai?.TaskManager?.StopTasks();
                }
                if (B("dispelRisen", false) && t.WatchedAttributes.GetLong("runeloreMaster", 0) != 0 && !RuneloreApi.IsAlly(spawnedBy, t))
                {
                    t.Die(EnumDespawnReason.Death);
                }
                ApplyEffectTo(t);
            }
            if (drain > 0 && hits > 0) Heal(spawnedBy, drain * hits);
            if (B("dispelRisen", false))
            {
                foreach (var e in World.GetEntitiesAround(spawnedBy.Pos.XYZ, r, r, e => e.Alive && e.WatchedAttributes.GetLong("runeloreMaster", 0) != 0 && !RuneloreApi.IsAlly(spawnedBy, e)))
                    e.Die(EnumDespawnReason.Death);
            }
        }
    }

    /// <summary>Short teleport along the caster's view. effect: distance.</summary>
    public class SpellBlink : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null) Blink();
            Die();
        }

        public override void OnTouchEntity(Entity entity) { }

        static bool Free(IBlockAccessor ba, Vec3d p)
        {
            for (int dy = 0; dy < 2; dy++)
            {
                var b = ba.GetBlock(new BlockPos((int)Math.Floor(p.X), (int)Math.Floor(p.Y) + dy, (int)Math.Floor(p.Z)));
                if (b.CollisionBoxes != null && b.CollisionBoxes.Length > 0) return false;
            }
            return true;
        }

        void Blink()
        {
            float dist = F("distance", 8);
            var ba = World.BlockAccessor;
            Vec3d start = spawnedBy.Pos.XYZ;
            Vec3d dir = new Vec3d(0, 0, 0).AheadCopy(1, spawnedBy.Pos.Pitch, spawnedBy.Pos.Yaw);
            Vec3d best = start;
            for (float d = 0.5f; d <= dist; d += 0.5f)
            {
                Vec3d p = start + dir * d;
                if (!Free(ba, p)) break;
                best = p;
            }
            if (best.SquareDistanceTo(start) < 1) { Tell("runelore:blink-blocked"); return; }
            spawnedBy.TeleportToDouble(best.X, best.Y, best.Z);
        }
    }

    /// <summary>Raises undead servants. effect: count, requireCorpse, radius, lifetime, entity, health.</summary>
    public class SpellRaise : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null) Raise();
            Die();
        }

        public override void OnTouchEntity(Entity entity) { }

        void Raise()
        {
            var cfg = Api.ModLoader.GetModSystem<RuneloreMS>().RMS_LoadedConfig;
            int count = I("count", 1);
            float r = F("radius", 8);
            int existing = World.GetEntitiesAround(spawnedBy.Pos.XYZ, 64, 32, e => e.Alive && e.WatchedAttributes.GetLong("runeloreMaster", 0) == spawnedBy.EntityId).Length;
            int room = Math.Max(0, cfg.MaxRisenPerCaster - existing);
            count = Math.Min(count, room);
            if (count == 0) { Tell("runelore:raise-toomany"); return; }

            var corpses = new List<Entity>();
            if (B("requireCorpse", true))
            {
                corpses = World.GetEntitiesAround(spawnedBy.Pos.XYZ, r, r, e => !e.Alive && e is EntityAgent && e is not EntityPlayer && e.WatchedAttributes.GetLong("runeloreMaster", 0) == 0)
                    .OrderBy(e => e.Pos.SquareDistanceTo(spawnedBy.Pos.XYZ)).Take(count).ToList();
                if (corpses.Count == 0) { Tell("runelore:raise-nocorpse"); return; }
                count = corpses.Count;
            }

            EntityBehaviorRuneloreMaster.Ensure(spawnedBy);
            var type = World.GetEntityType(new AssetLocation(S("entity", "runelore:risen")));
            if (type == null) { World.Logger.Error("[Runelore] risen entity type missing"); return; }
            float lifetime = F("lifetime", cfg.RisenLifetimeSeconds);
            for (int i = 0; i < count; i++)
            {
                Vec3d at = corpses.Count > i ? corpses[i].Pos.XYZ : spawnedBy.Pos.XYZ.AddCopy(World.Rand.NextDouble() * 4 - 2, 0, World.Rand.NextDouble() * 4 - 2);
                if (corpses.Count > i) corpses[i].Die(EnumDespawnReason.Removed);
                var risen = World.ClassRegistry.CreateEntity(type);
                risen.Pos.SetPos(at);
                risen.WatchedAttributes.SetLong("runeloreMaster", spawnedBy.EntityId);
                risen.WatchedAttributes.SetFloat("runeloreLifeLeft", lifetime);
                risen.WatchedAttributes.SetFloat("runeloreHealthMul", F("health", 1f));
                World.SpawnEntity(risen);
            }
            Tell("runelore:raise-done", count);
        }
    }

    /// <summary>Detonates corpses near the caster. effect: radius, burstRadius, damage, damageType.</summary>
    public class SpellCorpseBurst : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy != null) Burst();
            Die();
        }

        public override void OnTouchEntity(Entity entity) { }

        void Burst()
        {
            float r = F("radius", 10);
            var corpses = World.GetEntitiesAround(spawnedBy.Pos.XYZ, r, r, e => !e.Alive && e is EntityAgent && e is not EntityPlayer);
            if (corpses.Length == 0) { Tell("runelore:raise-nocorpse"); return; }
            float dmg = F("damage", 6) * Mul;
            float br = F("burstRadius", 3);
            foreach (var c in corpses.Take(I("maxCorpses", 4)))
            {
                foreach (var e in Around(c.Pos.XYZ, br, "enemies")) Hurt(e, dmg, DmgType("PiercingAttack"), 0.5f);
                c.Die(EnumDespawnReason.Removed);
            }
        }
    }

    /// <summary>Divination. effect: mode (life|ore|taint), radius.</summary>
    public class SpellScry : DataSpellEnt
    {
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (Server && spawnedBy is EntityAgent ag) Scry(ag);
            Die();
        }

        public override void OnTouchEntity(Entity entity) { }

        static string Dir(Vec3d from, Vec3d to)
        {
            double dx = to.X - from.X, dz = to.Z - from.Z;
            double ang = Math.Atan2(dx, -dz) * 180 / Math.PI;
            if (ang < 0) ang += 360;
            string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            return names[(int)Math.Round(ang / 45) % 8];
        }

        void Scry(EntityAgent caster)
        {
            string mode = S("mode", "life");
            int r = I("radius", 32);
            var lines = new List<string>();
            Vec3d at = caster.Pos.XYZ;
            if (mode == "ore")
            {
                var found = new Dictionary<string, (double dist, BlockPos pos)>();
                var ba = World.BlockAccessor;
                var c = caster.Pos.AsBlockPos;
                var tmp = new BlockPos(c.dimension);
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                        for (int dz = -r; dz <= r; dz++)
                        {
                            tmp.Set(c.X + dx, c.Y + dy, c.Z + dz);
                            var b = ba.GetBlock(tmp);
                            if (b?.Code == null || !b.Code.Path.StartsWith("ore-")) continue;
                            string kind = b.Variant["type"] ?? b.Code.Path;
                            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                            if (!found.TryGetValue(kind, out var prev) || d < prev.dist) found[kind] = (d, tmp.Copy());
                        }
                foreach (var (kind, v) in found.OrderBy(k => k.Value.dist))
                    lines.Add(Lang.Get("runelore:scry-ore", kind, (int)v.dist, Dir(at, v.pos.ToVec3d()), v.pos.Y - c.Y));
            }
            else if (mode == "taint")
            {
                foreach (var e in World.GetEntitiesAround(at, r, r, e => e.Alive && e != caster && RuneloreApi.GetTaint(e) >= 5))
                    lines.Add(Lang.Get("runelore:scry-taint", e.GetName(), (int)e.Pos.DistanceTo(at), Dir(at, e.Pos.XYZ), RuneloreApi.TaintBand(e)));
            }
            else
            {
                foreach (var g in World.GetEntitiesAround(at, r, r, e => e.Alive && e is EntityAgent && e != caster)
                    .GroupBy(e => e.GetName()).OrderByDescending(g => g.Count()))
                {
                    var near = g.OrderBy(e => e.Pos.SquareDistanceTo(at)).First();
                    lines.Add(Lang.Get("runelore:scry-life", g.Count(), g.Key, (int)near.Pos.DistanceTo(at), Dir(at, near.Pos.XYZ)));
                }
            }
            if (lines.Count == 0) lines.Add(Lang.Get("runelore:scry-nothing"));
            RuneloreApi.RaiseScry(caster, lines);
            if (caster is EntityPlayer ep && ep.Player is IServerPlayer sp)
                foreach (var l in lines.Take(12)) sp.SendMessage(GlobalConstants.GeneralChatGroup, l, EnumChatType.Notification);
        }
    }
}
