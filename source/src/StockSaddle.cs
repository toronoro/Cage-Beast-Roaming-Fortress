using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Meitou.Content;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Ogre;
using Meitou.Modding;
namespace CageBeastMobile;
internal static class StockSaddle
{
    internal const string Material="7-CageBeastMobile.mod";
    internal static string Attach(ModDataContext c)
    {
        string dir=Path.Combine(c.Folder,"art","caravan"), mesh=Path.Combine(dir,"saddle.mesh");
        var mat=c.Add(Material,FcsRecordType.MaterialSpecsClothing,"Weathered caravan saddle");mat.Floats["specular mult"]=.52f;mat.Filenames["texture map"]=Path.Combine(dir,"weathered.dds");mat.Filenames["normal map"]=Path.Combine(dir,"weathered_n.dds");
        var bag=c.Edit(Entry.Bag);bag.Filenames["mesh"]=bag.Filenames["mesh female"]=bag.Filenames["ground mesh"]=mesh;bag.References["material"]=[new(Material,100,0,0)];
        bag.Bools["auto icon image"]=true;bag.Floats["icon zoom"]=15.1f;bag.Floats["icon offset H"]=5.1f;bag.Floats["icon offset V"]=-36.1f;bag.Floats["icon offset pitch"]=13;bag.Floats["icon offset yaw"]=-30;
        return "weathered sail caravan; seven ranged seats, six cages; mesh="+mesh;
    }

    // Request this shared look on the engine’s urgent queue when the ordinary mesh queue is full.
    // Keep worker preparation, upload budget and the normal ready/failed result. No synchronous reads.
    internal static void Prioritize(ModContext c)
    {
        var type=typeof(ModContext).Assembly.GetType("Meitou.Game.Rendering.Characters.CharacterContent");
        var fetch=type?.GetMethod("Fetched",[typeof(CharacterAppearance),typeof(bool),typeof(bool)]);
        if (fetch is not { IsStatic:false } || fetch.ReturnType!=typeof(bool) || fetch.GetParameters()[1].Name!="urgent")
        {
            c.Log("No compatible character fetch queue; using default draw priority.");
            return;
        }
        c.Harmony.Patch(fetch,prefix:new HarmonyMethod(typeof(StockSaddle),nameof(PrioritizeCarrier)));
    }

    static void PrioritizeCarrier(CharacterAppearance __0,ref bool __1)
    {
        if (!__1 && __0.Animal?.StringId==Entry.Animal && __0.AnimalBackpack?.StringId==Entry.Bag) __1=true;
    }
}
