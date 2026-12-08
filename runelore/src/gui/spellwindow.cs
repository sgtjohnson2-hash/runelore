using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace runelore
{
    /// <summary>Spellbook: pick the spell the cast key fires. Vanilla GUI, no extra dependency.</summary>
    public class SpellWindow : GuiDialog
    {
        public static readonly string[] Schools = { "all", "evocation", "restoration", "nature", "abjuration", "enchantment", "transmutation", "conjuration", "divination", "illusion", "necromancy" };
        const int PerPage = 10;

        int schoolIdx;
        int tier; // 0 = all
        int page;

        public override string ToggleKeyCombinationCode => "runeloretogglespell";

        public SpellWindow(ICoreClientAPI capi) : base(capi) { }

        RuneloreMS RMS => capi.ModLoader.GetModSystem<RuneloreMS>();

        public void Toggle()
        {
            if (IsOpened()) TryClose();
            else
            {
                RMS.capi_Runechannel?.SendPacket(new CTS_SpellsPls());
                TryOpen();
            }
        }

        public override void OnGuiOpened()
        {
            Compose();
            base.OnGuiOpened();
        }

        List<BaseRuneSpell> Visible()
        {
            var us = capi.World.Player.Entity;
            string[] known = us.WatchedAttributes.GetStringArray(RuneloreMS.RMS_SpellKnowledge) ?? Array.Empty<string>();
            bool creative = capi.World.Player.WorldData.CurrentGameMode == EnumGameMode.Creative;
            IEnumerable<BaseRuneSpell> list = RMS.AllSpells.Where(s => creative || known.Contains(s.Code));
            if (schoolIdx > 0) list = list.Where(s => s.School == Schools[schoolIdx]);
            if (tier > 0) list = list.Where(s => s.spellTier == tier);
            return list.OrderBy(s => s.School).ThenBy(s => s.spellTier).ThenBy(s => Lang.Get("runelore:" + s.Code)).ToList();
        }

        void Compose()
        {
            var spells = Visible();
            int pages = Math.Max(1, (int)Math.Ceiling(spells.Count / (double)PerPage));
            page = Math.Clamp(page, 0, pages - 1);
            string selected = capi.World.Player.Entity.Attributes.GetString(RuneloreApi.SelectedKey, null);

            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            ElementBounds dlg = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            var c = capi.Gui.CreateCompo("runelorespellbook", dlg)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar(Lang.Get("runelore:spellbook-title"), () => TryClose())
                .BeginChildElements(bg);

            double y = 30;
            var font = CairoFont.WhiteSmallText();
            c.AddSmallButton(Lang.Get("runelore:school-" + Schools[schoolIdx]), () => { schoolIdx = (schoolIdx + 1) % Schools.Length; page = 0; Compose(); return true; }, ElementBounds.Fixed(0, y, 170, 24), EnumButtonStyle.Small, "school");
            c.AddSmallButton(tier == 0 ? Lang.Get("runelore:tier-all") : Lang.Get("runelore:tier-n", tier), () => { tier = (tier + 1) % 6; page = 0; Compose(); return true; }, ElementBounds.Fixed(180, y, 110, 24), EnumButtonStyle.Small, "tier");
            c.AddSmallButton("<", () => { page--; Compose(); return true; }, ElementBounds.Fixed(300, y, 30, 24), EnumButtonStyle.Small, "prev");
            c.AddStaticText($"{page + 1}/{pages}", font, EnumTextOrientation.Center, ElementBounds.Fixed(332, y + 3, 50, 24));
            c.AddSmallButton(">", () => { page++; Compose(); return true; }, ElementBounds.Fixed(384, y, 30, 24), EnumButtonStyle.Small, "next");
            y += 34;

            var e = capi.World.Player.Entity;
            float taint = RuneloreApi.GetTaint(e);
            string stats = Lang.Get("runelore:magicdamagestat") + (int)(e.Stats.GetBlended(RuneloreMS.RMS_Stat_MagicDamage) * 100f) + "%   "
                + Lang.Get("runelore:magiccdreduction") + (int)(e.Stats.GetBlended(RuneloreMS.RMS_Stat_CDTime) * 100f) + "%   "
                + Lang.Get("runelore:freecastchance") + (int)Math.Max(0, (e.Stats.GetBlended(RuneloreMS.RMS_Stat_RuneChance) - 1f) * 100f) + "%"
                + (taint > 0.5f ? "   " + Lang.Get("runelore:taint-stat", (int)taint) : "");
            c.AddStaticText(stats, CairoFont.WhiteDetailText(), ElementBounds.Fixed(0, y, 520, 20));
            y += 26;

            if (spells.Count == 0)
            {
                c.AddStaticText(Lang.Get("runelore:spellbook-empty"), font, ElementBounds.Fixed(0, y, 520, 24));
                y += 30;
            }
            int i = 0;
            foreach (var s in spells.Skip(page * PerPage).Take(PerPage))
            {
                string code = s.Code;
                var iconB = ElementBounds.Fixed(0, y, 32, 32);
                c.AddImage(iconB, new AssetLocation("runelore", "textures/spellicons/" + (s.imgPath ?? "blank") + ".png"));
                string label = (code == selected ? "> " : "") + Lang.Get("runelore:" + code) + "  (" + Lang.Get("runelore:school-" + s.School) + ", " + Lang.Get("runelore:tier-n", s.spellTier) + ")" + (s.Forbidden ? " *" : "");
                var btnB = ElementBounds.Fixed(40, y + 2, 480, 28);
                c.AddButton(label, () => { Select(code); return true; }, btnB, CairoFont.WhiteSmallText(), EnumButtonStyle.Normal, EnumTextOrientation.Left, "spell" + i);
                c.AddHoverText(Tooltip(s), CairoFont.WhiteDetailText(), 340, btnB.FlatCopy(), "hover" + i);
                y += 36;
                i++;
            }

            SingleComposer = c.EndChildElements().Compose();
        }

        string Tooltip(BaseRuneSpell s)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Lang.Get("runelore:" + s.langCode));
            sb.AppendLine();
            sb.AppendLine(Lang.Get("runelore:requires"));
            for (int j = 0; j < s.Reagents.Count; j++)
            {
                string name = j < s.ReagNames.Length ? Lang.Get(s.ReagNames[j]) : s.Reagents.ElementAt(j).Key;
                sb.AppendLine("  " + name + " x" + s.Reagents.ElementAt(j).Value);
            }
            sb.AppendLine(Lang.Get("runelore:cooldown-s", s.CooldownMS < 1000 ? "<1" : (s.CooldownMS / 1000).ToString()));
            if (s.Forbidden) sb.AppendLine(Lang.Get("runelore:forbidden-warning"));
            return sb.ToString();
        }

        void Select(string spell)
        {
            capi.Network.GetChannel(RuneloreMS.RMS_Net_Channel).SendPacket(new CTS_SelectPacket
            {
                byPlayerID = capi.World.Player.Entity.EntityId,
                spellID = spell
            });
            capi.World.Player.Entity.Attributes.SetString(RuneloreApi.SelectedKey, spell);
            capi.ShowChatMessage(Lang.Get("runelore:spell-selected", Lang.Get("runelore:" + spell)));
            TryClose();
        }
    }
}
