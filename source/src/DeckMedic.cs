using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.FirstAid;

namespace CageBeastMobile;

internal sealed partial class Seats
{
    bool MedicDeck(World world,int medic,out CharacterId carrier)
    {
        carrier=CharacterId.None;
        var c=world.Characters.Cold(medic);
        if(c is not { IsPlayer:true,ModHold:not null,Medical.Incapacitated:false } || c.LastingId.IsNone || !Living(c)) return false;
        var row=crew.Find(x=>x.Gunner==c.LastingId);
        if(row.Beast.IsNone || !OnDeck(world,medic,row.Beast)) return false;
        carrier=world.LastingIds.Find(row.Beast);
        return Try(world,carrier,out int n) && world.Characters.Cold(n) is {IsPlayer:true} animal && Living(animal) && HasPack(animal);
    }

    // Only restrict the organic perma-job's native candidate list. Never mutate its shared sweep/grid buffer.
    internal List<int> DeckPatients(List<int> normal,World w,int m)
    {
        if(!MedicDeck(w,m,out var b)) return normal;
        var owner=w.Characters.Cold(b.Slot)!.LastingId;
        return normal.FindAll(n=>n==m || n==b.Slot || w.Characters.Cold(n) is {IsPlayer:true,ModHold:not null} && OnDeck(w,n,owner));
    }

    // The running job, not mere possession of a kit or an arbitrary order, grants relative range.
    internal bool DeckJobReach(World w,int m,CharacterId target,bool carrierOnly)
    {
        var c=w.Characters.Cold(m);
        if(c is not {ModHold:not null,Running:{Source:TaskSource.Job,Row:TaskType.JobMedic} run} || c.TreatTarget!=target || target.IsNone ||
            (uint)run.Job>=(uint)c.Jobs.Count || c.Jobs[run.Job].Type!=TaskType.JobMedic || !MedicDeck(w,m,out var b)) return false;
        if(target==b) return true;
        return !carrierOnly && Try(w,target,out var n) && w.Characters.Cold(n) is {IsPlayer:true} && OnDeck(w,n,w.Characters.Cold(b.Slot)!.LastingId);
    }
}

[HarmonyPatch(typeof(FirstAidSystem),"FindPatient")]
internal static class MountedMedicFinder
{
    static List<int> OnBoard(List<int> normal,World w,int medic,bool robotics,bool ordered)
    {
        if(robotics || ordered || w.Characters.Cold(medic) is not {IsPlayer:true,ModHold:not null} c || !c.Jobs.Any(j=>j.Type==TaskType.JobMedic)) return normal;
        return w.SystemOf<Seats>()?.DeckPatients(normal,w,medic) ?? normal;
    }
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input)
    {
        var target=AccessTools.Method(typeof(FirstAidSystem),"Candidates"); var code=input.ToList();
        if(code.Count(x=>x.Calls(target))!=1) throw new NotSupportedException("Unexpected Meitou 0.26.2 first-aid finder");
        foreach(var x in code){yield return x;if(!x.Calls(target))continue;
            yield return new(OpCodes.Ldarg_1);yield return new(OpCodes.Ldarg_2);
            yield return new(OpCodes.Ldarg_S,(byte)4);yield return new(OpCodes.Ldarg_S,(byte)5);
            yield return new(OpCodes.Call,AccessTools.Method(typeof(MountedMedicFinder),nameof(OnBoard)));
        }
    }
}
