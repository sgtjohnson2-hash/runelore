using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace runelore
{
    /// <summary>One timed spell effect on one entity. Built from a spell's "effect" JSON.</summary>
    public class RuneEffect
    {
        public string Code = "";
        public float Seconds;
        public Dictionary<string, float> Stats = new();
        /// <summary>Damage per second (negative heals).</summary>
        public float Dot;
        public EnumDamageType DotType = EnumDamageType.Poison;
        /// <summary>Hit points absorbed before damage goes through.</summary>
        public float Shield;
        /// <summary>Only absorb these damage types (null = all but heal).</summary>
        public EnumDamageType[]? ShieldTypes;
        public bool DeathWard;
        public bool BloodPact;
        public bool Harmful;
        public long SourceId;

        public static RuneEffect? FromJson(JsonObject? j, string fallbackCode)
        {
            if (j == null || !j.Exists) return null;
            var fx = new RuneEffect
            {
                Code = j["code"].AsString(fallbackCode),
                Seconds = j["seconds"].AsFloat(10),
                Dot = j["dot"].AsFloat(0),
                Shield = j["shield"].AsFloat(0),
                DeathWard = j["deathWard"].AsBool(false),
                BloodPact = j["bloodPact"].AsBool(false),
                Harmful = j["harmful"].AsBool(false),
            };
            if (Enum.TryParse(j["dotType"].AsString("Poison"), true, out EnumDamageType dt)) fx.DotType = dt;
            if (j["stats"].Exists) fx.Stats = j["stats"].AsObject<Dictionary<string, float>>() ?? new();
            if (j["shieldTypes"].Exists)
            {
                fx.ShieldTypes = (j["shieldTypes"].AsArray<string>() ?? Array.Empty<string>())
                    .Select(s => Enum.TryParse(s, true, out EnumDamageType t) ? t : EnumDamageType.Injury).ToArray();
            }
            if (fx.Dot > 0) fx.Harmful = true;
            return fx;
        }

        public RuneEffect Clone() => new RuneEffect
        {
            Code = Code, Seconds = Seconds, Stats = new(Stats), Dot = Dot, DotType = DotType, Shield = Shield,
            ShieldTypes = ShieldTypes, DeathWard = DeathWard, BloodPact = BloodPact, Harmful = Harmful, SourceId = SourceId
        };
    }

    /// <summary>
    /// Timed spell effects for any entity (players, animals, NPCs): stat changes, damage or healing over time,
    /// damage shields, death ward and blood pact. Server authoritative; players see a summary in the HUD.
    /// </summary>
    public class RuneloreEffects : EntityBehavior
    {
        public const string StatKey = "runeloreeffect";
        public const string WatchedKey = "runeloreFx";
        readonly List<RuneEffect> active = new();
        float accum;

        public RuneloreEffects(Entity entity) : base(entity) { }

        public override string PropertyName() => "runeloreeffects";

        public static RuneloreEffects Of(Entity e)
        {
            var b = e.GetBehavior<RuneloreEffects>();
            if (b == null)
            {
                b = new RuneloreEffects(e);
                e.AddBehavior(b);
            }
            return b;
        }

        public IReadOnlyList<RuneEffect> Active => active;

        public bool Has(string code) => active.Any(a => a.Code == code);

        public void Apply(RuneEffect fx)
        {
            if (entity.World.Side != EnumAppSide.Server) return;
            // Same effect refreshes rather than stacks.
            var existing = active.FirstOrDefault(a => a.Code == fx.Code);
            if (existing != null) Remove(existing);
            active.Add(fx);
            foreach (var (stat, val) in fx.Stats)
            {
                entity.Stats.Set(stat, StatKey + "-" + fx.Code, val, true);
            }
            if (fx.BloodPact) entity.WatchedAttributes.SetBool("runeloreBloodPact", true);
            Sync();
        }

        void Remove(RuneEffect fx)
        {
            active.Remove(fx);
            foreach (var stat in fx.Stats.Keys) entity.Stats.Remove(stat, StatKey + "-" + fx.Code);
            if (fx.BloodPact && !active.Any(a => a.BloodPact)) entity.WatchedAttributes.SetBool("runeloreBloodPact", false);
        }

        /// <summary>Removes harmful effects (cure) or all effects (dispel). Returns the number removed.</summary>
        public int Cleanse(bool harmfulOnly)
        {
            var list = active.Where(a => !harmfulOnly || a.Harmful).ToList();
            foreach (var fx in list) Remove(fx);
            if (list.Count > 0) Sync();
            return list.Count;
        }

        public override void OnGameTick(float dt)
        {
            if (entity.World.Side != EnumAppSide.Server || active.Count == 0) return;
            accum += dt;
            if (accum < 1f) return;
            float step = accum;
            accum = 0;
            bool changed = false;
            foreach (var fx in active.ToList())
            {
                if (fx.Dot != 0 && entity.Alive)
                {
                    var src = entity.World.GetEntityById(fx.SourceId);
                    if (fx.Dot > 0)
                    {
                        entity.ReceiveDamage(new DamageSource { Source = src != null ? EnumDamageSource.Entity : EnumDamageSource.Internal, CauseEntity = src, Type = fx.DotType }, fx.Dot * step);
                    }
                    else
                    {
                        entity.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Heal }, -fx.Dot * step);
                    }
                }
                fx.Seconds -= step;
                if (fx.Seconds <= 0 || (fx.Shield <= 0 && fx.Stats.Count == 0 && fx.Dot == 0 && !fx.DeathWard && !fx.BloodPact))
                {
                    Remove(fx);
                    changed = true;
                }
            }
            if (changed || entity is EntityPlayer) Sync();
        }

        public override void OnEntityReceiveDamage(DamageSource damageSource, ref float damage)
        {
            if (entity.World.Side != EnumAppSide.Server || damage <= 0 || damageSource.Type == EnumDamageType.Heal) return;
            foreach (var fx in active.Where(a => a.Shield > 0).ToList())
            {
                if (fx.ShieldTypes != null && !fx.ShieldTypes.Contains(damageSource.Type)) continue;
                float absorbed = Math.Min(fx.Shield, damage);
                fx.Shield -= absorbed;
                damage -= absorbed;
                if (fx.Shield <= 0 && fx.Stats.Count == 0) Remove(fx);
                if (damage <= 0) break;
            }
            var ward = active.FirstOrDefault(a => a.DeathWard);
            var hp = entity.GetBehavior<EntityBehaviorHealth>();
            if (ward != null && hp != null && damage >= hp.Health)
            {
                damage = Math.Max(0, hp.Health - 1);
                Remove(ward);
                RuneloreApi.AddTaint(entity, 5);
                entity.World.PlaySoundAt(new AssetLocation("runelore:sounds/spellcast"), entity, null, true, 24);
                if (entity is EntityPlayer ep && ep.Player is IServerPlayer sp)
                {
                    sp.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get("runelore:deathsdoor-saved"), EnumChatType.Notification);
                }
            }
            Sync();
        }

        public override void OnEntityDeath(DamageSource damageSourceForDeath)
        {
            foreach (var fx in active.ToList()) Remove(fx);
            Sync();
        }

        void Sync()
        {
            if (entity is not EntityPlayer) return;
            var tree = new TreeAttribute();
            foreach (var fx in active)
            {
                tree.SetFloat(fx.Code, Math.Max(0, fx.Seconds));
            }
            entity.WatchedAttributes[WatchedKey] = tree;
            entity.WatchedAttributes.MarkPathDirty(WatchedKey);
        }

        /// <summary>Client: labels for the status HUD.</summary>
        public static IEnumerable<string> ActiveLabels(Entity e)
        {
            if (e.WatchedAttributes[WatchedKey] is not ITreeAttribute tree) yield break;
            foreach (var (code, attr) in tree)
            {
                float s = (attr as FloatAttribute)?.value ?? 0;
                int sec = (int)s;
                yield return $"{Lang.Get("runelore:fx-" + code)} ({sec / 60}:{sec % 60:00})";
            }
        }
    }
}
