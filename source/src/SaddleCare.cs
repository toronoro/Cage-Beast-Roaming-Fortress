using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.FirstAid;
using Meitou.Simulation.Player;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    // A click is bound to one live actor, one stable carrier and the occupant observed at this slot.
    // No task, wound, item or conversation belongs to the mod. These tickets only qualify native reach.
    sealed record Service(Request Click,CharacterId Target,long Issued);
    readonly Dictionary<CharacterId,Service> service=[];
    bool OnDeck(World w,int n,LastingId carrier) {
        var c=w.Characters.Cold(n)!;
        if(c.LastingId.IsNone || c.ModHold?.By!=DeckOwner(carrier) || !FreeOfOtherHolds(c,carrier)) return false;
        var row=crew.Find(r=>r.Beast==carrier && r.Gunner==c.LastingId);
        return !row.Gunner.IsNone && !pendingLanding.ContainsKey(row) && !lostPlatform.ContainsKey(row);
    }
    bool CanServe(World w,Request q,out CharacterId target) {
        target=CharacterId.None;
        if(q.Actors.Length!=1 || q.ExpectedCarrier.IsNone || q.ExpectedOccupant.IsNone || !Try(w,q.Beast,out int b) ||
            w.Characters.Cold(b) is not {} bc || bc.LastingId!=q.ExpectedCarrier || !Living(bc) || !HasPack(bc) ||
            !Try(w,q.Actors[0],out int m) || w.Characters.Cold(m) is not { IsPlayer:true, Medical.Incapacitated:false } mc || !Living(mc)) return false;
        if(q.Verb=="deck-aid") {
            if(!bc.IsPlayer || !OnDeck(w,m,q.ExpectedCarrier)) return false;
            if(q.Side==-1) {target=q.Beast;return q.ExpectedCarrier==q.ExpectedOccupant;}
            var row=crew.Find(r=>r.Beast==q.ExpectedCarrier && r.Pad==q.Side && r.Gunner==q.ExpectedOccupant);
            if(row.Gunner.IsNone) return false;
            target=w.LastingIds.Find(row.Gunner);
            return Try(w,target,out int n) && OnDeck(w,n,row.Beast) && Living(w.Characters.Cold(n)!);
        }
        if(mc.ModHold!=null || mc.DrawAnchor!=null || !mc.Carrying.IsNone || !CageHandler(mc) || !Alongside(w,m,b)) return false;
        var seat=seats.Find(s=>s.Beast==q.ExpectedCarrier && s.Side==q.Side && s.Npc==q.ExpectedOccupant);
        if(seat==null || Captive(w,seat,out int patient)!=CageIssue.None) return false;
        target=w.Characters.IdOf(patient);return true;
    }
    void StartService(World w,Request q) {
        if(!CanServe(w,q,out var patient)) {Say(w,SaddleText.T("Seat changed or out of reach.","Место изменилось или недоступно."));return;}
        var actor=q.Actors[0];bool talk=q.Verb=="cage-talk";
        if(talk && w.SystemOf<DialogueSystem>()?.CanTalk(w,patient.Slot,actor)!=true) {
            Say(w,SaddleText.T("No available dialogue.","Нет доступного диалога."));return;
        }
        service[actor]=new(q,patient,w.Tick);
        // Already in the sim input phase: bind and submit together, not a second unguarded click next tick.
        if(talk) w.SystemOf<DialogueSystem>()?.Inputs(w,[new TalkOrder(actor,patient){Tick=w.Tick}]);
        else w.SystemOf<FirstAidSystem>()?.Inputs(w,[new TreatOrder([actor],patient){Tick=w.Tick}]);
    }
    void PruneService(World w) {
        if(service.Count==0) return;
        foreach(var (actor,work) in service.ToArray()) {
            if(!Try(w,actor,out var m)) {service.Remove(actor);continue;}
            var c=w.Characters.Cold(m)!;var row=work.Click.Verb=="cage-talk"?TaskType.PlayerTalkTo:TaskType.FirstAidOrder;
            bool mine=c.OrderQueue.Any(o=>o.Row==row && o.Target==work.Target) || c.Running is {} a && a.Row==row && a.Target==work.Target;
            if(!mine && w.Tick>work.Issued+1) {service.Remove(actor);continue;}
            if(!CanServe(w,work.Click,out var patient) || patient!=work.Target) {
                if(mine) PlayerOrders.Stop(w,m,c);
                service.Remove(actor);
            }
        }
    }
    internal bool? ServiceReach(World w,int m,CharacterId target,bool talk) {
        if(service.TryGetValue(w.Characters.IdOf(m),out var work) && work.Target==target && (work.Click.Verb=="cage-talk")==talk)
            return CanServe(w,work.Click,out var current) && current==target;
        if(!talk && DeckJobReach(w,m,target,false)) return true;
        // Stock clicks must not gain reach through another floor just because the prisoner is elevated.
        if(Try(w,target,out int n) && w.Characters.Cold(n) is {IsImprisoned:true,InWhat:{} key} && key.StartsWith(Entry.Owner+":",StringComparison.Ordinal)) {
            var seat=seats.Find(s=>s.Key==key);if(seat!=null && (!Try(w,w.LastingIds.Find(seat.Beast),out int b) || !Alongside(w,m,b))) return false;
        }
        return null;
    }
    internal bool RelativeRest(World w,int m) => DeckJobReach(w,m,w.Characters.Cold(m)!.TreatTarget,true) ||
        service.TryGetValue(w.Characters.IdOf(m),out var work) && work.Click.Verb=="deck-aid" &&
        work.Click.Side==-1 && w.Characters.Cold(m)!.TreatTarget==work.Target && CanServe(w,work.Click,out var target) && target==work.Target;
}

