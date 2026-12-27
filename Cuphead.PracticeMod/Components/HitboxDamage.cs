using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Components;

[Flags]
internal enum HitboxTraits {
    None = 0, Contact = 1, Receiver = 2, MeterOnly = 4, Parry = 8, BlocksShots = 16, Coin = 32
}

// DamageDealer is a plain C# object owned by a collision handler, not a component.
// Cache the field lookup by type, but read the live dealer (including pooled resets).
internal static class HitboxDamage {
    private static readonly Dictionary<Type, FieldInfo> fields = new();
    private static readonly FieldInfo playerCollision = AccessTools.Field(typeof(CollisionChild), "OnPlayerCollision");
    private static readonly FieldInfo damageTaken = AccessTools.Field(typeof(DamageReceiver), "OnDamageTaken");
    internal static Delegate DamageHandlers(DamageReceiver receiver) => damageTaken?.GetValue(receiver) as Delegate;

    // PauseManager disables its children and restores preEnabled on unpause.
    internal static bool GameplayEnabled(AbstractPausableComponent component) =>
        PauseManager.state == PauseManager.State.Paused ? component.preEnabled : component.enabled;

    internal static AbstractCollidableObject Owner(GameObject obj) {
        // A platform and its spike damage handler can be separate components.
        var hazard = obj.GetComponent<BasicDamageDealingObject>();
        if (hazard != null) return hazard;
        return obj.GetComponent<AbstractCollidableObject>();
    }

    private static bool HasPlayerDealer(object owner) {
        DamageDealer dealer;
        if (owner is AbstractProjectile projectile) {
            dealer = projectile.damageDealer;
        } else if (owner is AbstractPlatformingLevelEnemy enemy) {
            dealer = enemy._damageDealer;
        } else {
            Type type = owner.GetType();
            if (!fields.TryGetValue(type, out var field)) {
                field = AccessTools.Field(type, "damageDealer");
                fields.Add(type, field);
            }
            dealer = field?.GetValue(owner) as DamageDealer;
        }
        return dealer != null && dealer.damageTypes.Player && dealer.damage > 0f;
    }

    // A receiver may forward to another object (Sally's second collider) or
    // start with only HitFlash subscribed (the potato before LevelInitWithGroup).
    // Delegates are immutable, so only rebuild the list when subscriptions change.
    internal struct Listeners {
        private Delegate previous;
        private Delegate[] callbacks;
#if v1_0 || v1_1
        private DamageReceiver lastReceiver;
        private RobotLevelHatchShotbot shotbot;
#endif

        internal HitboxHealth? Health {
            get {
#if v1_0 || v1_1
                if (shotbot != null) return HitboxHealth.Read(shotbot);
#endif
                if (callbacks == null) return null;
                foreach (var callback in callbacks) {
                    if (callback.Target is HitFlash) continue;
                    var hp = HitboxHealth.Read(callback.Target);
                    if (hp.HasValue) return hp;
                }
                return null;
            }
        }

        private void Refresh(Delegate current) {
            if (!ReferenceEquals(current, previous)) {
                previous = current;
                callbacks = current?.GetInvocationList();
            }
        }

        internal bool HurtsPlayer(AbstractCollidableObject owner) {
            if (owner == null || !owner.allowCollisionPlayer) return false;
            // Cagney's damage regions have their own dealer even though they
            // also forward contact. Slot discs forward to a non-collidable script.
            if (HasPlayerDealer(owner)) return true;
            if (!(owner is CollisionChild link)) return false;
            Refresh(playerCollision?.GetValue(link) as Delegate);
            if (callbacks == null) return link.collisionParent != null && HasPlayerDealer(link.collisionParent);
            foreach (var callback in callbacks) {
                if (callback.Target is Component target && target != null && HasPlayerDealer(target)) return true;
            }
            return false;
        }

        internal bool MeterOnly(DamageReceiver receiver) {
#if v1_0 || v1_1
            // Early shotbots spend one hit in OnCollisionPlayerProjectile,
            // bypassing OnDamageTaken even though the receiver is hittable.
            if (!ReferenceEquals(lastReceiver, receiver)) {
                lastReceiver = receiver;
                shotbot = receiver.GetComponent<RobotLevelHatchShotbot>();
            }
            if (shotbot != null) return false;
#endif
            if (damageTaken == null) return false;
            Refresh(DamageHandlers(receiver));
            if (callbacks == null) return true;
            foreach (var callback in callbacks) {
                if (!IgnoresDamage(callback.Target)) return false;
            }
            return true;
        }
    }

