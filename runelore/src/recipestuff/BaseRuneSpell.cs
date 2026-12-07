using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using JsonObject = Vintagestory.API.Datastructures.JsonObject;

namespace runelore
{
    public class BaseRuneSpell : IByteSerializable, BaseRuneI<BaseRuneSpell>
    {
        public string Code { get; set; }

        public bool Enabled { get; set; }

        [JsonProperty]
        [JsonConverter(typeof(JsonAttributesConverter))]
        public JsonObject Attributes { get; set; }

        public Dictionary<string, int> Reagents;

        public string[] ReagNames;

        public string ElementalType { get; set; }
        Dictionary<string, int> BaseRuneI<BaseRuneSpell>.Reagents => Reagents;
        string[] BaseRuneI<BaseRuneSpell>.ReagNames => ReagNames;
        public string langCode { get; set; }
        public string spellType { get; set; }
        public int spellTier { get; set; }
        public string imgPath { get; set; }

        public int CooldownMS { get; set; }

        /// <summary>School of magic: evocation, restoration, nature, abjuration, enchantment, transmutation, conjuration, divination, illusion, necromancy.</summary>
        public string School { get; set; } = "evocation";

        /// <summary>Forbidden spells are never taught by scrolls or defaults; only by forbidden tomes.</summary>
        public bool Forbidden { get; set; }

        public float TaintPerCast { get; set; }

        /// <summary>Entity type to spawn (runelore domain). Defaults to the spell code.</summary>
        public string? EntityCode { get; set; }

        public BaseRuneI<BaseRuneSpell> Clone() 
        {
            Dictionary<string, int> reagClone = new(Reagents.Count);
            string[] namesclone = new string[ReagNames.Length];

            for (int i = 0; i < Reagents.Count; i++) { reagClone.Add(Reagents.ElementAt(i).Key, Reagents.ElementAt(i).Value); }
            for (int i = 0; i < ReagNames.Length; i++) { namesclone[i] = ReagNames[i]; }
            return new BaseRuneSpell { Code = this.Code, Enabled = this.Enabled, imgPath = imgPath, Attributes = this.Attributes, Reagents = reagClone ,ReagNames = namesclone,langCode= langCode,CooldownMS = this.CooldownMS,ElementalType = ElementalType ?? "none",spellType = spellType ?? "util",spellTier = spellTier, School = School, Forbidden = Forbidden, TaintPerCast = TaintPerCast, EntityCode = EntityCode};
        }

        public bool SatisfiesAsIngredient(int index, ItemStack inputStack)
        {
            if (Reagents.ElementAt(index).ToString().Contains('*'))
            {
                return WildcardUtil.Match(new AssetLocation(Reagents.ElementAt(index).Key), inputStack.Collectible.Code);
            }
            else
            {
                return Reagents.ElementAt(index).Key == inputStack.Collectible.Code.ToString();
            }
        }

        public bool Resolve(IWorldAccessor world,string errSrc)
        {
            if(Attributes!= null)
            {
                if (Attributes["reagents"].Exists)
                {
                    Reagents = Attributes["reagents"].AsObject<Dictionary<string, int>>();
                }
                if (Attributes["reagentnames"].Exists)
                {
                    ReagNames = Attributes["reagentnames"].AsObject<string[]>();
                }
                if (Attributes["spelltier"].Exists)
                {
                    spellTier = Attributes["spelltier"].AsObject<int>();
                }
                if (Attributes["elementType"].Exists){
                    ElementalType = Attributes["elementType"].AsObject<string>();
                }
                else
                {
                    ElementalType = "none";
                }
                if (Attributes["langCode"].Exists)
                {
                    langCode = Attributes["langCode"].AsObject<string>();
                }
                else
                {
                    langCode = "nodsc";
                }

                if (Attributes["cooldownms"].Exists)
                {
                    CooldownMS = Attributes["cooldownms"].AsObject<int>();
                }
                else
                {
                    CooldownMS = 1000;
                }

                School = Attributes["school"].AsString(DefaultSchool(Code, ElementalType));
                Forbidden = Attributes["forbidden"].AsBool(false);
                TaintPerCast = Attributes["taintPerCast"].AsFloat(Forbidden ? 2f : 0f);
                EntityCode = Attributes["entity"].AsString(null);

                if (Attributes["spelltype"].Exists)
                {
                    spellType = Attributes["spelltype"].AsObject<string>();
                }
                else
                {
                    spellType = "util";
                }
            }
            return true;
        }

