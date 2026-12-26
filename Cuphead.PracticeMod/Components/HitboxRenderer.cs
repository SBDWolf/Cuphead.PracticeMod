using UnityEngine;
using Colors = BepInEx.CupheadPracticeMod.Menu.MenuTheme.HitboxColors;

namespace BepInEx.CupheadPracticeMod.Components;

// Cache the color classification only while the collider is in view. Geometry
// and enabled state come from the live physics query on every frame.
internal sealed class HitboxRenderer {
    private readonly Collider2D collider;
    private readonly GameObject gameObject;
    private readonly Transform transform;
    private readonly string tag;
    private readonly Color initial;
    private readonly bool mapCoin;
    private readonly AbstractLevelEntity entity;
    private readonly AbstractParryEffect parry;
    private readonly AbstractProjectile projectile;
    private readonly ParrySwitch parrySwitch;
    private readonly DamageReceiver receiver;
    private readonly DamageReceiverChild child;
    private readonly AbstractCollidableObject owner;
    private readonly AbstractCollidableObject bodyOwner;
    private readonly bool blocksShots;
    private HitboxDamage.Listeners listeners;
    private HitboxDamage.Listeners contactListeners, bodyContactListeners;
    internal HitboxHealth? Health => listeners.Health;
    internal HitboxTraits Traits { get; private set; }
    private bool dynamicColor;
    private float hitboxTransparency = 1f;
    internal bool IsPlatform { get; private set; }
    internal int LastSeen;

    internal HitboxRenderer(Collider2D collider) {
        this.collider = collider;
        gameObject = collider.gameObject;
        transform = collider.transform;
        tag = gameObject.tag;
        if (tag == "PlayerProjectile" || gameObject.GetComponent<LevelPlayerWeaponFiringHitbox>() != null ||
            (collider.attachedRigidbody != null && collider.attachedRigidbody.CompareTag("PlayerProjectile"))) {
            initial = Colors.PlayerAttack;
            return;
        }

        receiver = gameObject.GetComponent<DamageReceiver>();
        child = gameObject.GetComponent<DamageReceiverChild>();
        projectile = gameObject.GetComponent<AbstractProjectile>();
        entity = gameObject.GetComponent<AbstractLevelEntity>();
        parry = gameObject.GetComponent<AbstractParryEffect>();
        parrySwitch = gameObject.GetComponent<ParrySwitch>();
        // Decorative objects such as the Mausoleum urn can own a dealer
        // without ever forwarding a player collision to it.
        bool scenery = Map.Current == null && HitboxOther(collider);
        var body = collider.attachedRigidbody;
        if (!scenery) {
            owner = HitboxDamage.Owner(gameObject);
            // A compound collider can deliver contact to its rigidbody even
            // when the child has no explicit CollisionChild forwarding link.
            if (body != null && body.gameObject != gameObject) {
                var handler = HitboxDamage.Owner(body.gameObject);
                if (handler != owner) bodyOwner = handler;
            }
        }
        blocksShots = tag != "EnemyProjectile" && gameObject.layer != 13 &&
            (BlocksBullets(gameObject) || body != null && BlocksBullets(body.gameObject));
        dynamicColor = Map.Current == null && (owner != null || bodyOwner != null || receiver != null ||
            child != null || parrySwitch != null || entity != null || projectile != null || parry != null);
        mapCoin = Map.Current != null && gameObject.GetComponent<MapCoin>() != null;
        initial = GetColor(collider, scenery);
    }

    internal Color ColorForFrame(out DamageReceiver damageable) {
        damageable = null;
        Traits = mapCoin ? HitboxTraits.Coin : HitboxTraits.None;
        if (parrySwitch != null && !HitboxDamage.GameplayEnabled(parrySwitch)) return Color.clear;
        Color color = dynamicColor ? CurrentColor(out damageable) : initial;
        if (Traits == HitboxTraits.None) color.a = hitboxTransparency;
        return color;
    }

