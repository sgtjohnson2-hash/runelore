# Runelore

Rune magic for Vintage Story 1.22.7. Mod ID `runelore`.

Runelore is a fork of [RuneStory](https://mods.vintagestory.at/show/mod/8384) by **Len Kagamine**
([source](https://github.com/V2LenKagamine/LensVintageModding), MIT). All of RuneStory's runes, altars,
pylons, wands, research scrolls and its original spells are here; the git history of the original
`runestory` folder is kept. Runelore uses a new mod ID so it never clashes with the original.

## What Runelore adds

- **Ten schools of magic**: Evocation, Restoration, Nature, Abjuration, Enchantment, Transmutation,
  Conjuration, Divination, Illusion and Necromancy. Every spell, old and new, belongs to one.
- **42 new spells** (91 in total), for example Frost Lance, Chain Lightning, Meteor, Regeneration, Cure,
  Sanctuary, Entangle, Barkskin, Ward, Dispel, Haste, Fortify, Weaken, Phase Door, Sense Life,
  Earthsense, Veil, Bewilder, Drain Life, Bone Spear, Wither, Raise Dead, Corpse Burst, Soul Harvest
  and Plague Cloud.
- **Seven mage classes** at character creation: Evoker, Hearthwarden, Druid, Wardkeeper, Artificer,
  Seer and Necromancer. Each starts knowing its schools' tier 1 and 2 spells and casts them stronger.
- **Necromancy and the risen dead.** Raise Dead turns a nearby corpse into a servant that guards its
  master, fights whoever attacks the master or itself, attacks hostile creatures nearby and crumbles
  after a few minutes (config). One caster holds at most three (config).
- **Forbidden knowledge.** Seven forbidden spells (Soul Rend, Raise Horde, Death's Door, Blood Pact,
  Void Step, Wither Blight, Void Gaze) are never taught by scrolls. They come only from forbidden
  tomes, found rarely in ruin loot vessels. Studying needs prior knowledge in the school, can fail
  painfully and may destroy the tome.
- **Taint.** Studying tomes and casting forbidden spells leaves taint (0 to 100) on the caster. It fades
  slowly. Sense Taint reveals it, Purify scrubs some away, and other mods can read it.
- **Timed effects for any creature**: slows, damage over time, regeneration, damage shields, stat
  buffs and debuffs, death ward. The HUD shows a player's active effects.
- **No VSImGui dependency.** The spellbook and status HUD use the vanilla GUI.

## Fixes over RuneStory 1.0.0-rc.1

- The free-cast chance from gear never triggered (the check was inverted). It works now.
- Spells learned beyond the defaults were overwritten on the client at login.
- War Cry did not buff the caster.
- The global cooldown multiplier was truncated to a whole number (0.5 became 0).
- Reagents split across several stacks were not counted together.
- A crash when a buffed player died (list modified while iterating).
- Superheat and Desecrate crashed when cast by a non-player.
- Removed the dependency on VintagestoryLib internals for the pylon model.

## For modders: casting from NPCs

Everything goes through `runelore.RuneloreApi` on the server:

```csharp
RuneloreApi.Learn(npc, "frostlance");
npc.Pos.Yaw = ...; npc.Pos.Pitch = ...;           // aim first
if (!RuneloreApi.TryCast(npc, "frostlance", out string why)) { /* "reagents", "cooldown", ... */ }
```

- NPCs pay the same runes and cooldowns as players. Reagents come from `WalkInventory`, the hands,
  and any extra slots you register in `RuneloreApi.ReagentSources`.
- `RuneloreApi.AllyResolvers` lets a faction mod say who counts as an ally, so heals and auras land on
  friends and bolts skip them.
- `RuneloreApi.GetTaint`, `TaintBand` and `AddTaint` expose taint. `OnSpellCast`, `OnSpellLearned`
  and `OnScry` are events.
- `ItemForbiddenTome.Study(reader, slot)` lets an NPC scholar attempt a tome.

## Config (`ModConfig/runelore_common.json`)

`GlobalMagicDamageMultiplier`, `GlobalMagicCoolDownMultiplier`, `LevelUnlockedByDefault`,
`ForbiddenKnowledge` (false removes forbidden spells and tomes), `ForbiddenTomeVesselChance`,
`TaintDecayPerDay`, `RisenLifetimeSeconds`, `MaxRisenPerCaster`.

## Building

Needs the .NET 10 SDK and a Vintage Story 1.22.7 install. Set `VINTAGE_STORY` to the install folder:

```sh
VINTAGE_STORY=/path/to/vintagestory dotnet build runelore/runelore.csproj -c Release
```

## Credits and license

MIT. Original RuneStory code and art by Len Kagamine. Risen model adapted from The Murmur.
Spell icons for new spells are recoloured from RuneStory's icons.