        /// <summary>Schools for the original RuneStory spells, which carry no school attribute.</summary>
        public static string DefaultSchool(string code, string element)
        {
            if (element != null && element != "none") return "evocation";
            switch (code)
            {
                case "healself": case "healother": case "groupheal": case "saveself": case "saveother": case "goodberry":
                    return "restoration";
                case "fertilize": case "flowerfield": case "growsapling": case "sproutcutting": case "foragespell": case "enticebees": case "wormspell":
                    return "nature";
                case "watercloak":
                    return "abjuration";
                case "warcry": case "invoketrust": case "predatoryaura": case "dwarfbless": case "windfeet":
                    return "enchantment";
                case "refine": case "superheat": case "stickmake": case "menditem": case "bonestopeaches": case "rockblast":
                    return "transmutation";
                case "magelight": case "windstore":
                    return "conjuration";
                case "desecrate":
                    return "necromancy";
            }
            return "evocation";
        }

        public void ToBytes(BinaryWriter writer)
        {
            writer.Write(Code != null);
            if (Code != null) { writer.Write(Code); }
            writer.Write(imgPath ?? "bad");
            writer.Write(Attributes != null);
            if (Attributes != null)
            {
                writer.Write(Attributes.Token.ToString());
            }
            writer.Write(Reagents.Count);
            for (int i = 0; i < Reagents.Count; i++)
            {
                writer.Write(Reagents.ElementAt(i).Key);
                writer.Write(Reagents.ElementAt(i).Value);
            }
            writer.Write(ReagNames.Length);
            for (int i = 0; i < ReagNames.Length; i++)
            {
                writer.Write(ReagNames[i]);
            }
            writer.Write(langCode ?? "nodsc");
            writer.Write(ElementalType ?? "none");
            writer.Write(spellType ?? "util");
            writer.Write(spellTier);
            writer.Write(CooldownMS);
            writer.Write(School ?? "evocation");
            writer.Write(Forbidden);
            writer.Write(TaintPerCast);
            writer.Write(EntityCode ?? "");
            writer.Write(Enabled);
        }
        public void FromBytes(BinaryReader reader, IWorldAccessor resolver)
        {
            Code = reader.ReadBoolean() ? reader.ReadString() : null;
            imgPath = reader.ReadString();
            Attributes = reader.ReadBoolean() ? new JsonObject(JToken.Parse(reader.ReadString())) : null;
            int reagsize = reader.ReadInt32();
            Reagents = new Dictionary<string, int>(reagsize);
            for (int i = 0; i < reagsize; i++)
            {
                Reagents.Add(reader.ReadString(),reader.ReadInt32());
            }
            int namesize = reader.ReadInt32();
            ReagNames = new string[namesize];
            for (int i = 0; i < namesize; i++)
            {
                ReagNames[i] = reader.ReadString();
            }
            langCode = reader.ReadString();
            ElementalType = reader.ReadString();
            spellType = reader.ReadString();
            spellTier = reader.ReadInt32();
            CooldownMS = reader.ReadInt32();
            School = reader.ReadString();
            Forbidden = reader.ReadBoolean();
            TaintPerCast = reader.ReadSingle();
            string ec = reader.ReadString();
            EntityCode = ec == "" ? null : ec;
            Enabled = reader.ReadBoolean();
        }
    }
}