    private Color CurrentColor(out DamageReceiver damageable) {
        damageable = null;
        // Ordinary shots only call DealDamage on the Enemy collision path.
        // Check the struck collider's live tag, not the receiver's or the cached
        // startup tag. A projectile can become an enemy without being recreated.
        var target = receiver != null ? receiver : child != null ? child.Receiver : null;
        if (target != null && target.type == DamageReceiver.Type.Enemy && HitboxDamage.GameplayEnabled(target) &&
            (receiver != null || child.enabled) && gameObject.CompareTag("Enemy")) damageable = target;
        bool contact = contactListeners.HurtsPlayer(owner) || bodyContactListeners.HurtsPlayer(bodyOwner);
        if (contact) Traits |= HitboxTraits.Contact;
        if (damageable != null) {
            Traits |= listeners.MeterOnly(damageable) ? HitboxTraits.MeterOnly : HitboxTraits.Receiver;
        }
        if (HitboxParryElement()) {
            Traits |= HitboxTraits.Parry;
            if (damageable != null) return contact ? Colors.ParryBoth : Colors.ParryReceiver;
            return contact ? Colors.ParryContact : Colors.Parry;
        }
        if ((Traits & HitboxTraits.MeterOnly) != 0) return contact ? Colors.MeterContact : Colors.Meter;
        if (damageable != null) return contact ? Colors.DamageableContact : Colors.Damageable;
        if (contact) {
            if (blocksShots || IsPlatform) {
                Traits |= HitboxTraits.BlocksShots;
                return Colors.HurtSolid;
            }
            return Colors.Hurt;
        }
        return initial;
    }

    private bool HitboxOther(Collider2D collider) {
        if ((!(collider.attachedRigidbody != null) || collider.attachedRigidbody.simulated) &&
            !collider.gameObject.GetComponent<MausoleumLevelUrn>() &&
            !collider.gameObject.GetComponent<HarbourPlatformingLevelOctoProjectile>() &&
            !collider.gameObject.GetComponent<FunhousePlatformingLevelMovingFloor>() &&
            !collider.gameObject.GetComponent<MountainPlatformingLevelScalePart>() &&
            !collider.gameObject.GetComponent<MountainPlatformingLevelFanBlow>() &&
            !collider.gameObject.GetComponent<CircusPlatformingLevelDunkPlatform>() &&
            !collider.gameObject.GetComponent<PlatformingLevelJumpTrigger>() &&
            !collider.gameObject.GetComponent<FlyingMermaidLevelEelSegment>() &&
            !collider.gameObject.GetComponent<FlyingMermaidLevelSplashManager>() &&
            !collider.gameObject.GetComponent<TreePlatformingLevelMosquito>() &&
            !collider.gameObject.GetComponent<CircusPlatformingLevelTrampoline>() &&
            !collider.gameObject.GetComponent<DevilLevelHole>()) {
            return collider.gameObject.GetComponent<FlyingBlimpLevelGeminiShoot>();
        }

        return true;
    }

    private bool HitboxPlayerAttack(Collider2D collider) {
        if (collider.GetComponentInParent<AbstractPlaneSuper>() != null ||
            collider.GetComponentInParent<AbstractPlayerSuper>() != null) return true;
        if (parry == null) return false;
        var player = collider.GetComponentInParent<AbstractPlayerController>();
        if (player == null || player.stats == null || player.stats.Loadout == null ||
            player.stats.Loadout.charm != Charm.charm_parry_attack) return false;
        var attack = player.GetComponent<IParryAttack>();
        return attack != null && (!attack.AttackParryUsed || Level.Current != null && Level.Current.playerMode == PlayerMode.Plane);
    }

    private bool HitboxPlayer() {
        return gameObject.GetComponent<PlayerInput>() != null ||
            receiver != null && receiver.type == DamageReceiver.Type.Player;
    }

    private bool HitboxParryElement() {
        return entity != null && entity.canParry || parry != null ||
            projectile != null && projectile.CanParry ||
#if v1_0 || v1_1
            parrySwitch != null;
#else
            parrySwitch != null && parrySwitch.IsParryable;
#endif
    }

