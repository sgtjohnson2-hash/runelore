using System.Text.Json.Serialization;
namespace runelore.src.util
{
    public class RuneloreConfig
    {
        public float GlobalMagicDamageMultiplier { get; set; } = 1.0f;

        public float GlobalMagicCoolDownMultiplier { get; set; } = 1.0f;

        public int LevelUnlockedByDefault { get; set; } = 1;

        /// <summary>Load forbidden spells and let forbidden tomes drop from ruins.</summary>
        public bool ForbiddenKnowledge { get; set; } = true;

        /// <summary>Chance per broken ruin loot vessel to hold a forbidden tome.</summary>
        public float ForbiddenTomeVesselChance { get; set; } = 0.015f;

        /// <summary>Taint lost per in-game day.</summary>
        public float TaintDecayPerDay { get; set; } = 0.5f;

        /// <summary>Seconds a raised undead servant lasts before it crumbles.</summary>
        public float RisenLifetimeSeconds { get; set; } = 180f;

        /// <summary>Most risen servants one caster may hold at once.</summary>
        public int MaxRisenPerCaster { get; set; } = 3;



        public RuneloreConfig()
        {
        }

        public RuneloreConfig(RuneloreConfig old)
        {
            GlobalMagicDamageMultiplier = old.GlobalMagicDamageMultiplier;
            GlobalMagicCoolDownMultiplier = old.GlobalMagicCoolDownMultiplier;
            LevelUnlockedByDefault = old.LevelUnlockedByDefault;
            ForbiddenKnowledge = old.ForbiddenKnowledge;
            ForbiddenTomeVesselChance = old.ForbiddenTomeVesselChance;
            TaintDecayPerDay = old.TaintDecayPerDay;
            RisenLifetimeSeconds = old.RisenLifetimeSeconds;
            MaxRisenPerCaster = old.MaxRisenPerCaster;
        }
    }
}
