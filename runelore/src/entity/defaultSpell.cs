using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace runelore
{
    /// <summary>Legacy launcher entity kept so old saves load. Casting now goes through RuneloreApi.TryCast.</summary>
    public class defaultSpell : Entity
    {
        public bool freeCast = false;
        public string spellCode;
        public Entity spawnedBy;
        public override void Initialize(EntityProperties properties, ICoreAPI api, long InChunkIndex3d)
        {
            base.Initialize(properties, api, InChunkIndex3d);
            if (api.Side == EnumAppSide.Server && spellCode != null && spawnedBy is EntityAgent agent)
            {
                var spell = RuneloreApi.GetSpell(api, spellCode);
                if (spell != null) RuneloreApi.SpawnSpell(agent, spell, freeCast);
            }
            Die();
        }
    }
}