[HarmonyPatch(typeof(DialogueSystem),"InTalkRange")]
internal static class SaddleTalkRange {
    static void Postfix(World world,int talker,int target,ref bool __result) {
        if(world.SystemOf<Seats>()?.ServiceReach(world,talker,world.Characters.IdOf(target),true) is bool reachable) __result=reachable;
    }
}
[HarmonyPatch(typeof(FirstAidSystem),"AskToStandStill")]
internal static class SaddleRelativeStop {
    static bool Prefix(World world,int medic) => world.SystemOf<Seats>()?.RelativeRest(world,medic)!=true;
}
[HarmonyPatch]
internal static class SaddleTreatmentGeometry {
    static IEnumerable<MethodBase> TargetMethods() => new[]{AccessTools.Method(typeof(FirstAidSystem),"Schedule"),AccessTools.Method(typeof(FirstAidSystem),"Act")};
    static bool Reach(bool normal,World world,int medic) => world.SystemOf<Seats>()?.ServiceReach(world,medic,world.Characters.Cold(medic)!.TreatTarget,false) ?? normal;
    static float Motion(float squared,World world,int medic) => world.SystemOf<Seats>()?.RelativeRest(world,medic)==true ? 0 : squared;
    // Use the same loop index as Cold(medic); never change a table position, velocity, a shared setting, or the treatment effect.
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,MethodBase original) {
        var code=instructions.ToList();var cold=AccessTools.Method(typeof(CharacterTable),"Cold",[typeof(int)]);
        var reach=AccessTools.Method(typeof(FirstAidSystem),"InReach");var speed=AccessTools.Method(typeof(FirstAidSystem),"Speed2",[typeof(Vector3)]);
        int first=code.FindIndex(x=>x.Calls(cold));int lastSpeed=code.FindLastIndex(x=>x.Calls(speed));
        if(first<=0 || !code[first-1].IsLdloc() || code.Count(x=>x.Calls(reach))!=1 || code.Count(x=>x.Calls(speed))!=(original.Name=="Act"?2:1))
            throw new NotSupportedException("Unsupported Meitou 0.25 first-aid geometry: "+original.Name);
        for(int i=0;i<code.Count;i++) {
            yield return code[i];if(!code[i].Calls(reach) && i!=lastSpeed) continue;
            yield return new CodeInstruction(OpCodes.Ldarg_1);yield return new CodeInstruction(code[first-1].opcode,code[first-1].operand);
            yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(SaddleTreatmentGeometry),i==lastSpeed?nameof(Motion):nameof(Reach)));
        }
    }
}
