using System;
using System.Numerics;
using HarmonyLib;
using Meitou.Data;
using Meitou.Content;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace CageBeastMobile;

// R4 is skinned rigidly to Spine3. CarriedLight.Position is in bind-model space,
// exactly the space of the six glass centres; the native rig conversion is done once by Meitou.
[HarmonyPatch]
internal static class SaddleLanterns
{
    // Patch only the implementation. On race-aware clients the four-argument overload is a forwarder,
    // and population generation calls the five-argument implementation directly.
    private static System.Reflection.MethodBase TargetMethod()
    {
        var type = typeof(CharacterAppearance);
        var record = typeof(GameRecord);
        const string name = nameof(CharacterAppearance.BuildAnimal);
        return type.GetMethod(name, [typeof(GameDatabase), typeof(string), record, record, record])
            ?? type.GetMethod(name, [typeof(GameDatabase), typeof(string), record, record])
            ?? throw new MissingMethodException(type.FullName, name);
    }

    private static readonly Vector3[] Glass =
    [
        new(0f, 68.46836f, 44.9616f), // Caravan lantern | Bow
        new(0f, 69.65479f, 2.05647f), // Caravan lantern | Middle
        new(0f, 68.15995f, -32.2326f), // Caravan lantern | Stern
        new(-14.73686f, 48.58399f, 29.65101f), // Deck pendant | Port
        new(14.74406f, 48.58399f, 29.65101f), // Deck pendant | Starboard
        new(0.0036f, 42.97322f, -27.5628f), // Deck pendant | Stern inset
    ];

    private static void Postfix(GameDatabase db, string installRoot, CharacterAppearance __result)
    {
        if (__result.AnimalBackpack?.StringId != Entry.Bag) return;
        if (db.Find("4002-gamedata.base") is not { } garruBag ||
            CarriedLights.From(db, installRoot, garruBag, false, new Random(0)) is not { } garru) return;

        // Six nearby lanterns share a limited output; do not stack six full Garru lights on one deck.
        // Keep the game's colour, effect and Night rule. No custom timer or per-frame light spawning.
        for (int i = 0; i < Glass.Length; i++)
        {
            var light = garru.Light with { Position = Glass[i], BuildingId = Entry.Bag,
                PlacementId = "cb-r4:lamp:" + i, Radius = garru.Light.Radius * 0.55f,
                Intensity = garru.Light.Intensity * 0.4f };
            __result.Lights.Add(new CarriedLight("Bip01 Spine3", light));
        }
    }
}
