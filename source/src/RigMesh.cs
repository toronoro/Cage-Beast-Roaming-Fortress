using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Numerics;
using System.Collections.Generic;
using Meitou.Data.Ogre;
namespace CageBeastMobile;

// All positions are rest-space Ogre units. Per-part original normals and UVs survive the fit.
internal sealed class RigMesh
{
    internal readonly record struct Vertex(Vector3 P, Vector3 N, Vector2 Uv);
    readonly List<Vertex> verts = [];
    readonly List<int> indices = [];
    readonly List<(string Name,int Start)> parts = [];
    internal void Part(string name) => parts.Add((name,indices.Count/3));
    readonly Dictionary<Vertex,int> lookup = [];
    int Id(Vertex v){ if(lookup.TryGetValue(v,out int i))return i;lookup[v]=i=verts.Count;verts.Add(v);return i; }
    void Tri(Vertex a, Vertex b, Vertex c) { indices.Add(Id(a));indices.Add(Id(b));indices.Add(Id(c)); }
    internal void SmoothQuad(Vertex a,Vertex b,Vertex c,Vertex d){Tri(a,b,c);Tri(a,c,d);}
    internal void Stock(OgreMesh mesh, Matrix4x4 mat, int page, Func<int,bool>? filter=null)
    {
        if(!Matrix4x4.Invert(mat,out var inv))throw new InvalidDataException("Singular stock transform");
        var nm=Matrix4x4.Transpose(inv);
        foreach(var sub in mesh.SubMeshes){var vd=(sub.UseSharedVertices?mesh.SharedVertexData:sub.VertexData)!;
            var pts=vd.ReadPositions()!;var normals=vd.ReadFloats(vd.Find(OgreVertexSemantic.Normal)!);var uv=vd.ReadFloats(vd.Find(OgreVertexSemantic.TextureCoordinates)!);var ii=sub.Indices.Indices;
            Vertex V(uint j)=>new(Vector3.Transform(pts[j],mat),Vector3.Normalize(Vector3.TransformNormal(new(normals[3*j],normals[3*j+1],normals[3*j+2]),nm)),RigSurface.Page(page,uv[2*j],uv[2*j+1]));
            for(int i=0;i<ii.Length;i+=3)if(filter==null||filter(i/3))Tri(V(ii[i]),V(ii[i+1]),V(ii[i+2]));
        }
    }
    // The rear of a saddlebag is pressed to a plane; transform the original smooth normals by
    // the local differential, so the stock flap and the gussets retain their actual surface lighting.
    internal void FitStockBody(OgreMesh mesh,int faces,int page,Func<Vector3,Vector3> fit,string closure)
    {
        var sub=mesh.SubMeshes.Single();var vd=(sub.UseSharedVertices?mesh.SharedVertexData:sub.VertexData)!;
        var p=vd.ReadPositions()!;var n=vd.ReadFloats(vd.Find(OgreVertexSemantic.Normal)!);var uv=vd.ReadFloats(vd.Find(OgreVertexSemantic.TextureCoordinates)!);var ix=sub.Indices.Indices;
        if(ix.Length!=1171*3||faces!=419)throw new InvalidDataException("Unsupported stock travel pack");var v=new Dictionary<uint,Vertex>();
        Vertex At(uint j){if(v.TryGetValue(j,out var found))return found;var a=p[j];const float e=.012f;
            var x=fit(a+Vector3.UnitX*e)-fit(a-Vector3.UnitX*e);var y=fit(a+Vector3.UnitY*e)-fit(a-Vector3.UnitY*e);var z=fit(a+Vector3.UnitZ*e)-fit(a-Vector3.UnitZ*e);
            var N=Vector3.Normalize(n[3*j]*Vector3.Cross(y,z)+n[3*j+1]*Vector3.Cross(z,x)+n[3*j+2]*Vector3.Cross(x,y));
            var value=new Vertex(fit(a),N,RigSurface.Page(page,uv[2*j],uv[2*j+1]));v[j]=value;return value;}
        for(int k=0;k<faces*3;k+=3)Tri(At(ix[k]),At(ix[k+1]),At(ix[k+2]));
        // The wearable harness shared three seams with the body. Reconstruct those openings from
        // the retained triangles, not the harness. Reversed boundary winding makes a closed bag.
        var ids=new Dictionary<Vector3,int>();int Weld(uint j){var q=Vector3.Round(p[j]*10000f);if(!ids.TryGetValue(q,out int h))ids[q]=h=ids.Count;return h;}
        var edges=new Dictionary<(int,int),(int From,int To,uint Orig,int Uses)>();
        for(int k=0;k<faces*3;k+=3)for(int e=0;e<3;e++){
            uint j=ix[k+e];int a=Weld(j),b=Weld(ix[k+(e+1)%3]);var key=(Math.Min(a,b),Math.Max(a,b));
            if(edges.TryGetValue(key,out var edge))edges[key]=(edge.From,edge.To,edge.Orig,edge.Uses+1);else edges[key]=(a,b,j,1);
        }
        var cut=edges.Values.Where(e=>e.Uses==1).ToDictionary(e=>e.From);int rings=0;int sides=cut.Count;Part(closure);
        while(cut.Count>0){int start=cut.Keys.First(),pos=start;var ring=new List<Vector3>();
            do{if(!cut.Remove(pos,out var e))throw new InvalidDataException("Broken stock seam");ring.Add(p[e.Orig]);pos=e.To;}while(pos!=start);
            var mid=Vector3.Zero;foreach(var a in ring)mid+=a;mid/=ring.Count;
            for(int j=0;j<ring.Count;j++){var a=ring[(j+1)%ring.Count];var b=ring[j];var ap=fit(a);var bp=fit(b);var cp=fit(mid);
                var normal=Vector3.Normalize(Vector3.Cross(bp-ap,cp-ap));Vector2 U(Vector3 q)=>RigSurface.Swatch(5,.5f+q.X*.12f,(q.Y-8f)*.10f);
                Tri(new(ap,normal,U(a)),new(bp,normal,U(b)),new(cp,normal,U(mid)));
            }rings++;
        }
        if(rings!=3||sides!=17)throw new InvalidDataException("Unexpected stock pack seam layout");
    }
    internal void Quad(int sw,Vector3 a,Vector3 b,Vector3 c,Vector3 d,float u0=0,float v0=0,float u1=1,float v1=1)
    {
        var n=Vector3.Normalize(Vector3.Cross(b-a,c-a));if(!float.IsFinite(n.X))return;
        Vertex V(Vector3 p,float u,float v)=>new(p,n,RigSurface.Swatch(sw,u,v));
        var x=V(a,u0,v0);var y=V(b,u1,v0);var z=V(c,u1,v1);var w=V(d,u0,v1);Tri(x,y,z);Tri(x,z,w);
    }
    internal void Tube(Vector3 a,Vector3 b,float radius,int sw,int faces=9,float r2=-1)
    {
        var v=Vector3.Normalize(b-a);var u=Vector3.Normalize(Vector3.Cross(v,Math.Abs(v.Y)>.9f?Vector3.UnitX:Vector3.UnitY));var w=Vector3.Cross(v,u); if(r2<0)r2=radius;
        Vector3 Dir(int j)=>MathF.Cos(j*MathF.Tau/faces)*u+MathF.Sin(j*MathF.Tau/faces)*w;
        for(int j=0;j<faces;j++) {var d=Dir(j);var e=Dir(j+1);Quad(sw,a+radius*d,a+radius*e,b+r2*e,b+r2*d,(float)j/faces,0,(j+1f)/faces,1);
            Tri(new(a,-v,RigSurface.Swatch(sw,.5f,.5f)),new(a+radius*e,-v,RigSurface.Swatch(sw,.5f+.45f*MathF.Cos((j+1)*MathF.Tau/faces),.5f+.45f*MathF.Sin((j+1)*MathF.Tau/faces))),new(a+radius*d,-v,RigSurface.Swatch(sw,.5f+.45f*MathF.Cos(j*MathF.Tau/faces),.5f+.45f*MathF.Sin(j*MathF.Tau/faces))));
            Tri(new(b,v,RigSurface.Swatch(sw,.5f,.5f)),new(b+r2*d,v,RigSurface.Swatch(sw,.5f+.45f*MathF.Cos(j*MathF.Tau/faces),.5f+.45f*MathF.Sin(j*MathF.Tau/faces))),new(b+r2*e,v,RigSurface.Swatch(sw,.5f+.45f*MathF.Cos((j+1)*MathF.Tau/faces),.5f+.45f*MathF.Sin((j+1)*MathF.Tau/faces))));}
    }
    internal void Strap(Vector3 a,Vector3 b,float width,int sw, Vector3? widthAxis=null)
    {
        var dir=Vector3.Normalize(b-a);var u=widthAxis??Vector3.UnitZ;u=Vector3.Normalize(u-Vector3.Dot(u,dir)*dir)*(width*.5f);var w=Vector3.Normalize(Vector3.Cross(dir,u))*.115f;
        Quad(sw,a-u+w,a+u+w,b+u+w,b-u+w);Quad(sw,a+u-w,a-u-w,b-u-w,b+u-w);Quad(sw,a+u+w,a+u-w,b+u-w,b+u+w);Quad(sw,a-u-w,a-u+w,b-u+w,b-u-w);
    }
    internal void Save(string path)
    {
        File.WriteAllLines(Path.ChangeExtension(path,".groups.tsv"),parts.Select((p,i)=>p.Name+"\t"+p.Start+"\t"+((i+1<parts.Count?parts[i+1].Start:indices.Count/3)-p.Start)));
        using var file=File.Create(path);using var w=new BinaryWriter(file,Encoding.UTF8,true);
        void Chunk(ushort tag,Action body){long at=file.Position;w.Write(tag);w.Write(0);body();long end=file.Position;file.Position=at+2;w.Write(checked((int)(end-at)));file.Position=end;}
        void Line(string t)=>w.Write(Encoding.ASCII.GetBytes(t+"\n"));void V3(Vector3 v){w.Write(v.X);w.Write(v.Y);w.Write(v.Z);}
        w.Write((ushort)0x1000);Line("[MeshSerializer_v1.8]");Chunk(0x3000,()=>{w.Write(true);Chunk(0x4000,()=>{Line("CaravanSaddler");w.Write(false);w.Write(indices.Count);bool wide=verts.Count>65535;w.Write(wide);foreach(int i in indices)if(wide)w.Write(i);else w.Write((ushort)i);
            Chunk(0x5000,()=>{w.Write(verts.Count);Chunk(0x5100,()=>{foreach(var (ty,sem,ofs) in new[]{(2,1,0),(2,4,12),(1,7,24)})Chunk(0x5110,()=>{foreach(int e in new[]{0,ty,sem,ofs,0})w.Write((ushort)e);});});Chunk(0x5200,()=>{w.Write((ushort)0);w.Write((ushort)32);Chunk(0x5210,()=>{foreach(var v in verts){V3(v.P);V3(v.N);w.Write(v.Uv.X);w.Write(v.Uv.Y);}});});});
            for(int i=0;i<verts.Count;i++)Chunk(0x4100,()=>{w.Write(i);w.Write((ushort)15);w.Write(1f);});});Chunk(0x6000,()=>Line("cage_beast.skeleton"));Chunk(0x9000,()=>{V3(verts.Select(v=>v.P).Aggregate(Vector3.Min));V3(verts.Select(v=>v.P).Aggregate(Vector3.Max));w.Write(verts.Max(v=>v.P.Length()));});});
    }
}
