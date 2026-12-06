using System;
using System.Numerics;

namespace CageBeastMobile;

// Save IDs 0 and 1 deliberately remain the 0.1/0.2 left and right rear cages.
internal static class SeatLayout
{
    internal const int Count = 6;
    internal const float FrontStep = 9.8f, FrontRise = .35f, FrontInset = .5f;
    internal static bool Valid(int slot) => (uint)slot < Count;
    internal static bool Left(int slot) => (slot & 1) == 0;
    internal static readonly int[] MenuOrder = [4, 2, 0, 5, 3, 1];
    static readonly string[] Names = ["Left Rear", "Right Rear", "Left Mid", "Right Mid", "Left Front", "Right Front"];
    static readonly string[] Keys = ["left-rear", "right-rear", "left-mid", "right-mid", "left-front", "right-front"];
    internal static string Name(int slot) => Names[slot];
    internal static int Parse(string value) => value.ToLowerInvariant() switch
    {
        "left" => 0, "right" => 1, var key => Array.IndexOf(Keys, key)
    };
    internal static Vector3 FrontOffset(bool left) => new(left ? FrontInset : -FrontInset, FrontRise, FrontStep);
    internal static Vector3 WornOrigin(int slot)
    {
        bool left = Left(slot);
        if (slot < 2) return new(left ? -14.75f : 14.15f, 29f, -5.7f);
        var middle = new Vector3(left ? -17.1f : 16.5f, 31.6f, 3.2f);
        return slot < 4 ? middle : middle + FrontOffset(left);
    }
    internal static Vector3 FallbackOrigin(int slot) => new(Left(slot) ? -21 : 21, 27.5f + slot / 2 * .6f, -7 + slot / 2 * 11.4f);
}
