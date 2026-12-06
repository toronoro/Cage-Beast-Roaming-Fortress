using System.IO;
using Meitou.Data.Fcs;
using Meitou.Modding;
namespace CageBeastMobile;
internal static class NomadPanniers {
    internal const string Id="39-CageBeastRoamingFortress.mod", Stock="40-CageBeastRoamingFortress.mod", Material="41-CageBeastRoamingFortress.mod";
    internal static bool Saddlery(string id) => id is Entry.Bag or Id;
    internal static void Attach(ModDataContext c) {
        string dir=Path.Combine(c.Folder,"art","panniers");
        var mat=c.Add(Material,FcsRecordType.MaterialSpecsClothing,"Nomad wool, leather and hemp");
        mat.Floats["specular mult"]=.28f;mat.Filenames["texture map"]=Path.Combine(dir,"canvas.dds");mat.Filenames["normal map"]=Path.Combine(dir,"canvas_n.dds");
        var bag=c.Edit(Id);bag.Filenames["mesh"]=bag.Filenames["mesh female"]=bag.Filenames["ground mesh"]=Path.Combine(dir,"panniers.mesh");bag.References["material"]=[new(Material,100,0,0)];bag.Filenames["icon"]=Path.Combine(c.Folder,"icons","cbm_nomad_panniers.png");
    }
}
