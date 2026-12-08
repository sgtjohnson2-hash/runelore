using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using runelore.src.block.pylons;
using runelore.src.entity.spells;
using runelore.src.gui;
using runelore.src.items;
using runelore.src.MiscHarmony;
using runelore.src.recipestuff;
using runelore.src.util;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace runelore
{
    public partial class RuneloreMS : ModSystem
    {
        public static ILogger Runelogger;

        public static ICoreClientAPI runeCApi;
        public static ICoreServerAPI runeSApi;

        public SpellWindow SpellWindowGui;
        public TempStatusHud TempStatusHudGui;

        public IClientNetworkChannel capi_Runechannel;
        public IServerNetworkChannel sapi_Runechannel;

        public static string RMS_UUIDSpellTable => "RMSUUIDSPELLTABLE";
        public static string RMS_SpellKnowledge => "RMSKnownSpells";
        public static string RMS_Stat_CDTime => "magicCDTime";
        public static string RMS_Stat_MagicDamage => "magicWeaponsDamage";
        public static string RMS_Stat_RuneChance => "freeCastChance";
        public static string RMS_Net_Channel => "runespellchannel";


        public static string RMS_ConfigName => "runelore_common.json";

        public RuneloreConfig RMS_LoadedConfig;

        public Harmony RMSHarmony;

        public List<BaseRuneSpell> AllSpells = [];
        public List<BaseRuneAltar> AltarRecipes = [];
        public List<BaseRefineRecipe> RefineRecipes = [];

        /* Quick reference to all attributes that change the characters Stats:
         *  healingeffectivness, maxhealthExtraPoints, walkSpeed, hungerrate, rangedWeaponsAcc, rangedWeaponsSpeed
         *rangedWeaponsDamage, meleeWeaponsDamage, mechanicalsDamage, animalLootDropRate, forageDropRate, wildCropDropRate
         *vesselContentsDropRate, oreDropRate, rustyGearDropRate, miningSpeedMul, animalSeekingRange, armorDurabilityLoss,
         *bowDrawingStrength, wholeVesselLootChance, temporalGearTLRepairCost, animalHarvestingTime
         */
        public override void StartPre(ICoreAPI api)
        {
            RMSHarmony = new Harmony("runelore");

            if(api is ICoreServerAPI)
            {
                RMS_LoadedConfig = GetConfig(api);
            }

            if (api is not ICoreClientAPI capi) return;
            
            runeCApi = capi;
            capi.Input.RegisterHotKey("runeloretogglespell", Lang.Get("runelore:toggle-spell"), GlKeys.F, HotkeyType.GUIOrOtherControls, true);
            capi.Input.RegisterHotKey("runelorecastspell", Lang.Get("runelore:cast-spell"), GlKeys.R, HotkeyType.CharacterControls);

            capi.Input.SetHotKeyHandler("runeloretogglespell", delegate { SpellWindowGui?.Toggle(); return true; } );
            capi.Input.SetHotKeyHandler("runelorecastspell", delegate { OnCastRequest(capi); return true; });
        }
        
        public override void Start(ICoreAPI api)
        {
            Runelogger = api.Logger;


            AllSpells = api.RegisterRecipeRegistry<RecipeRegistryGeneric<BaseRuneSpell>>("runespells").Recipes;
            AltarRecipes = api.RegisterRecipeRegistry<RecipeRegistryGeneric<BaseRuneAltar>>("runealtar").Recipes;
            RefineRecipes = api.RegisterRecipeRegistry<RecipeRegistryGeneric<BaseRefineRecipe>>("refinespell").Recipes;


            if (api.Side == EnumAppSide.Client)
            {
                capi_Runechannel = (api as ICoreClientAPI).Network.RegisterChannel(RMS_Net_Channel)
                    .RegisterMessageType(typeof(CTS_SpellPacket))
                    .RegisterMessageType(typeof(CTS_SelectPacket))
                    .RegisterMessageType(typeof(STC_BuffSync))
                    .SetMessageHandler<STC_BuffSync>(OnReceiveBuffSync)
                    .RegisterMessageType(typeof(CTS_SpellsPls))
                    .RegisterMessageType(typeof(STC_SpellsPls))
                    .SetMessageHandler<STC_SpellsPls>(COnSpellsPls);
            }
            else
            {
                runeSApi = api as ICoreServerAPI;
                sapi_Runechannel = (api as ICoreServerAPI).Network.RegisterChannel(RMS_Net_Channel)
                    .RegisterMessageType(typeof(CTS_SpellPacket))
                    .SetMessageHandler<CTS_SpellPacket>(OnRecCastRequest)
                    .RegisterMessageType(typeof(CTS_SelectPacket))
                    .SetMessageHandler<CTS_SelectPacket>(OnRecSpellSelect)
                    .RegisterMessageType(typeof(STC_BuffSync))
                    .RegisterMessageType(typeof(CTS_SpellsPls))
                    .SetMessageHandler<CTS_SpellsPls>(OnSpellsPls)
                    .RegisterMessageType(typeof(STC_SpellsPls));
            }

            api.RegisterEntity("basesummonrunespell", typeof(defaultSpell));
            api.RegisterEntity("makestickspellent", typeof(MakeStickEnt));
            api.RegisterEntity("healotherspellent", typeof(HealOther));
            api.RegisterEntity("healselfspellent", typeof(HealSelf));
            api.RegisterEntity("windstorespellent", typeof(StoreItems));
            api.RegisterEntity("ignitespellspellent", typeof(Ignite));
            api.RegisterEntity("fertilizespellspellent", typeof(GrowSpell));
            api.RegisterEntity("elementalspellent", typeof(BasicElemental));
            api.RegisterEntity("grouphealspellent", typeof(HealAOE));
            api.RegisterEntity("rockblastspellent", typeof(BlastSpell));
            api.RegisterEntity("superheatspellent", typeof(SuperHeat));
            api.RegisterEntity("foragespellspellent", typeof(ForageSpell));
            api.RegisterEntity("windfeetspellent", typeof(WindFeet));
            api.RegisterEntity("dwarfblessspellent", typeof(DwarfBlessing));
            api.RegisterEntity("watercloakspellent", typeof(WaterCloak));
            api.RegisterEntity("magelightspellent", typeof(MageLight));
            api.RegisterEntity("refinespellspellent", typeof(RefineItemSpell));
            api.RegisterEntity("flowerfieldspellent", typeof(FlowerFieldSpell));
            api.RegisterEntity("desecratespellent", typeof(DesecrateSpell));
            api.RegisterEntity("goodberryspellent", typeof(GoodBerry));
            api.RegisterEntity("warcryspellent", typeof(WarCrySpell));
            api.RegisterEntity("saveselfspellent", typeof(SaveSelf));
            api.RegisterEntity("saveotherspellent", typeof(SaviorSpell));
            api.RegisterEntity("sproutcutspellspellent", typeof(SproutCutting));
            api.RegisterEntity("bonestopeachesspellent", typeof(BonePeaches));
            api.RegisterEntity("enticebeesspellent", typeof(EnticeBees));
            api.RegisterEntity("predatoryauraspellent", typeof(PredAura));
            api.RegisterEntity("growsaplingspellent", typeof(GrowSapling));
            api.RegisterEntity("invoketrustspellent", typeof(EnforceTrust));
            api.RegisterEntity("wormspellspellent", typeof(WormSpell));
            api.RegisterEntity("menditemspellent", typeof(MendItems));

            api.RegisterBlockClass("runealtar-b", typeof(RuneAltarBlock));
            api.RegisterBlockEntityClass("runealtar-be", typeof(RuneAltarBe));
            api.RegisterBlockEntityBehaviorClass("runealtar-chiselsteal-bhv", typeof(BEBChiseledCover));
            api.RegisterBlockBehaviorClass("runealtar-chiselsteal-bb", typeof(BBChiseledCover));

            api.RegisterBlockEntityBehaviorClass("runepylonrenderer", typeof(BEBhvPylon));
            api.RegisterBlockEntityClass("runepylonfertilebe", typeof(FertilePylonBe));
            api.RegisterBlockEntityClass("runepylontemporalbe", typeof(TemporalPylonBe));
            api.RegisterBlockEntityClass("runepylonrushingbe", typeof(RushingPylonBe));
            api.RegisterBlockEntityClass("runepylonregenbe", typeof(RegenerativePylonBe));

            api.RegisterCollectibleBehaviorClass("runepouchbag", typeof(CollectibleRuneBag));
            api.RegisterItemClass("runicpickaxeitem", typeof(RunePickaxe));
            api.RegisterItemClass("runicmattockitem", typeof(RuneWaterMattock));
            api.RegisterItemClass("runicchiselitem", typeof(RuneChisel));
            api.RegisterItemClass("runemagicresearchclass", typeof(RunicResearch));
            api.RegisterItemClass("goodberryitemclass", typeof(GoodBerryItem));


            RegisterRuneloreClasses(api);
            api.Logger.Notification("[Runelore] Runelore, built on RuneStory by Len Kagamine.");
        }


        public override void StartClientSide(ICoreClientAPI api)
        {
            SpellWindowGui = new SpellWindow(api);
            TempStatusHudGui = new TempStatusHud(api);
            api.Event.RegisterGameTickListener(dt => TempStatusHudGui?.Refresh(), 1000);

            RMSHarmony.Patch(typeof(CollectibleBehaviorHandbookTextAndExtraInfo)
                    .GetMethod(nameof(CollectibleBehaviorHandbookTextAndExtraInfo.GetHandbookInfo)),
                postfix: typeof(GetHandbookInfoPatch).GetMethod(
                    nameof(GetHandbookInfoPatch.Postfix)));

            RMSHarmony.Patch(typeof(CollectibleBehaviorHandbookTextAndExtraInfo)
                    .GetMethod("addCreatedByInfo", BindingFlags.NonPublic | BindingFlags.Instance),
                postfix: typeof(AddCreatedByPatch).GetMethod(
                    nameof(AddCreatedByPatch.Postfix)));


            api.Logger.Notification("[Runelore]? On my client? Its more likely than you think!");

            api.Assets.AddModOrigin("runelore", "textures/spellicons");
        }
        public override void StartServerSide(ICoreServerAPI api)
        {
            api.Event.PlayerJoin += player => {
                player.Entity.Attributes.SetLong("runespellnextcasttime", 0);

                IInventory inv = player.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);
                inv.SlotModified += (slotid) => AddRMSstats.UpdateEquips(inv, player);
                inv = player.InventoryManager.GetHotbarInventory();
                inv.SlotModified += (slotid) => AddRMSstats.UpdateHotbarEquips(inv, player);
            };
            api.Event.PlayerNowPlaying += (IServerPlayer player) =>
            {
                if (player.Entity is EntityPlayer)
                {
                    Entity e = player.Entity;
                    e.AddBehavior(new PlayerTempBuffer(e));
                    // Defaults (non-forbidden spells up to the configured tier) plus everything learned before.
                    List<string> known = RuneloreApi.KnownSpells(e).ToList();
                    foreach (var spll in AllSpells.Where(spell => !spell.Forbidden && spell.spellTier <= RMS_LoadedConfig.LevelUnlockedByDefault))
                    {
                        if (!known.Contains(spll.Code)) known.Add(spll.Code);
                    }
                    RuneloreApi.SetKnownSpells(e, known.ToArray());
                    e.Attributes.SetString("runespellselected", null);
                    if (!(e.Stats.Where(stat => stat.Key == RMS_Stat_MagicDamage).Any()))
                    {
                        //e.Stats.Register(RMS_Stat_MagicDamage);
                        e.Stats.Set(RMS_Stat_MagicDamage, "base", 1f, true);
                    }
                    if (!(e.Stats.Where(stat => stat.Key == RMS_Stat_CDTime).Any()))
                    {
                        //e.Stats.Register(RMS_Stat_RuneChance);
                        e.Stats.Set(RMS_Stat_CDTime, "base", 1f, true);
                    }
                }
            };
            StartRuneloreServer(api);
            api.Logger.Notification("[Runelore] Server ready.");
        }

        public static RuneloreConfig GetConfig(ICoreAPI api)
        {
            RuneloreConfig tmp;

            try
            {
                tmp = api.LoadModConfig<RuneloreConfig>(RMS_ConfigName);
                if(tmp is null)
                {
                    tmp = new RuneloreConfig();
                    api.StoreModConfig<RuneloreConfig>(tmp, RMS_ConfigName);
                }
                else
                {
                    api.StoreModConfig<RuneloreConfig>(new RuneloreConfig(tmp), RMS_ConfigName);
                    tmp = api.LoadModConfig<RuneloreConfig>(RMS_ConfigName);
                }
            } catch ( Exception e)
            {
                api.Logger.Error("Runelore: SOMEONE SCREWED UP THE CONFIG, REBUILDING FROM SCRATCH. Exception: " + e);
                tmp = new RuneloreConfig();
                api.StoreModConfig<RuneloreConfig>(tmp, RMS_ConfigName);
            }
            return tmp;
        }


        public void OnCastRequest(ICoreClientAPI capi)
        {
            capi.Network.GetChannel(RMS_Net_Channel).SendPacket(new CTS_SpellPacket
            {
                byPlayerID = capi.World.Player.Entity.EntityId,
            });
        }
        private void OnSpellsPls(IServerPlayer fromPlayer, CTS_SpellsPls packet)
        {
            sapi_Runechannel.SendPacket(new STC_SpellsPls{spells = RuneloreApi.KnownSpells(fromPlayer.Entity) },fromPlayer);
        }

        private void COnSpellsPls(STC_SpellsPls packt)
        {
            runeCApi.World.Player.Entity.WatchedAttributes.SetStringArray(RMS_SpellKnowledge,packt.spells);
        }
        private void OnRecSpellSelect(IServerPlayer fromPlayer, CTS_SelectPacket pack)
        {
            bool creative = fromPlayer.WorldData.CurrentGameMode == EnumGameMode.Creative;
            if (pack.spellID == null || creative || RuneloreApi.Knows(fromPlayer.Entity, pack.spellID))
            {
                fromPlayer.Entity.Attributes.SetString("runespellselected", pack.spellID);
            }
        }

        private void OnReceiveBuffSync(STC_BuffSync packet)
        {
            EntityPlayer us = runeCApi.World.Player.Entity;
            us.Attributes.SetFloat(packet.effect,packet.duration + runeCApi.InWorldEllapsedMilliseconds);
        }

        private void OnRecCastRequest(IPlayer from,CTS_SpellPacket pack)
        {
            string spell = from.Entity.Attributes.GetString(RuneloreApi.SelectedKey, null);
            if (spell is null)
            {
                (from as IServerPlayer)?.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get("runelore:cast-fail-noselect"), EnumChatType.Notification);
                return;
            }
            if (!RuneloreApi.TryCast(from.Entity, spell, out string reason))
            {
                string msg = RuneloreApi.FailMessage(reason);
                if (reason == "cooldown") msg += " " + Lang.Get("runelore:cast-seconds-left", (int)Math.Ceiling(RuneloreApi.CooldownLeftMs(from.Entity) / 1000.0));
                (from as IServerPlayer)?.SendMessage(GlobalConstants.GeneralChatGroup, msg, EnumChatType.Notification);
            }
        }
        public void SetCastDelay(Entity ent, BaseRuneSpell spell)
        {
            long percastMS = 1000;
            float cdtime = (ent?.Stats?.GetBlended(RMS_Stat_CDTime) ?? 1f);
            if (spell is not null)
            {
                percastMS = (long)(spell.CooldownMS * RMS_LoadedConfig.GlobalMagicCoolDownMultiplier);
            }
            long toset = (long)(percastMS * cdtime) + ent.World.ElapsedMilliseconds;
            ent.Attributes.SetLong("runespellnextcasttime", toset);
            ent.Attributes.MarkPathDirty("runespellnextcasttime");
        }

       
        public override void AssetsLoaded(ICoreAPI api)
        {
            if(api is not ICoreServerAPI sApi) { return; }
            bool classExclu = sApi.World.Config.GetBool("classExclusiveRecipes", true);

            LoadSpells(sApi);
            LoadRuneAltars(sApi);
            LoadRefineRecipes(sApi);

            api.Logger.Notification("[Runelore] All recipe types and spells loaded.");
        }

        public override void Dispose()
        {
            SpellWindowGui?.Dispose();
            TempStatusHudGui?.Dispose();
            SpellWindowGui = null;
            TempStatusHudGui = null;
            if (RMSHarmony is not null)
            {
                RMSHarmony.UnpatchAll("runelore");
            }
            base.Dispose();
        }
        #region Spells
        public void LoadSpells(ICoreServerAPI api)
        {
            Dictionary<AssetLocation, JToken> loadedSpells = api.Assets.GetMany<JToken>(api.Server.Logger, "recipes/runespells");

            int loaded = 0;
            int failed = 0;
            int found = 0;
            foreach ((AssetLocation path, JToken jboi) in loadedSpells)
            {
                if (jboi is JObject yepjson)
                {

                    BaseRuneSpell? parsed = yepjson.ToObject<BaseRuneSpell>(path.Domain);

                    if (parsed == null)
                    {
                        api.Logger.Error($"Failed parsing spell at {path}");
                        continue;
                    }
                    LoadSpell<BaseRuneSpell>(api, path, parsed, ref loaded, ref failed);
                    found++;

                }
                else if (jboi is JArray jarray)
                {
                    for (int i = 0;i < jarray.Count;i++)
                    {
                        JToken tok = jarray.ElementAt(i);
                        BaseRuneSpell? parsed = tok.ToObject<BaseRuneSpell>(path.Domain);

                        if (parsed == null)
                        {
                            api.Logger.Error($"Failed parsing spell at {path}");
                            continue;
                        }
                        LoadSpell<BaseRuneSpell>(api, path, parsed, ref loaded, ref failed);
                        found++;
                    }
                }
            }

            api.Logger.Log(EnumLogType.Debug, $"Found {found} spells, loaded {loaded}, and {failed} failed.");
            api.Logger.Log(EnumLogType.StoryEvent, "The Rise into the Fifth Age...");
        }

        public void LoadSpell<T>(ICoreServerAPI api, AssetLocation assLoc, BaseRuneSpell spell, ref int loaded, ref int failed) where T : BaseRuneI<T>
        {
            if (!spell.Enabled) return;
            if (spell.Forbidden && RMS_LoadedConfig?.ForbiddenKnowledge == false) return;
            if (spell.Code == null) { spell.Code = assLoc; }
            if(!spell.Resolve(api.World, "Runelore Spell Resolver"))
            {
                failed++;
            }

            AllSpells.Add(spell);
            loaded++;
        }
        #endregion
        #region RuneAltar
        public void LoadRuneAltars(ICoreServerAPI api)
        {
            Dictionary<AssetLocation, JToken> loadedSpells = api.Assets.GetMany<JToken>(api.Server.Logger, "recipes/runealtar");

            int loaded = 0;
            int failed = 0;
            int found = 0;
            foreach ((AssetLocation path, JToken jboi) in loadedSpells)
            {
                if (jboi is JObject yepjson)
                {

                    BaseRuneAltar? parsed = yepjson.ToObject<BaseRuneAltar>(path.Domain);

                    if (parsed == null)
                    {
                        api.Logger.Error($"Failed parsing Altar Recipe at {path}");
                        continue;
                    }
                    LoadRuneAltar<BaseRuneAltar>(api, path, parsed, ref loaded, ref failed);
                    found++;

                }
                else if (jboi is JArray jarray)
                {
                    foreach (JToken tok in jarray)
                    {
                        BaseRuneAltar? parsed = tok.ToObject<BaseRuneAltar>(path.Domain);

                        if (parsed == null)
                        {
                            api.Logger.Error($"Failed parsing Altar Recipe at {path}");
                            continue;
                        }
                        LoadRuneAltar<BaseRuneAltar>(api, path, parsed, ref loaded, ref failed);
                        found++;
                    }
                }
            }

            api.Logger.Log(EnumLogType.Debug, $"Found {found} altar recipes, loaded {loaded}, and {failed} failed.");
        }
        public void LoadRuneAltar<T>(ICoreServerAPI api, AssetLocation assLoc, BaseRuneAltar spell, ref int loaded, ref int failed) where T : BaseRuneAltarI<T>
        {
            if (!spell.Enabled) return;
            if (spell.Code == null) { spell.Code = assLoc; }
            if (!spell.Resolve(api.World, "Runelore Altar Resolver"))
            {
                failed++;
            }

            AltarRecipes.Add(spell);
            loaded++;
        }
        #endregion
        #region RefineRecipes
        public void LoadRefineRecipes(ICoreServerAPI api)
        {
            Dictionary<AssetLocation, JToken> loadedRefines = api.Assets.GetMany<JToken>(api.Server.Logger, "recipes/refinespell");

            int loaded = 0;
            int failed = 0;
            int found = 0;
            foreach ((AssetLocation path, JToken jboi) in loadedRefines)
            {
                if (jboi is JObject yepjson)
                {

                    BaseRefineRecipe? parsed = yepjson.ToObject<BaseRefineRecipe>(path.Domain);

                    if (parsed == null)
                    {
                        api.Logger.Error($"Failed parsing Refine Recipe at {path}");
                        continue;
                    }
                    LoadRefineRecipe<BaseRefineRecipe>(api, path, parsed, ref loaded, ref failed);
                    found++;

                }
                else if (jboi is JArray jarray)
                {
                    foreach (JToken tok in jarray)
                    {
                        BaseRefineRecipe? parsed = tok.ToObject<BaseRefineRecipe>(path.Domain);

                        if (parsed == null)
                        {
                            api.Logger.Error($"Failed parsing Redine Recipe at {path}");
                            continue;
                        }
                        LoadRefineRecipe<BaseRefineRecipe>(api, path, parsed, ref loaded, ref failed);
                        found++;
                    }
                }
            }

            api.Logger.Log(EnumLogType.Debug, $"Found {found} Refine recipes, loaded {loaded}, and {failed} failed.");
        }
        public void LoadRefineRecipe<T>(ICoreServerAPI api, AssetLocation assLoc, BaseRefineRecipe spell, ref int loaded, ref int failed) where T : BaseRefineRecipeI<T>
        {
            if (!spell.Enabled) return;
            if (spell.Code == null) { spell.Code = assLoc; }
            if (!spell.Resolve(api.World, "Runelore Refine Resolver"))
            {
                failed++;
            }

            RefineRecipes.Add(spell);
            loaded++;
        }

        #endregion

    }
}
