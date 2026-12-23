using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Components;

// Cache the color classification only while the collider is in view. Geometry
// and enabled state come from the live physics query on every frame.
internal sealed class HitboxRenderer {
    public static class Colors {
        public static Color Secret = ColorUtils.HexToColor("6aff00");

        public static Color Undefined = ColorUtils.HexToColor("818181");

        public static Color UndefinedSolid = ColorUtils.HexToColor("636363");

        public static Color Player = ColorUtils.HexToColor("f6ed0d");

        public static Color PlayerAttack = ColorUtils.HexToColor("ff6700");

        public static Color Hurt = Color.red;

        public static Color HurtSolid = ColorUtils.HexToColor("a10000");

        public static Color Damageable = ColorUtils.HexToColor("7800ae");

        public static Color Parry = ColorUtils.HexToColor("ff36e1");

        public static Color ParryEnemy = ColorUtils.HexToColor("d609c8");

        public static Color PlatformSolid = ColorUtils.HexToColor("0c2acf");

        public static Color PlatformSemiSolid = ColorUtils.HexToColor("0ca5cf");

        public static Color Other = ColorUtils.HexToColor("cff1ff");

        public static Color Petrify = ColorUtils.HexToColor("00b30c");

        public static Color PlatformSolidWall = ColorUtils.HexToColor("0c2acf");

        public static Color PlatformSolidGround = ColorUtils.HexToColor("2848fc");

        public static Color PlatformSolidCeiling = ColorUtils.HexToColor("081d70");
    }

    private readonly Collider2D collider;
    private readonly GameObject gameObject;
    private readonly Transform transform;
    private readonly string tag;
    private readonly Color initial;
    private readonly AbstractLevelEntity entity;
    private readonly AbstractParryEffect parry;
    private readonly AbstractProjectile projectile;
    private readonly ParrySwitch parrySwitch;
    private readonly DamageReceiver receiver;
    private readonly DamageReceiverChild child;
    private readonly bool nonHurting;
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
        nonHurting = child != null && child.Receiver != null && child.Receiver.GetComponent<TrainLevelEngineBoss>() != null;
        dynamicColor = Map.Current == null && (tag == "EnemyProjectile" || receiver != null ||
            child != null || parrySwitch != null || entity != null || projectile != null);
        initial = GetColor(collider);
    }

    internal Color ColorForFrame() {
        if (parrySwitch != null && !parrySwitch.enabled) return Color.clear;
        Color color = dynamicColor ? CurrentColor() : initial;
        color.a = hitboxTransparency;
        return color;
    }

    private Color CurrentColor() {
        if (HitboxParryElement()) return HitboxParryEnemy() ? Colors.ParryEnemy : Colors.Parry;
        if (receiver != null || child != null) {
            var target = receiver != null ? receiver : child.Receiver;
            if (target != null && target.type == DamageReceiver.Type.Enemy) {
                if (target.enabled && (child == null || child.enabled) && collider.attachedRigidbody != null)
                    return Colors.Damageable;
                if (collider.attachedRigidbody != null) return nonHurting ? Colors.UndefinedSolid : Colors.HurtSolid;
                return nonHurting ? Colors.Undefined : Colors.Hurt;
            }
        }
        if (tag == "EnemyProjectile") return Colors.Hurt;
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
            !collider.gameObject.GetComponent<DevilLevelHole>() &&
            !collider.gameObject.GetComponent<BeeLevelSecurityGuardBomb>()) {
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

    private bool HitboxParryEnemy() {
        return parry == null && (tag == "Enemy" || collider.attachedRigidbody != null ||
            transform.parent != null && transform.parent.CompareTag("Enemy") || tag == "EnemyProjectile");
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

    private bool HitboxPlayerHurting() {
        var collision = gameObject.GetComponent<CollisionChild>();
        var collidable = gameObject.GetComponent<AbstractCollidableObject>();
        return tag == "EnemyProjectile" ||
            collision != null && collision.collisionParent != null && collision.collisionParent.allowCollisionPlayer ||
            collidable != null && collidable.allowCollisionPlayer ||
            projectile != null && projectile.DamagesType.Player;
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

    private Color GetColor(Collider2D collider) {
        if (HitboxPlayer()) {
            dynamicColor = false;
            return Colors.Player;
        }

        if (Map.Current != null) {
            if (gameObject.GetComponent<MapSecretAchievementUnlocker>() != null ||
                gameObject.GetComponent<MapCoin>() != null) {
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

        if (HitboxOther(collider)) {
            dynamicColor = false;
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
            dynamicColor = false;
            IsPlatform = true;
            hitboxTransparency = collider.attachedRigidbody != null ? 1f : 0.65f;
            if (collider.gameObject.GetComponent<BasicDamageDealingObject>() != null) {
                return Colors.HurtSolid;
            }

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

        if (tag != "EnemyProjectile" && gameObject.layer != 13 && collider.attachedRigidbody != null &&
            BlocksBullets(collider.attachedRigidbody.gameObject)) {
            return Colors.HurtSolid;
        }

        if (HitboxPlayerHurting()) {
            if (collider.gameObject.layer == 13) {
                return Colors.Hurt;
            }

            if (BlocksBullets(gameObject)) {
                return Colors.HurtSolid;
            }

            return Colors.Hurt;
        }

        if (collider.attachedRigidbody != null) {
            return Colors.UndefinedSolid;
        }

        return Colors.Undefined;
    }

}