    private bool HitboxPlatformElement() {
        if (!gameObject.GetComponent<LevelPlatform>() &&
            !gameObject.GetComponent<PlatformingLevelEditorPlatform>() && gameObject.tag != "Wall" &&
            gameObject.tag != "Ground" && gameObject.tag != "Ceiling" && gameObject.layer != 18 &&
            gameObject.layer != 19) {
            return gameObject.layer == 20;
        }

        return true;
    }

    private bool BlocksBullets(GameObject obj) {
        var body = collider.attachedRigidbody;
        if (body == null) return false;
        int layer = obj.layer;
        string kind = obj.tag;
        Transform parent = obj.transform.parent;
        bool blocks = layer == 0 && kind != "Wall" && kind != "Ceiling" && kind != "Ground" &&
                kind != "Enemy" && kind != "EnemyProjectile" && kind != "Player" && kind != "PlayerProjectile" ||
            layer == 12 && kind != "EnemyProjectile" ||
            layer != 13 && kind == "Enemy" ||
            parent != null && parent.CompareTag("Enemy") && parent.gameObject.layer != 13;
        return blocks && (Level.Current == null || Level.Current.playerMode != PlayerMode.Plane ||
            collider.isTrigger || body.constraints == RigidbodyConstraints2D.FreezeRotation ||
            body.constraints == RigidbodyConstraints2D.FreezeAll);
    }

    private bool HitboxMapElementOther() {
        if (!(gameObject.GetComponent<MapLayerChanger>() != null) &&
            !(gameObject.GetComponent<MapZoomOut>() != null) &&
            !(gameObject.GetComponent<ChangeLightingZone>() != null) &&
            (!(transform.parent != null) || !(gameObject.GetComponentInParent<MapNPCTurtle>() != null) ||
             !(gameObject.GetComponent<MapNPCTurtle>() == null))) {
            return gameObject.GetComponent<MapSpritePlaySound>() != null;
        }

        return true;
    }

    private Color GetColor(Collider2D collider, bool scenery) {
        if (HitboxPlayer()) {
            dynamicColor = false;
            return Colors.Player;
        }

        if (Map.Current != null) {
            if (mapCoin) return Colors.Coin;
            if (gameObject.GetComponent<MapSecretAchievementUnlocker>() != null) {
                return Colors.Secret;
            }

            if (HitboxMapElementOther()) {
                hitboxTransparency = 0.375f;
                return Colors.Other;
            }

            return Colors.PlatformSolid;
        }

        if (HitboxPlayerAttack(collider)) {
            dynamicColor = false;
            return Colors.PlayerAttack;
        }

        if ((bool) collider.gameObject.GetComponent<FlyingMermaidLevelLaser>()) {
            dynamicColor = false;
            return Colors.Petrify;
        }

        if (scenery) {
            hitboxTransparency =
                collider.attachedRigidbody != null && collider.gameObject.layer != 11 ? 0.75f : 0.375f;
            return Colors.Other;
        }

        if (parry != null) return Colors.Parry;

        if (collider.gameObject.GetComponentInParent<HarbourPlatformingLevelOctopus>() != null &&
            collider.gameObject.GetComponent<CollisionChild>() != null) {
            return Colors.Other;
        }

        if (HitboxPlatformElement()) {
            IsPlatform = true;
            hitboxTransparency = collider.attachedRigidbody != null ? 1f : 0.65f;

            if (Level.Current != null && Level.Current.playerMode == PlayerMode.Plane && collider.gameObject.layer != 19 &&
                collider.gameObject.layer != 20) {
                hitboxTransparency = 0.375f;
                return Colors.Other;
            }

            if ((bool) gameObject.GetComponent<LevelPlatform>() &&
                gameObject.GetComponent<LevelPlatform>().canFallThrough) {
                return Colors.PlatformSemiSolid;
            }

            return collider.gameObject.layer switch {
                18 => Colors.PlatformSolidWall,
                19 => Colors.PlatformSolidCeiling,
                20 => Colors.PlatformSolidGround,
                _ => Colors.PlatformSolid,
            };
        }

        if (collider.attachedRigidbody != null) {
            return Colors.UndefinedSolid;
        }

        return Colors.Undefined;
    }

}
