using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

namespace runelore.src.gui
{
    /// <summary>Small corner HUD listing active spell effects. Only shown while something is active.</summary>
    public class TempStatusHud : HudElement
    {
        string last = "";

        public TempStatusHud(ICoreClientAPI capi) : base(capi) { }

        public override bool Focusable => false;
        public override EnumDialogType DialogType => EnumDialogType.HUD;

        public void Refresh()
        {
            var us = capi.World?.Player?.Entity;
            if (us == null) return;
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, EntityFloatStats> entry in us.Stats)
            {
                if (!entry.Value.ValuesByKey.TryGetValue(PlayerTempBuffer.RunetempBuffKey, out var mod)) continue;
                int timeSec = (int)Math.Floor((us.Attributes.GetFloat(entry.Key) - capi.InWorldEllapsedMilliseconds) / 1000);
                string time = timeSec < 0 ? "?" : $"{timeSec / 60}:{timeSec % 60:00}";
                sb.AppendLine($"{Lang.Get("runelore:" + entry.Key)}: {(int)Math.Floor(mod.Value * 100)}% ({time})");
            }
            foreach (var fx in RuneloreEffects.ActiveLabels(us))
            {
                sb.AppendLine(fx);
            }
            string text = sb.ToString().TrimEnd();
            if (text.Length == 0)
            {
                if (IsOpened()) TryClose();
                last = "";
                return;
            }
            if (text != last || !IsOpened())
            {
                last = text;
                Compose(text);
                if (!IsOpened()) TryOpen();
            }
        }

        void Compose(string text)
        {
            int lines = text.Split('\n').Length;
            ElementBounds textB = ElementBounds.Fixed(0, 0, 260, 18 * lines + 4);
            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(6);
            bg.BothSizing = ElementSizing.FitToChildren;
            bg.WithChildren(textB);
            ElementBounds dlg = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightTop).WithFixedAlignmentOffset(-10, 180);
            SingleComposer = capi.Gui.CreateCompo("runelorestatus", dlg)
                .AddGameOverlay(bg, new double[] { 0, 0, 0, 0.35 })
                .AddStaticText(text, CairoFont.WhiteDetailText(), textB)
                .Compose();
        }

        public override bool TryClose() => base.TryClose();
    }
}
