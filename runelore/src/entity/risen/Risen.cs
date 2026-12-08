using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace runelore
{
    /// <summary>Lifetime, master link and loyalty for raised undead.</summary>
    public class EntityBehaviorRisen : EntityBehavior
    {
        float tick;
        bool healthSet;

        public EntityBehaviorRisen(Entity entity) : base(entity) { }

        public override string PropertyName() => "runelorerisen";

        public long MasterId => entity.WatchedAttributes.GetLong("runeloreMaster", 0);

        public Entity? Master => MasterId == 0 ? null : entity.World.GetEntityById(MasterId);

        public override void OnGameTick(float dt)
        {
            if (entity.World.Side != EnumAppSide.Server || !entity.Alive) return;
            tick += dt;
            if (tick < 1f) return;
            if (!healthSet)
            {
                healthSet = true;
                float mul = entity.WatchedAttributes.GetFloat("runeloreHealthMul", 1f);
                var hp = entity.GetBehavior<EntityBehaviorHealth>();
                if (hp != null && Math.Abs(mul - 1f) > 0.01f)
                {
                    hp.SetMaxHealthModifiers("runelorerisen", hp.BaseMaxHealth * (mul - 1f));
                    hp.Health = hp.MaxHealth;
                }
            }
            float left = entity.WatchedAttributes.GetFloat("runeloreLifeLeft", 0) - tick;
            tick = 0;
            entity.WatchedAttributes.SetFloat("runeloreLifeLeft", left);
            var master = Master;
            if (left <= 0 || master == null || !master.Alive || master.Pos.DistanceTo(entity.Pos.XYZ) > 96)
            {
                entity.Die(EnumDespawnReason.Death, new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Injury });
            }
        }

        public override void OnEntityReceiveDamage(DamageSource damageSource, ref float damage)
        {
            var src = damageSource.GetCauseEntity();
            if (src != null && src.EntityId != MasterId)
            {
                entity.Attributes.SetLong("runeloreLastAttacker", src.EntityId);
                entity.Attributes.SetLong("runeloreLastAttackerMs", entity.World.ElapsedMilliseconds);
            }
            // The master's own spells and blows do not hurt its servants.
            if (src != null && src.EntityId == MasterId) damage = 0;
        }

        public override void GetInfoText(System.Text.StringBuilder infotext)
        {
            infotext.AppendLine(Vintagestory.API.Config.Lang.Get("runelore:risen-info", (int)entity.WatchedAttributes.GetFloat("runeloreLifeLeft", 0)));
        }
    }

    /// <summary>Remembers who last hurt an entity, so its risen servants know whom to fight.</summary>
    public class EntityBehaviorRuneloreMaster : EntityBehavior
    {
        public EntityBehaviorRuneloreMaster(Entity entity) : base(entity) { }
        public override string PropertyName() => "runeloremaster";

        public override void OnEntityReceiveDamage(DamageSource damageSource, ref float damage)
        {
            var src = damageSource.GetCauseEntity();
            if (src == null || src.EntityId == entity.EntityId || damageSource.Type == EnumDamageType.Heal) return;
            if (src.WatchedAttributes.GetLong("runeloreMaster", 0) == entity.EntityId) return;
            entity.Attributes.SetLong("runeloreLastAttacker", src.EntityId);
            entity.Attributes.SetLong("runeloreLastAttackerMs", entity.World.ElapsedMilliseconds);
        }

        public static void Ensure(Entity e)
        {
            if (e.GetBehavior<EntityBehaviorRuneloreMaster>() == null) e.AddBehavior(new EntityBehaviorRuneloreMaster(e));
        }
    }

    /// <summary>
    /// AI for raised undead: guard the master, fight whoever attacks the master or itself,
    /// and attack hostile creatures that come close. Otherwise follow the master.
    /// </summary>
    public class AiTaskRisenServe : AiTaskBase
    {
        Entity? target;
        long lastRetargetMs, lastAttackMs, lastPathMs;
        float damage = 4f;
        float moveSpeed = 0.03f;
        float reach = 2.2f;
        string[] hostileCodes = Array.Empty<string>();

        public AiTaskRisenServe(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
        {
            damage = taskConfig["damage"].AsFloat(4f);
            moveSpeed = taskConfig["movespeed"].AsFloat(0.03f);
            reach = taskConfig["reach"].AsFloat(2.2f);
            hostileCodes = taskConfig["hostileCodes"].AsArray<string>() ?? Array.Empty<string>();
        }

        Entity? Master
        {
            get
            {
                long id = entity.WatchedAttributes.GetLong("runeloreMaster", 0);
                return id == 0 ? null : world.GetEntityById(id);
            }
        }

        public override bool ShouldExecute() => Master != null;

        public override void StartExecute()
        {
            base.StartExecute();
            var m = Master;
            if (m != null) EntityBehaviorRuneloreMaster.Ensure(m);
        }

        Entity? Recent(Entity of)
        {
            long id = of.Attributes.GetLong("runeloreLastAttacker", 0);
            long ms = of.Attributes.GetLong("runeloreLastAttackerMs", 0);
            if (id == 0 || world.ElapsedMilliseconds - ms > 20000) return null;
            var e = world.GetEntityById(id);
            return e != null && e.Alive && e.Pos.DistanceTo(entity.Pos.XYZ) < 24 ? e : null;
        }

        bool Hostile(Entity e)
        {
            if (!e.Alive || e is not EntityAgent || e.EntityId == entity.EntityId) return false;
            var m = Master;
            if (m == null || RuneloreApi.IsAlly(m, e) || e.EntityId == m.EntityId) return false;
            string code = e.Code.ToString();
            return hostileCodes.Any(h => WildcardUtil.Match(new AssetLocation(h), e.Code));
        }

        void Retarget()
        {
            var m = Master;
            if (m == null) { target = null; return; }
            target = Recent(m) ?? Recent(entity);
            if (target != null && RuneloreApi.IsAlly(m, target)) target = null;
            if (target == null)
            {
                target = world.GetNearestEntity(entity.Pos.XYZ, 10, 4, Hostile);
            }
        }

        public override bool ContinueExecute(float dt)
        {
            var m = Master;
            if (m == null) return false;
            long now = world.ElapsedMilliseconds;
            if (now - lastRetargetMs > 750 || target == null || !target.Alive)
            {
                lastRetargetMs = now;
                Retarget();
            }

            if (target != null && target.Alive)
            {
                double dist = target.Pos.DistanceTo(entity.Pos.XYZ);
                if (dist <= reach)
                {
                    pathTraverser.Stop();
                    entity.Pos.Yaw = (float)Math.Atan2(target.Pos.X - entity.Pos.X, target.Pos.Z - entity.Pos.Z);
                    if (now - lastAttackMs > 1300)
                    {
                        lastAttackMs = now;
                        entity.AnimManager?.StartAnimation("attack");
                        target.ReceiveDamage(new DamageSource
                        {
                            Source = EnumDamageSource.Entity,
                            SourceEntity = entity,
                            CauseEntity = entity,
                            Type = EnumDamageType.SlashingAttack,
                            DamageTier = 1,
                            KnockbackStrength = 0.4f
                        }, damage);
                    }
                }
                else if (now - lastPathMs > 1000)
                {
                    lastPathMs = now;
                    pathTraverser.NavigateTo_Async(target.Pos.XYZ, moveSpeed, (float)reach - 0.5f, () => { }, () => { });
                }
                return true;
            }

            double md = m.Pos.DistanceTo(entity.Pos.XYZ);
            if (md > 4 && now - lastPathMs > 1500)
            {
                lastPathMs = now;
                pathTraverser.NavigateTo_Async(m.Pos.XYZ, moveSpeed * 0.8f, 2.5f, () => { }, () => { });
            }
            else if (md <= 3)
            {
                pathTraverser.Stop();
            }
            return true;
        }

        public override void FinishExecute(bool cancelled)
        {
            pathTraverser.Stop();
            base.FinishExecute(cancelled);
        }
    }
}
