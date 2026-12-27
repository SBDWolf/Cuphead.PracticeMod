using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace BepInEx.CupheadPracticeMod.Components;

// Read the HP used by the damage callback, not the level timeline. A boss
// can share one pool across several actors, or give each part its own HP.
internal readonly struct HitboxHealth {
    internal readonly float Current;
    internal readonly float Maximum;
    internal readonly bool CountsHits;

    private HitboxHealth(float current, float maximum, bool countsHits = false) {
        Current = Math.Max(0f, current);
        Maximum = Math.Max(Current, maximum);
        CountsHits = countsHits;
    }

    private static readonly Dictionary<Type, HealthReader> readers = new();
    private static readonly Dictionary<int, float> localMaxima = new();
    private static readonly HashSet<int> sampledReceivers = new();
    private static readonly string[] localNames = {
        "currentHp", "currentHP", "health", "Health", "hp", "HP", "boxHealth"
    };

    internal static void Reset() {
        localMaxima.Clear();
        sampledReceivers.Clear();
    }

    // Many minions only keep remaining HP. Sample before the first hit even
    // with the overlay off. The per-scene caches hold only IDs and numbers.
    internal static void BeforeDamage(DamageReceiver receiver) {
        if (receiver.type != DamageReceiver.Type.Enemy || !receiver.enabled) return;
        int id = receiver.GetInstanceID();
        if (sampledReceivers.Contains(id)) return;
        var handlers = HitboxDamage.DamageHandlers(receiver);
        if (handlers == null) return;
        foreach (var callback in handlers.GetInvocationList()) {
            if (!(callback.Target is UnityEngine.Component actor) || actor is HitFlash) continue;
            // Only inspect local fields here. Other pools expose their own
            // maxima and don't need to be resolved on the game's damage path.
            if (actor.GetType().Assembly != typeof(DamageReceiver).Assembly) continue;
            sampledReceivers.Add(id);
            Reader(actor.GetType()).Local?.Invoke(actor);
        }
    }

    private static HitboxHealth Local(object actor, float current) {
        int id = ((UnityEngine.Object)actor).GetInstanceID();
        if (!localMaxima.TryGetValue(id, out float max) || current > max)
            localMaxima[id] = max = current;
        return new HitboxHealth(current, max);
    }

    internal static float? RawLocalHealth(object actor) {
        if (!(actor is UnityEngine.Component obj) || obj == null) return null;
        return Reader(actor.GetType()).RawLocal?.Invoke(actor);
    }

    internal static float? RawSharedHealth(object actor) {
        if (!(actor is UnityEngine.Component obj) || obj == null) return null;
        return Reader(actor.GetType()).RawShared?.Invoke(actor);
    }

    internal static HitboxHealth? Read(object actor) {
        if (!(actor is UnityEngine.Component obj) || obj == null) return null;
#if v1_0 || v1_1
        if (actor is RobotLevelHatchShotbot drone && Level.Current is RobotLevel robot)
            return new HitboxHealth(drone.health, robot.properties.CurrentState.shotBot.shotbotHealth, countsHits: true);
#endif
        // These respond to shots without spending any health.
        if (actor is PirateLevelShark || actor is ClownLevelDucks || actor is FrogsLevelDemonTrigger)
            return null;
        if (actor is RobotLevelRobotBodyPart part) {
            var state = part.properties?.CurrentState;
            if (part.currentHealth == null || state == null) return null;
            if (part.current == RobotLevelRobotBodyPart.state.primary) {
                float max = part is RobotLevelRobotChest ? state.orb.chestHP :
                    part is RobotLevelRobotHatch ? state.shotBot.hatchGateHealth : state.hose.health;
                return new HitboxHealth(part.currentHealth[0], max);
            }
            if (part is RobotLevelRobotChest && part.current == RobotLevelRobotBodyPart.state.secondary)
                return new HitboxHealth(part.currentHealth[1], state.heart.heartHP);
            return null;
        }
        if (actor is BaronessLevelBaroness baroness) {
            // Her shotgun retreat counter isn't a health pool.
            if (!baroness.isEasyFinal || baroness.properties == null) return null;
            return new HitboxHealth(baroness.properties.CurrentHealth, baroness.properties.TotalHealth);
        }
#if v1_2 || v1_3
        if (actor is SallyStagePlayLevelFianceDeity || actor is SallyStagePlayLevelAngel) {
            var props = ((LevelProperties.SallyStagePlay.Entity)actor).properties;
            if (props == null) return null;
            if (SallyStagePlayLevelAngel.extraHP > 0f && (!(actor is SallyStagePlayLevelAngel angel) || angel.killedHusband))
                return new HitboxHealth(SallyStagePlayLevelAngel.extraHP, props.CurrentState.husband.deityHP);
            return new HitboxHealth(props.CurrentHealth, props.TotalHealth);
        }
#endif
#if v1_3
        if (actor is SaltbakerLevelFeistTurret shaker)
            return new HitboxHealth(shaker.health, shaker.startHealth);
        if (actor is SaltbakerLevelHeart heart) return Read(heart.parent);
        if (actor is RumRunnersLevelSnout snout) return Read(snout.parent);
        if (actor is SnowCultLevelQuadShot cone && cone.properties != null)
            return new HitboxHealth(cone.health, cone.running ? cone.properties.hazardHealth : cone.properties.groundHealth);
#endif
        var source = Reader(actor.GetType());
        return (source.Local ?? source.Shared)?.Invoke(actor);
    }

    private sealed class HealthReader {
        internal Func<object, HitboxHealth?> Local;
        internal Func<object, HitboxHealth?> Shared;
        internal Func<object, float?> RawLocal;
        internal Func<object, float?> RawShared;
    }

    private static HealthReader Reader(Type type) {
        if (!readers.TryGetValue(type, out var read)) {
            read = BuildReader(type);
            readers.Add(type, read);
        }
        return read;
    }

    // Cache accessors by type only. Read the actual instance on every frame
    // so pooling, phase changes and savestate restores need no bookkeeping.
    private static HealthReader BuildReader(Type type) {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public |
                                   BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var reader = new HealthReader();
        for (Type t = type; t != null && t != typeof(UnityEngine.MonoBehaviour); t = t.BaseType) {
            foreach (string name in localNames) {
                var field = t.GetField(name, flags);
                if (field?.FieldType == typeof(float)) {
                    var get = AccessTools.FieldRefAccess<object, float>(field);
                    reader.RawLocal = actor => get(actor);
                    reader.Local = actor => Local(actor, get(actor));
                    return reader;
                }
                var property = t.GetProperty(name, flags);
                if (property?.PropertyType == typeof(float)) {
                    reader.RawLocal = actor => (float)property.GetValue(actor, null);
                    reader.Local = actor => Local(actor, (float)property.GetValue(actor, null));
                    return reader;
                }
            }
            var group = t.GetProperty("properties", flags);
            var groupField = t.GetField("properties", flags);
            Type pool = group?.PropertyType ?? groupField?.FieldType;
            var hp = pool?.GetProperty("CurrentHealth", BindingFlags.Instance | BindingFlags.Public);
            var total = pool?.GetField("TotalHealth", BindingFlags.Instance | BindingFlags.Public);
            if (hp?.PropertyType != typeof(float) || total?.FieldType != typeof(float)) continue;
            Func<object, object> dataGetter = actor => group != null ? group.GetValue(actor, null) : groupField.GetValue(actor);
            reader.RawShared = actor => {
                object data = dataGetter(actor);
                return data == null ? (float?)null : (float)hp.GetValue(data, null);
            };
            reader.Shared = actor => {
                object data = dataGetter(actor);
                if (data == null) return null;
                return new HitboxHealth((float)hp.GetValue(data, null), (float)total.GetValue(data));
            };
        }
        return reader;
    }
}
