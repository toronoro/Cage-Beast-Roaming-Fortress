using System;
using System.Linq;
using System.Numerics;
using Meitou.Data.Ogre;
namespace CageBeastMobile;

// The pivot is at the cage floor, not at the centre of the animal. +Z is forward.
internal static class CageMount
{
    static float Rad(float d) => d*MathF.PI/180;
    static int Sign(int slot) => SeatLayout.Left(slot) ? -1 : 1;
    internal static Vector3 Seat(int slot)
    {
        float aft = (slot/2) switch { 0 => -1.75f, 1 => 0, _ => 1.55f };
        return SeatLayout.WornOrigin(slot) + new Vector3(0,0,aft);
    }
    static Matrix4x4 Orientation(int slot)
    {
        int row=slot/2, s=Sign(slot);
        float fan=row switch{0=>-9f,1=>1.5f,_=>9f};
        float foreLean=row switch{0=>-3.4f,1=>4.3f,_=>6.6f};
        float inLean=row switch{0=>5.5f,1=>4.8f,_=>5.4f};
        return Matrix4x4.CreateRotationY(Rad(s*(90-fan))) * Matrix4x4.CreateRotationZ(Rad(s*inLean)) * Matrix4x4.CreateRotationX(Rad(foreLean));
    }
    internal static Vector3 Facing(int slot) => Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ,Orientation(slot)));
    internal static void Hang(RigMesh mesh, OgreMesh stock, int slot)
    {
        int s=Sign(slot); var floor=Seat(slot);var transform=Matrix4x4.CreateScale(.591f,.52f,.685f)*Orientation(slot)*Matrix4x4.CreateTranslation(floor-new Vector3(0,.45f,0));
        mesh.Part("cage-"+slot);mesh.Stock(stock,transform,1);
        // End both hangers on actual points of the stock inner crown. Tilt moves the clips with the bars.
        var sub=stock.SubMeshes[0];var vertices=(sub.UseSharedVertices?stock.SharedVertexData:sub.VertexData)!.ReadPositions()!;
        for(int k=-1;k<=1;k+=2){var target=new Vector3(k*4.65f,25.4f,-5.05f);var v=vertices.MinBy(p=>Vector3.DistanceSquared(p,target));var clip=Vector3.Transform(v,transform);
            var end=LoadBed.Spine(s,Math.Clamp(clip.Z+s*k*.18f,-11.55f,14.04f));mesh.Part("hanger-"+slot+"-"+k);mesh.Strap(end,clip,.73f,0);
            mesh.Tube(clip-new Vector3(.21f,0,0),clip+new Vector3(.21f,0,0),.29f,7,9);
        }
    }
}
