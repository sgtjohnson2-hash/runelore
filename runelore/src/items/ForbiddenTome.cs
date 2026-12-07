using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace runelore
{
    /// <summary>
    /// A forbidden tome. Studying it (hold right click) may teach a forbidden spell, or it may hurt you.
    /// Needs prior knowledge in the right school. Success or failure, it leaves taint.
    /// attributes: spell, school, requiredKnown, studySeconds.
    /// </summary>
    public class ItemForbiddenTome : Item
    {
        string Spell(ItemStack s) => s.Collectible.Attributes?["spell"].AsString() ?? "";
        string School(ItemStack s) => s.Collectible.Attributes?["school"].AsString("necromancy") ?? "necromancy";
        int Required(ItemStack s) => s.Collectible.Attributes?["requiredKnown"].AsInt(2) ?? 2;
        float StudySeconds(ItemStack s) => s.Collectible.Attributes?["studySeconds"].AsFloat(6f) ?? 6f;

        public override string GetHeldTpUseAnimation(ItemSlot activeHotbarSlot, Entity forEntity) => "eat";

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            handling = EnumHandHandling.PreventDefault;
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            return secondsUsed < StudySeconds(slot.Itemstack) + 0.2f;
        }

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (byEntity.World.Side != EnumAppSide.Server || slot.Itemstack == null) return;
            if (secondsUsed < StudySeconds(slot.Itemstack)) return;
            Study(byEntity, slot);
        }

        static void Tell(Entity e, string key, params object[] args)
        {
            if (e is EntityPlayer ep && ep.Player is IServerPlayer sp)
                sp.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get(key, args), EnumChatType.Notification);
        }

        /// <summary>Server: one attempt to learn from the tome in this slot. Usable by NPC scholars too.</summary>
        public static string Study(EntityAgent reader, ItemSlot slot)
        {
            var tome = slot.Itemstack.Collectible as ItemForbiddenTome;
            if (tome == null) return "nottome";
            var stack = slot.Itemstack;
            var world = reader.World;
            string spell = tome.Spell(stack);
            string school = tome.School(stack);
            if (RuneloreApi.GetSpell(reader.Api, spell) == null) { Tell(reader, "runelore:tome-disabled"); return "disabled"; }
            if (RuneloreApi.Knows(reader, spell)) { Tell(reader, "runelore:tome-known"); return "known"; }
            int have = RuneloreApi.CountKnownInSchool(reader, school);
            int need = tome.Required(stack);
            if (have < need)
            {
                Tell(reader, "runelore:tome-tooweak", Lang.Get("runelore:school-" + school), need);
                return "prereq";
            }

            float taint = RuneloreApi.GetTaint(reader);
            double chance = Math.Clamp(0.35 + 0.08 * (have - need) + taint / 400.0, 0.2, 0.85);
            RuneloreApi.AddTaint(reader, 4);

            if (world.Rand.NextDouble() < chance)
            {
                RuneloreApi.Learn(reader, spell);
                RuneloreApi.AddTaint(reader, 8);
                Tell(reader, "runelore:tome-success", Lang.Get("runelore:" + spell));
                slot.TakeOut(1);
                slot.MarkDirty();
                return "learned";
            }

            // Backlash.
            int roll = world.Rand.Next(4);
            switch (roll)
            {
                case 0:
                    reader.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Injury }, 4 + world.Rand.Next(7));
                    Tell(reader, "runelore:tome-backlash-wound");
                    break;
                case 1:
                    if (reader is EntityPlayer)
                    {
                        double st = reader.WatchedAttributes.GetDouble("temporalStability", 1);
                        reader.WatchedAttributes.SetDouble("temporalStability", Math.Max(0, st - 0.3));
                    }
                    Tell(reader, "runelore:tome-backlash-mind");
                    break;
                case 2:
                    reader.WatchedAttributes.SetFloat("intoxication", Math.Min(1.1f, reader.WatchedAttributes.GetFloat("intoxication") + 0.8f));
                    Tell(reader, "runelore:tome-backlash-sick");
                    break;
                default:
                    RuneloreApi.AddTaint(reader, 6);
                    Tell(reader, "runelore:tome-backlash-taint");
                    break;
            }
            if (world.Rand.NextDouble() < 0.3)
            {
                slot.TakeOut(1);
                slot.MarkDirty();
                Tell(reader, "runelore:tome-crumbles");
                return "lost";
            }
            return "failed";
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            var s = inSlot.Itemstack;
            dsc.AppendLine(Lang.Get("runelore:tome-info", Lang.Get("runelore:school-" + School(s)), Required(s)));
            dsc.AppendLine(Lang.Get("runelore:forbidden-warning"));
        }
    }
}
