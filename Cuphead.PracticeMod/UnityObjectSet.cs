using System.Collections.Generic;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod;

internal static class UnityObjectSet {
    // On Cuphead's Unity builds a destroyed wrapper can return ID 0. RemoveWhere
    // then searches the wrong hash bucket. Only rebuild when something died,
    // keeping live objects (including inactive and parked ones) indexed by ID.
    public static void PruneDestroyed<T>(HashSet<T> objects) where T : Object {
        foreach (T item in objects) {
            if (item != null) {
                continue;
            }
            T[] entries = new T[objects.Count];
            objects.CopyTo(entries);
            objects.Clear();
            foreach (T entry in entries) {
                if (entry != null) {
                    objects.Add(entry);
                }
            }
            return;
        }
    }
}
