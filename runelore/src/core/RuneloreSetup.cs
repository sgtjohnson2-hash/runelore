using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace runelore
{
    public partial class RuneloreMS
    {
        /// <summary>Starting knowledge per Runelore class: these schools' tier 1 and 2 spells.</summary>
        static readonly (string cls, string[] schools)[] ClassSchools =
        {
            ("runelore-evoker", new[] { "evocation" }),
            ("runelore-hearthwarden", new[] { "restoration" }),
            ("runelore-druid", new[] { "nature" }),
            ("runelore-wardkeeper", new[] { "abjuration", "enchantment" }),
            ("runelore-artificer", new[] { "transmutation", "conjuration" }),
            ("runelore-seer", new[] { "divination", "illusion" }),
            ("runelore-necromancer", new[] { "necromancy" }),
        };

        public static readonly string[] AllSchools = { "evocation", "restoration", "nature", "abjuration", "enchantment", "transmutation", "conjuration", "divination", "illusion", "necromancy" };

        void RegisterRuneloreClasses(ICoreAPI api)
        {
            api.RegisterEntity("runelorespellbolt", typeof(SpellBolt));
            api.RegisterEntity("runelorespellaura", typeof(SpellAura));
            api.RegisterEntity("runelorespellblink", typeof(SpellBlink));
            api.RegisterEntity("runelorespellraise", typeof(SpellRaise));
            api.RegisterEntity("runelorespellcorpseburst", typeof(SpellCorpseBurst));
            api.RegisterEntity("runelorespellscry", typeof(SpellScry));
            api.RegisterEntity("runelorespellattune", typeof(SpellAttune));
            api.RegisterEntity("runelorespellteleport", typeof(SpellTeleport));
            api.RegisterEntity("runelorespellportal", typeof(SpellPortal));
            api.RegisterEntity("runelorespellcloseportal", typeof(SpellClosePortal));
            api.RegisterEntity("runeloreportal", typeof(EntityPortal));
            api.RegisterEntityBehaviorClass("runeloreeffects", typeof(RuneloreEffects));
            api.RegisterEntityBehaviorClass("runelorerisen", typeof(EntityBehaviorRisen));
            api.RegisterEntityBehaviorClass("runeloremaster", typeof(EntityBehaviorRuneloreMaster));
            api.RegisterItemClass("runeloreforbiddentome", typeof(ItemForbiddenTome));
            AiTaskRegistry.Register<AiTaskRisenServe>("runelore-risenserve");
        }

        /// <summary>Server-only systems: class knowledge, stat bases, taint decay, tome loot.</summary>
        void StartRuneloreServer(ICoreServerAPI api)
        {
            api.Event.PlayerNowPlaying += player =>
            {
                var e = player.Entity;
                foreach (var school in AllSchools)
                {
                    if (!e.Stats.Any(s => s.Key == "runeloreSchool-" + school)) e.Stats.Set("runeloreSchool-" + school, "base", 1f, true);
                }
                if (!e.Stats.Any(s => s.Key == RMS_Stat_RuneChance)) e.Stats.Set(RMS_Stat_RuneChance, "base", 1f, true);
                GrantClassSpells(e);
            };

            // Class can be picked after joining (character creation), so check again shortly.
            api.Event.RegisterGameTickListener(dt =>
            {
                foreach (IServerPlayer p in api.World.AllOnlinePlayers.Cast<IServerPlayer>())
                {
                    if (p.Entity != null) GrantClassSpells(p.Entity);
                }
            }, 10000);

            // The calendar does not exist yet while mods start: begin counting on the first tick
            double lastHours = -1;
            api.Event.RegisterGameTickListener(dt =>
            {
                if (api.World.Calendar == null) return;
                double now = api.World.Calendar.TotalHours;
                if (lastHours < 0) { lastHours = now; return; }
                float decay = (float)((now - lastHours) / 24.0 * RMS_LoadedConfig.TaintDecayPerDay);
                lastHours = now;
                if (decay <= 0) return;
                foreach (var ent in api.World.LoadedEntities.Values)
                {
                    if (ent.WatchedAttributes.HasAttribute(RuneloreApi.TaintKey) && RuneloreApi.GetTaint(ent) > 0)
                        RuneloreApi.AddTaint(ent, -decay);
                }
            }, 60000);

            api.Event.DidBreakBlock += OnDidBreakBlock;
        }

        void GrantClassSpells(Entity e)
        {
            string cls = e.WatchedAttributes.GetString("characterClass", "");
            if (string.IsNullOrEmpty(cls) || !cls.StartsWith("runelore-")) return;
            if (e.WatchedAttributes.GetString("runeloreClassGranted", "") == cls) return;
            var entry = ClassSchools.FirstOrDefault(c => c.cls == cls);
            if (entry.schools == null) return;
            foreach (var spell in AllSpells.Where(s => !s.Forbidden && s.spellTier <= 2 && entry.schools.Contains(s.School)))
            {
                RuneloreApi.Learn(e, spell.Code);
            }
            e.WatchedAttributes.SetString("runeloreClassGranted", cls);
        }

        void OnDidBreakBlock(IServerPlayer byPlayer, int oldblockId, BlockSelection blockSel)
        {
            if (!RMS_LoadedConfig.ForbiddenKnowledge) return;
            var block = runeSApi.World.GetBlock(oldblockId);
            if (block?.Code == null || !block.Code.Path.StartsWith("lootvessel")) return;
            if (runeSApi.World.Rand.NextDouble() >= RMS_LoadedConfig.ForbiddenTomeVesselChance) return;
            var tomes = runeSApi.World.Items.Where(i => i?.Code != null && i.Code.Domain == "runelore" && i.Code.Path.StartsWith("forbiddentome-")).ToArray();
            if (tomes.Length == 0) return;
            var item = tomes[runeSApi.World.Rand.Next(tomes.Length)];
            runeSApi.World.SpawnItemEntity(new ItemStack(item), blockSel.Position.ToVec3d().Add(0.5, 0.5, 0.5));
        }
    }
}
