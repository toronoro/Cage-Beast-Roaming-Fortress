using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Meitou.Content;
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
}