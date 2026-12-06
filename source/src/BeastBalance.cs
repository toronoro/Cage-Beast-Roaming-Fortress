using System;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace CageBeastMobile;
// A species baseline added before age. Stored experience stays native on both old and new animals.
internal static class BeastBalance
{
    const float NativeToughness = 33, BaseToughness = 66, ElderFactor = 1.30f;
    const string Key = Entry.Owner + ".species";
    // 0.25 stops native growth at >= 1.1 but calls only values strictly above 1.1 Elder.
    internal static readonly float FirstElder = MathF.BitIncrement(AnimalData.GrowUntil);
    internal static bool AtStalledAge(CharacterCold cold, float age) =>
        age == AnimalData.GrowUntil && cold is { RecordId: Entry.Animal, Animal: not null, DiedTick: < 0, Medical: { Dead: false } };

    internal static void Apply(CharacterStats stats)
    {
        float age = stats.Scale;
        if (!float.IsFinite(age) || age < 0) return;
        // Scale is also saved biological age. Changing it would move the saddle, alter medical size and change growth.
        float ratio = AnimalData.AgeWord(age) == "Elder" ? ElderFactor / age : 1f;
        foreach (var stat in StatsInfo.RecordStats)
        {
            float trained = stats.Stored(stat);
            float basis = trained + (stat == StatsEnumerated.Toughness ? BaseToughness - NativeToughness : 0);
            float offset = basis * ratio - trained;
            if (offset == 0) stats.Modifiers.Remove(Key, stat);
            else stats.Modifiers.Set(Key, stat, offset);
        }
    }
    internal static void Refresh(World world)
    {
        var table = world.Characters;
        for (int i=0; i<table.HighWater; ++i)
            if (table.Next[i].Alive && table.Cold(i) is { RecordId: Entry.Animal, Stats: {} stats } cold)
            {
                // Loaded bodies restore Scale directly, bypassing SetAnimalAge. Repair only once, when live.
                if (AtStalledAge(cold, stats.Scale)) BodySystem.SetAnimalAge(cold, FirstElder);
                else Apply(stats);
            }
    }
}
[HarmonyPatch(typeof(BodyFactory), nameof(BodyFactory.Create))]
internal static class BeastBorn
{
    static void Postfix(GameRecord? character, (RaceData Race, CharacterStats Stats, MedicalState Medical) __result)
    { if (character?.StringId == Entry.Animal) BeastBalance.Apply(__result.Stats); }
}
[HarmonyPatch(typeof(BodySystem), nameof(BodySystem.SetAnimalAge))]
internal static class BeastGrowth
{
    static void Prefix(CharacterCold cold, ref float age)
    {
        if (BeastBalance.AtStalledAge(cold, age)) age = BeastBalance.FirstElder;
    }
    static void Postfix(CharacterCold cold, bool __result)
    { if (__result && cold.RecordId == Entry.Animal && cold.Stats is {} s && AnimalData.AgeWord(s.Scale)=="Elder") BeastBalance.Apply(s); }
}
