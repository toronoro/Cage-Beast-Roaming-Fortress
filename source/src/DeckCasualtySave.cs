using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Meitou.Simulation.Factions;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Save;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace CageBeastMobile;
internal sealed partial class Seats {
    internal HashSet<LastingId> SavedDeckIds() => crew.Select(row=>row.Gunner).ToHashSet();
}
// Native NPC platoons already materialize their saved corpses. The 0.25.0 player loader explicitly skips them.
// Look up the exact saved deck roster BEFORE the first tick, and only make the skipped original matching record.
// No medical flag is changed, no new lasting id is given, and no synthetic character is created from a template.
[HarmonyPatch(typeof(SaveLoader),"LoadPlayerPlatoon")]
internal static class SaddleBodyLoad {
    static readonly ConditionalWeakTable<LoadedSave,HashSet<LastingId>> Rosters=new();
    static readonly Type Saved=typeof(SaveLoader).Assembly.GetType("Meitou.Simulation.Saving.SavedCharacters",true)!;
    static readonly MethodInfo ReadParts=AccessTools.Method(Saved,"Read"), Make=AccessTools.Method(Saved,"Make");
    static readonly PropertyInfo Medical=ReadParts.ReturnType.GetProperty("Medical")!;
    static readonly Func<byte[],Dictionary<string,byte[]>> Entries=AccessTools.MethodDelegate<Func<byte[],Dictionary<string,byte[]>>>(
        AccessTools.Method(typeof(IMod).Assembly.GetType("Meitou.Modding.ModSaveFile",true),"Read"));
    static readonly Func<LastingIds,SaveCharacter,LastingId> ForSaved=AccessTools.MethodDelegate<Func<LastingIds,SaveCharacter,LastingId>>(AccessTools.Method(typeof(LastingIds),"ForSaved"));
    static HashSet<LastingId> ReadRoster(LoadedSave loaded) {
        if(!loaded.Source.ModData.TryGetValue(Entry.Owner,out var file)) return [];
        try {
            if(!Entries(file).TryGetValue("seats",out var bytes)) return [];
            var decoded=new Seats(_=>{},null);using var stream=new MemoryStream(bytes,false);decoded.Read(stream);return decoded.SavedDeckIds();
        } catch(IOException){return [];} catch(InvalidDataException){return [];}
    }
    static void Postfix(World world,SavePlatoon platoon,PopulationData data,SaveLoadOptions options,LoadedSave loaded,int playerIndex,
        Dictionary<string,RaceData?> races,Dictionary<string,BodyPartTemplate?> parts,object assembly,SavedPopulation context) {
        var roster=Rosters.GetValue(loaded,ReadRoster);if(roster.Count==0) return;
        var squad=loaded.PlayerPlatoons[^1].Squad;
        foreach(var sc in platoon.Characters) {
            if(loaded.SpawnedSlots.Contains((platoon.Name,sc.Handle.I)) || !roster.Contains(ForSaved(world.LastingIds,sc))) continue;
            var saved=ReadParts.Invoke(null,[sc,platoon.Name,data,options.Appearances,races,parts,null]);
            if(saved==null || Medical.GetValue(saved) is not MedicalState {Dead:true}) continue;
            var id=(CharacterId)Make.Invoke(null,[world,saved,platoon.Name,squad,playerIndex,playerIndex,true,sc.Position,SaveRotation.YawOf(sc.Rotation),
                CharacterTask.Idle,SpeedMode.Free,data,assembly,context,null,loaded.Notes])!;
            world.Characters.Cold(id.Slot)!.DiedTick=world.Tick;
            squad.Members.Add(id);context.Spawned[(sc.Handle.C,sc.Handle.I)]=id;loaded.Characters.Add(id);loaded.SpawnedSlots.Add((platoon.Name,sc.Handle.I));
            loaded.Notes.Remove($"{platoon.Name}: {sc.Name} is dead in the save; not made, and kept as it is when saving.");
        }
    }
}
// In 0.25 the parked wild-sector save enumerates only StoredSquad.Members. NPC corpses actually reside in .Dead.
// Supply a read-only projection to this ONE writer; do not change the native stored squad or turn a corpse into a living member.
[HarmonyPatch(typeof(SaveCapture),"WriteSiteSquads")]
internal static class SaddleSectorSave {
    static List<StoredMember> Written(StoredSquad squad,World world) {
        var live=squad.Members;
        if(squad.Dead.Count==0 || world.SystemOf<Seats>() is not {} seats) return live;
        List<StoredMember>? combined=null;
        foreach(var m in squad.Dead) if(seats.Assigned(m.Cold.LastingId)) (combined??=new List<StoredMember>(live)).Add(m);
        return combined??live;
    }
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code) =>
        WithWorld(code,AccessTools.PropertyGetter(typeof(StoredSquad),"Members"),AccessTools.Method(typeof(SaddleSectorSave),"Written"),OpCodes.Ldarg_0,3);
    internal static IEnumerable<CodeInstruction> WithWorld(IEnumerable<CodeInstruction> code,MethodInfo from,MethodInfo to,OpCode load,int expected) {
        int count=0;foreach(var op in code){if(op.Calls(from)){++count;yield return new CodeInstruction(load).MoveLabelsFrom(op).MoveBlocksFrom(op);yield return new CodeInstruction(OpCodes.Call,to);}else yield return op;}
        if(count!=expected)throw new InvalidOperationException("Unsupported 0.25.0 seat storage path: "+from.Name+" x "+count);
    }
}
// Even with KeepWild switched off, use the native keep/store route for the specific squad while it transports a casualty.
[HarmonyPatch(typeof(PopulationSystem),"KeepOccupiers")]
internal static class SaddleSectorUnload {
    static readonly MethodInfo Original=AccessTools.Method(typeof(PopulationSystem),"Occupying");
    static readonly Func<Squad,bool> Occupying=AccessTools.MethodDelegate<Func<Squad,bool>>(Original);
    static bool AlsoKeep(Squad squad,World world)=>Occupying(squad) || world.SystemOf<Seats>()?.HasPatients(world,squad)==true;
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)=>
        SaddleSectorSave.WithWorld(code,Original,AccessTools.Method(typeof(SaddleSectorUnload),"AlsoKeep"),OpCodes.Ldarg_1,1);
}

