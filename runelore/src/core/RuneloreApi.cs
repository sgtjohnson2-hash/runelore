using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace runelore
{
    /// <summary>
    /// Server-side entry points for casting, spell knowledge, schools and taint.
    /// Works for players and for any other EntityAgent (NPC mages), so AI factions
    /// cast through exactly the same rules and costs as players.
    /// </summary>
    public static class RuneloreApi
    {
        public const string KnowledgeKey = "RMSKnownSpells";
        public const string TaintKey = "runeloreTaint";
        public const string NextCastKey = "runespellnextcasttime";
        public const string SelectedKey = "runespellselected";

        /// <summary>
        /// Extra item slots a mod can expose as a reagent source for non-player casters,
        /// e.g. an NPC's backpack. Return null or empty when the entity is not yours.
        /// </summary>
        public static readonly List<System.Func<EntityAgent, IEnumerable<ItemSlot>>> ReagentSources = new();

        /// <summary>
        /// Faction hooks: return true (ally), false (enemy) or null (no opinion) for caster vs other.
        /// The first non-null answer wins. Lets AI faction mods keep spells off their own people.
        /// </summary>
        public static readonly List<System.Func<Entity, Entity, bool?>> AllyResolvers = new();

        /// <summary>Raised when a divination spell reports what it found (caster, lines of text).</summary>
        public static event Action<EntityAgent, List<string>>? OnScry;

        internal static void RaiseScry(EntityAgent caster, List<string> lines) => OnScry?.Invoke(caster, lines);

        public static bool IsAlly(Entity caster, Entity other)
        {
            if (caster == null || other == null) return false;
            if (caster.EntityId == other.EntityId) return true;
            foreach (var r in AllyResolvers)
            {
                bool? v = null;
                try { v = r(caster, other); } catch { }
                if (v.HasValue) return v.Value;
            }
            long master = other.WatchedAttributes.GetLong("runeloreMaster", 0);
            if (master == caster.EntityId) return true;
            long casterMaster = caster.WatchedAttributes.GetLong("runeloreMaster", 0);
            if (casterMaster != 0 && (casterMaster == other.EntityId || casterMaster == other.WatchedAttributes.GetLong("runeloreMaster", 0))) return true;
            if (caster is EntityPlayer && other is EntityPlayer)
            {
                var sapi = caster.Api as ICoreServerAPI;
                return sapi == null || !sapi.Server.Config.AllowPvP;
            }
            return false;
        }

        /// <summary>Spell damage multiplier for a caster and school (magic damage stat x school stat x config).</summary>
        public static float DamageMul(Entity caster, string school)
        {
            float m = caster?.Stats.GetBlended(RuneloreMS.RMS_Stat_MagicDamage) ?? 1f;
            m *= caster?.Stats.GetBlended("runeloreSchool-" + school) ?? 1f;
            m *= ms(caster!.Api)?.RMS_LoadedConfig?.GlobalMagicDamageMultiplier ?? 1f;
            return m;
        }

        /// <summary>Raised on the server after a successful cast, before the spell entity spawns.</summary>
        public static event Action<EntityAgent, BaseRuneSpell>? OnSpellCast;

        /// <summary>Raised when an entity learns a spell (by scroll, tome, class or API).</summary>
        public static event Action<Entity, BaseRuneSpell>? OnSpellLearned;

        static RuneloreMS? ms(ICoreAPI api) => api.ModLoader.GetModSystem<RuneloreMS>();

        public static BaseRuneSpell? GetSpell(ICoreAPI api, string code) => ms(api)?.AllSpells.Find(s => s.Code == code);

        public static IEnumerable<BaseRuneSpell> SpellsOfSchool(ICoreAPI api, string school) =>
            ms(api)?.AllSpells.Where(s => s.School == school) ?? Enumerable.Empty<BaseRuneSpell>();

        // ---------------- knowledge ----------------

        public static string[] KnownSpells(Entity entity)
        {
            if (entity.Api is ICoreServerAPI && entity is EntityPlayer ep && ep.Player is IServerPlayer sp)
            {
                byte[] data = sp.GetModdata(KnowledgeKey);
                if (data != null) return SerializerUtil.Deserialize<string[]>(data) ?? Array.Empty<string>();
            }
            return entity.WatchedAttributes.GetStringArray(KnowledgeKey) ?? Array.Empty<string>();
        }

        public static bool Knows(Entity entity, string spellCode) => KnownSpells(entity).Contains(spellCode);

        public static void SetKnownSpells(Entity entity, string[] spells)
        {
            spells = spells.Distinct().ToArray();
            if (entity is EntityPlayer ep && ep.Player is IServerPlayer sp)
            {
                sp.SetModdata(KnowledgeKey, SerializerUtil.Serialize(spells));
            }
            entity.WatchedAttributes.SetStringArray(KnowledgeKey, spells);
            entity.WatchedAttributes.MarkPathDirty(KnowledgeKey);
        }

        /// <returns>true if the spell was new.</returns>
        public static bool Learn(Entity entity, string spellCode)
        {
            var spell = GetSpell(entity.Api, spellCode);
            if (spell == null) return false;
            string[] known = KnownSpells(entity);
            if (known.Contains(spellCode)) return false;
            SetKnownSpells(entity, known.Append(spellCode).ToArray());
            OnSpellLearned?.Invoke(entity, spell);
            return true;
        }

        public static int CountKnownInSchool(Entity entity, string school)
        {
            var api = entity.Api;
            return KnownSpells(entity).Count(code => GetSpell(api, code)?.School == school);
        }

        // ---------------- taint (forbidden knowledge) ----------------

        public static float GetTaint(Entity entity) => entity.WatchedAttributes.GetFloat(TaintKey, 0);

        public static void AddTaint(Entity entity, float amount)
        {
            float v = GameMath.Clamp(GetTaint(entity) + amount, 0, 100);
            entity.WatchedAttributes.SetFloat(TaintKey, v);
            entity.WatchedAttributes.MarkPathDirty(TaintKey);
        }

        /// <summary>Taint band used by other mods (e.g. a holy order that hunts the tainted): 0 none, 1 faint, 2 marked, 3 damned.</summary>
        public static int TaintBand(Entity entity)
        {
            float t = GetTaint(entity);
            return t < 5 ? 0 : t < 30 ? 1 : t < 70 ? 2 : 3;
        }

        // ---------------- casting ----------------

        public static bool IsOnCooldown(Entity caster) =>
            caster.Attributes.GetLong(NextCastKey) > caster.World.ElapsedMilliseconds;

        public static long CooldownLeftMs(Entity caster) =>
            Math.Max(0, caster.Attributes.GetLong(NextCastKey) - caster.World.ElapsedMilliseconds);

        static bool IsCreative(Entity e) => e is EntityPlayer ep && ep.Player?.WorldData.CurrentGameMode == EnumGameMode.Creative;

        public static IEnumerable<ItemSlot> CasterSlots(EntityAgent caster)
        {
            var list = new List<ItemSlot>();
            caster.WalkInventory(slot => { if (slot != null) list.Add(slot); return true; });
            if (caster is not EntityPlayer)
            {
                if (caster.LeftHandItemSlot != null) list.Add(caster.LeftHandItemSlot);
                if (caster.RightHandItemSlot != null) list.Add(caster.RightHandItemSlot);
                foreach (var src in ReagentSources)
                {
                    IEnumerable<ItemSlot>? extra = null;
                    try { extra = src(caster); } catch { }
                    if (extra != null) list.AddRange(extra.Where(e => e != null));
                }
            }
            return list;
        }

        static bool Matches(string wanted, string code) =>
            wanted.Contains('*') ? WildcardUtil.Match(wanted, code) : wanted == code;

        static bool HeldEndless(EntityAgent caster, string wanted)
        {
            foreach (var slot in new[] { caster.LeftHandItemSlot, caster.RightHandItemSlot })
            {
                var attr = slot?.Itemstack?.ItemAttributes?["magicAttributes"]?["endless"];
                if (attr == null || !attr.Exists) continue;
                foreach (var e in attr.AsArray<string>() ?? Array.Empty<string>())
                    if (Matches(wanted, e)) return true;
            }
            return false;
        }

        /// <summary>
        /// Finds reagents for a spell. Returns null if anything is missing.
        /// Reagents are summed across stacks, so 4 runes split over two slots count.
        /// </summary>
        public static Dictionary<ItemSlot, int>? FindReagents(EntityAgent caster, BaseRuneSpell spell)
        {
            var take = new Dictionary<ItemSlot, int>();
            if (spell.Reagents == null) return take;
            var slots = CasterSlots(caster).Where(s => s?.Itemstack != null).Distinct().ToList();
            foreach (var (wanted, amount) in spell.Reagents)
            {
                if (HeldEndless(caster, wanted)) continue;
                int need = amount;
                foreach (var slot in slots)
                {
                    if (need <= 0) break;
                    if (!Matches(wanted, slot.Itemstack.Collectible.Code.ToString())) continue;
                    int already = take.TryGetValue(slot, out int a) ? a : 0;
                    int avail = slot.Itemstack.StackSize - already;
                    if (avail <= 0) continue;
                    int t = Math.Min(avail, need);
                    take[slot] = already + t;
                    need -= t;
                }
                if (need > 0) return null;
            }
            return take;
        }

        public static void ConsumeReagents(Dictionary<ItemSlot, int> take)
        {
            foreach (var (slot, amount) in take)
            {
                slot.TakeOut(amount);
                slot.MarkDirty();
            }
        }

        /// <summary>
        /// Casts a spell for any living agent. Checks knowledge, cooldown and reagents, consumes reagents
        /// (unless the free-cast stat rolls), starts the cooldown and spawns the spell. Server side only.
        /// The caster's current yaw and pitch are the aim, so turn the NPC to face its target first.
        /// </summary>
        public static bool TryCast(EntityAgent caster, string spellCode, out string failReason, bool requireKnown = true)
        {
            failReason = "";
            var api = caster.Api;
            if (api is not ICoreServerAPI sapi) { failReason = "client"; return false; }
            if (!caster.Alive) { failReason = "dead"; return false; }
            var spell = GetSpell(api, spellCode);
            if (spell == null || !spell.Enabled) { failReason = "nospell"; return false; }
            bool creative = IsCreative(caster);
            if (requireKnown && !creative && !Knows(caster, spellCode)) { failReason = "unknown"; return false; }
            if (IsOnCooldown(caster)) { failReason = "cooldown"; return false; }

            bool bloodPact = caster.WatchedAttributes.GetBool("runeloreBloodPact");
            Dictionary<ItemSlot, int>? take = creative ? new() : FindReagents(caster, spell);
            float healthCost = 0;
            if (take == null)
            {
                if (!bloodPact) { failReason = "reagents"; return false; }
                // Blood pact: pay in health instead of runes (forbidden).
                healthCost = 2f * spell.spellTier + 1;
                var hp = caster.GetBehavior<Vintagestory.GameContent.EntityBehaviorHealth>();
                if (hp == null || hp.Health <= healthCost + 1) { failReason = "reagents"; return false; }
                take = new();
            }

            bool free = caster.Stats.GetBlended(RuneloreMS.RMS_Stat_RuneChance) - 1f > caster.World.Rand.NextDouble();
            if (!free) ConsumeReagents(take);
            if (healthCost > 0)
            {
                caster.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Injury }, healthCost);
                AddTaint(caster, 0.5f);
            }

            ms(api)!.SetCastDelay(caster, spell);
            OnSpellCast?.Invoke(caster, spell);
            if (spell.Forbidden) AddTaint(caster, spell.TaintPerCast);

            SpawnSpell(caster, spell, free);
            return true;
        }

        internal static void SpawnSpell(EntityAgent caster, BaseRuneSpell spell, bool free)
        {
            var world = caster.World;
            EntityProperties? type = world.GetEntityType(new AssetLocation("runelore", spell.EntityCode ?? spell.Code));
            if (type == null)
            {
                world.Logger.Error("[Runelore] No entity type for spell {0}", spell.Code);
                return;
            }
            if (world.ClassRegistry.CreateEntity(type) is not BaseRuneEnt ent) return;
            ent.spawnedBy = caster;
            ent.ourSpell = spell;
            ent.freeCasted = free;
            Vec3d pos = caster.Pos.XYZ.AddCopy(0, caster.LocalEyePos.Y, 0);
            Vec3d ahead = pos.AheadCopy(1, caster.Pos.Pitch, caster.Pos.Yaw);
            float speed = spell.Attributes?["effect"]?["speed"].AsFloat(0.55f) ?? 0.55f;
            ent.Pos.SetPos(caster.Pos.BehindCopy(0.21f).XYZ.Add(0, caster.LocalEyePos.Y, 0));
            ent.Pos.Motion.Set((ahead - pos) * speed);
            ent.World = world;
            ent.SetRotation();
            world.PlaySoundAt(new AssetLocation("runelore:sounds/spellcast"), caster, null, true, 16f);
            world.SpawnPriorityEntity(ent);
        }

        /// <summary>Where the caster's teleport and portals lead (set by the "attune" spell, or here by AI mods).</summary>
        public static Vec3d? GetAnchor(Entity caster) => Portals.Anchor(caster);
        public static void SetAnchor(Entity caster, Vec3d at) => Portals.SetAnchor(caster, at);
        /// <summary>The caster has a portal open now.</summary>
        public static bool HasOpenPortal(Entity caster) => Portals.OpenPairOf(caster) != 0;
        /// <summary>The near and far ends of the caster's open portal, if any (null while the far side loads).</summary>
        public static (Vec3d near, Vec3d far)? OpenPortalEnds(Entity caster)
        {
            long pair = Portals.OpenPairOf(caster);
            if (pair == 0 || !Portals.Open.TryGetValue(pair, out var p)) return null;
            var a = caster.World.GetEntityById(p.a); var b = caster.World.GetEntityById(p.b);
            if (a == null) return null;
            return (a.Pos.XYZ, b?.Pos.XYZ ?? a.Pos.XYZ);
        }
        /// <summary>Close the caster's portal without a cast (the caster lets it go). True if one was open.</summary>
        public static bool ClosePortal(Entity caster) => Portals.Close(caster.Api, caster);

        public static string FailMessage(string reason) => reason switch
        {
            "cooldown" => Lang.Get("runelore:cast-fail-toosoon"),
            "reagents" => Lang.Get("runelore:cast-fail"),
            "unknown" => Lang.Get("runelore:cast-fail-unknown"),
            _ => Lang.Get("runelore:cast-fail-generic")
        };
    }
}
