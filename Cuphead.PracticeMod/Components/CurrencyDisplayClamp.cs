using System;
using System.Collections.Generic;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using UnityEngine;
using UnityEngine.UI;
using OpCodes = Mono.Cecil.Cil.OpCodes;

namespace BepInEx.CupheadPracticeMod.Components;

// Recollecting coins (or Add Coin) can raise currency past the highest number sprite the
// game authored for the map/shop UI. The vanilla lookups index those sprite arrays with
// the raw currency and throw IndexOutOfRangeException; the 1.3 shop already clamps its
// index, so the unclamped map lookup (all versions) and shop lookup (before 1.3) clamp too.
[HarmonyPatch]
internal static class CurrencyDisplayClamp {
    private static readonly AccessTools.FieldRef<MapUICoins, PlayerId> MapPlayerId =
        AccessTools.FieldRefAccess<MapUICoins, PlayerId>("playerId");
    private static readonly AccessTools.FieldRef<MapUICoins, Image> MapCoinImage =
        AccessTools.FieldRefAccess<MapUICoins, Image>("coinImage");
    private static readonly AccessTools.FieldRef<MapUICoins, Image> MapNumberImage =
        AccessTools.FieldRefAccess<MapUICoins, Image>("currencyNbImage");
    private static readonly AccessTools.FieldRef<MapUICoins, Sprite[]> MapNumberSprites =
        AccessTools.FieldRefAccess<MapUICoins, Sprite[]>("coinSprites");
    private static readonly AccessTools.FieldRef<MapUICoins, Transform> MapDoubleDigitAnchor =
        AccessTools.FieldRefAccess<MapUICoins, Transform>("doubleDigitCoinTransform");
    private static readonly AccessTools.FieldRef<MapUICoins, Vector3> MapSingleDigitPosition =
        AccessTools.FieldRefAccess<MapUICoins, Vector3>("singleDigitCoinPosition");
    private static readonly AccessTools.FieldRef<MapUICoins, int> MapPreviousCurrency =
        AccessTools.FieldRefAccess<MapUICoins, int>("previousCurrency");

    // MapUICoins.Update is identical in every supported build; replace it to clamp the
    // sprite lookup, preserving the multiplayer visibility and digit-anchor behavior.
    [HarmonyPatch(typeof(MapUICoins), "Update")]
    [HarmonyPrefix]
    private static bool ReplaceMapUpdate(MapUICoins __instance) {
        PlayerId playerId = MapPlayerId(__instance);
        Image coinImage = MapCoinImage(__instance);
        Image numberImage = MapNumberImage(__instance);
        if (playerId == PlayerId.PlayerTwo) {
            if (!PlayerManager.Multiplayer) {
                coinImage.enabled = false;
                numberImage.enabled = false;
                return false;
            }
            coinImage.enabled = true;
            numberImage.enabled = true;
        }
        int currency = PlayerData.Data.GetCurrency(playerId);
        if (currency != MapPreviousCurrency(__instance)) {
            MapPreviousCurrency(__instance) = currency;
            numberImage.sprite = ClampedNumberSprite(MapNumberSprites(__instance), currency);
            if (currency > 9) {
                coinImage.transform.localPosition = MapDoubleDigitAnchor(__instance).localPosition;
            } else {
                coinImage.transform.localPosition = MapSingleDigitPosition(__instance);
            }
        }
        return false;
    }

    private static Sprite ClampedNumberSprite(Sprite[] sprites, int currency) {
        if (sprites == null || sprites.Length == 0) {
            return null;
        }
        if (currency <= 0) {
            return sprites[0];
        }
        if (currency >= sprites.Length) {
            return sprites[sprites.Length - 1];
        }
        return sprites[currency];
    }

#if !v1_3
    // this.coinSprites[PlayerData.Data.GetCurrency(this.player)] in ShopScenePlayer.Update.
    [HarmonyPatch(typeof(ShopScenePlayer), "Update")]
    [HarmonyILManipulator]
    private static void ClampShopCurrencySprite(ILContext il) {
        ILCursor cursor = new ILCursor(il);
        if (cursor.TryGotoNext(MoveType.Before,
                i => (i.OpCode == OpCodes.Callvirt || i.OpCode == OpCodes.Call) &&
                     i.Operand is MethodReference getter && getter.Name == "GetCurrency") &&
            cursor.TryGotoNext(MoveType.Before,
                i => (i.OpCode == OpCodes.Callvirt || i.OpCode == OpCodes.Call) &&
                     i.Operand is MethodReference indexer && indexer.Name == "get_Item")) {
            cursor.EmitDelegate<Func<List<Sprite>, int, Sprite>>(ClampedNumberSprite);
            cursor.Remove();
        } else {
            Plugin.Log.LogWarning("CurrencyDisplayClamp: Can't find ShopScenePlayer coin sprite lookup");
        }
    }

    private static Sprite ClampedNumberSprite(List<Sprite> sprites, int currency) {
        if (sprites == null || sprites.Count == 0) {
            return null;
        }
        if (currency <= 0) {
            return sprites[0];
        }
        if (currency >= sprites.Count) {
            return sprites[sprites.Count - 1];
        }
        return sprites[currency];
    }
#endif
}