    // Mirror unconditional HP guards in the live listeners. A guard that
    // rejects only lethal hits still allows damage from a weaker shot.
    private static bool IgnoresDamage(object actor) {
        if (actor is HitFlash) return true;
        // The shotgun popup counts hits toward retreat. Only her Simple
        // finale forwards damage from this receiver to the fight's HP.
        if (actor is BaronessLevelBaroness baroness) return !baroness.isEasyFinal;
        if (actor is SallyStagePlayLevelSally sally) return sally.isInvincible;
        if (actor is FlyingBlimpLevelMoonLady moon) return moon.state == FlyingBlimpLevelMoonLady.State.Morph;
        if (actor is VeggiesLevelOnion onion) return onion.state == VeggiesLevelOnion.State.Idle;
        if (actor is VeggiesLevelBeet beet) return beet.state == VeggiesLevelBeet.State.Start;
        if (actor is VeggiesLevelCarrot carrot) return carrot.dead;
        if (actor is DevilLevelHand hand) return hand.isInvincible;
        if (actor is RobotLevelOrb orb) return orb.activeShields;
        if (actor is RobotLevelRobotBodyPart part)
            return !(part is RobotLevelRobotChest) && part.current != RobotLevelRobotBodyPart.state.primary;
        if (actor is TrainLevelGhostCannonGhost ghost) return !ghost.damageable || ghost.health <= 0f;
        if (actor is TrainLevelBlindSpecter specter) return specter.dead;
        if (actor is TrainLevelEngineBoss engine) return engine.dead;
        if (actor is TrainLevelSkeleton skeleton) return skeleton.dead;
        if (actor is TrainLevelLollipopGhoul ghoul) return ghoul.health <= 0f;
        if (actor is FunhousePlatformingLevelWall wall) return wall.isDead;
        if (actor is DicePalaceFlyingMemoryLevelStuffedToy toy) return toy.properties?.CurrentHealth <= 0f;
        // These react to shots but have no HP loss.
        if (actor is ClownLevelDucks || actor is PirateLevelShark || actor is FrogsLevelDemonTrigger) return true;
#if !v1_0
        // From 1.1 onward, defeated minibosses stop forwarding damage to the fight.
        if (actor is BaronessLevelCandyCorn corn) return corn.health <= 0f;
        if (actor is BaronessLevelCupcake cake) return cake.health <= 0f;
        if (actor is BaronessLevelGumball gum) return gum.health <= 0f;
        if (actor is BaronessLevelJawbreaker jaw) return jaw.health <= 0f;
        if (actor is BaronessLevelWaffle waffle) return waffle.health <= 0f;
#endif
        if (actor is FrogsLevelShort) return FrogsLevel.FINAL_FORM;
        if (actor is FrogsLevelTall tall)
            return FrogsLevel.FINAL_FORM || tall.properties?.CurrentState?.stateName == LevelProperties.Frogs.States.Main;
        if (actor is PirateLevelPirate pirate)
            return pirate.properties?.CurrentState?.stateName == LevelProperties.Pirate.States.Boat;
        if (actor is DragonLevelDragon dragon) return dragon.dead;
        if (actor is DragonLevelLeftSideDragon left) return left.dead;
        if (actor is FlyingBirdLevelBird bird)
            return bird.state == FlyingBirdLevelBird.State.Dead || bird.state == FlyingBirdLevelBird.State.Dying;
        if (actor is FlyingBirdLevelSmallBird small) return small.state == FlyingBirdLevelSmallBird.State.Dead;
#if v1_3
        if (actor is OldManLevelSpikeFloor floor) return floor.spikeState != OldManLevelSpikeFloor.SpikeState.Gnomed;
        if (actor is SaltbakerLevelFeistTurret shaker) return shaker.health <= 0f && shaker.IsActivated;
        if (actor is AirplaneLevelRocket rocket) return rocket.health <= 0f;
        if (actor is AirplaneLevelSecretTerrier terrier) return terrier.hp <= 0f;
        if (actor is AirplaneLevelSecretTerrierBullet bullet) return bullet.exploded;
        if (actor is AirplaneLevelBulldogPlane plane) return plane.dontDamage;
        if (actor is AirplaneLevelLeader && Level.Current is AirplaneLevel level) return level.Rotating;
        if (actor is RumRunnersLevelWorm worm) return !worm.canTakeDamage;
#endif
        return false;
    }
}
