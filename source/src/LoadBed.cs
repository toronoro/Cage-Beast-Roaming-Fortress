using System;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using System.IO;
using Meitou.Data.Ogre;
namespace CageBeastMobile;

// Load path: sack -> leather-covered bed -> transverse stays -> the same rails as the cage hangers.
internal static class LoadBed
{
    internal static Vector3 Spine(int side,float z) => new(side*(14.55f-.023f*z),44.55f+.079f*z,z);
    static Vector3 Inner(int side,float z) => new(side*5.45f,Spine(side,z).Y+.10f,z);
    internal static float Deck(float x,float z) => 44.55f+.079f*z+.53f+.012f*(14.55f-MathF.Abs(x));
    static Vector3 BedPoint(int s,float x,float z) => new(s*x,Deck(x,z),z);
    internal const float Nose=13.98f;
    static void Railwork(RigMesh m,int s)
    {
        const float rear=PannierFrame.Rear;
        m.Part("rack-"+s);m.Tube(Spine(s,rear-.12f),Spine(s,Nose+.22f),.45f,2,10);m.Tube(Inner(s,rear-.12f),Inner(s,Nose+.22f),.41f,2,10);
        m.Part("deck-"+s);const int N=10;var down=Vector3.UnitY*.29f;
        void Q(int sw,Vector3 a,Vector3 b,Vector3 c,Vector3 d,float u,float v){if(s>0)m.Quad(sw,a,b,c,d,u,0,v,1);else m.Quad(sw,b,a,d,c,v,0,u,1);}
        for(int i=0;i<N;i++){
            float u=i/(float)N,v=(i+1f)/N,z=rear+(Nose-rear)*u,t=rear+(Nose-rear)*v;
            var a=BedPoint(s,5.25f,z);var b=BedPoint(s,Math.Abs(Spine(s,z).X),z);var c=BedPoint(s,Math.Abs(Spine(s,t).X),t);var e=BedPoint(s,5.25f,t);
            Q(5,a,e,c,b,u,v);Q(5,b-down,c-down,e-down,a-down,u,v);Q(0,b,c,c-down,b-down,u,v);Q(0,a-down,e-down,e,a,u,v);
            if(i==0)Q(0,a,b,b-down,a-down,0,1);if(i==N-1)Q(0,e-down,c-down,c,e,0,1);
        }
        foreach(var (z,id) in new[]{(rear+.18f,"rear"),(PannierFrame.End-.18f,"fore"),(7f,"load-mid"),(13.2f,"load-front")}){
            m.Part("sill-"+id+"-"+s);var inside=Inner(s,z);var outside=Spine(s,z);m.Tube(inside,outside,.39f,2,9);
            float t=(z+14f)/31.1f;var tree=Vector3.Lerp(new(s*8.9f,CaravanDesign.Crown(8.9f,-13.4f)+1.2f,-14),new(s*8.3f,CaravanDesign.Crown(8.3f,16.9f)+1.6f,17.1f),t);
            m.Tube(tree,Vector3.Lerp(inside,outside,.65f),.39f,2,9);
            if(id=="rear"||id=="fore"){
                m.Part("end-brace-"+id+"-"+s);
                var heel=outside;var tip=PannierFrame.Cap(s,z);m.Tube(heel,tip,.265f,2,9,.25f);
                m.Tube(heel-Vector3.UnitZ*.23f,heel+Vector3.UnitZ*.23f,.50f,0,10);
            }
        }
    }
    readonly record struct Face(Vector3 A,Vector3 B,Vector3 C);
    sealed class Bundle
    {
        internal readonly Face[] Tri;
        internal Bundle(RigMesh mesh,OgreMesh stock,string name,int first,int count,Vector3 local,Vector3 size,float yaw,Vector3 at,Func<Vector3,float?> support,float settle)
        {
            var mat=Matrix4x4.CreateTranslation(-local)*Matrix4x4.CreateScale(size)*Matrix4x4.CreateRotationY(yaw)*Matrix4x4.CreateTranslation(at);
            var sub=stock.SubMeshes.Single();var vp=(sub.UseSharedVertices?stock.SharedVertexData:sub.VertexData)!.ReadPositions()!;
            var idx=sub.Indices.Indices.Skip(first*3).Take(count*3).Select(i=>Vector3.Transform(vp[i],mat)).ToArray();
            float lift=float.NegativeInfinity;
            foreach(var q in idx)if(support(q) is float h)lift=Math.Max(lift,h-q.Y);
            if(!float.IsFinite(lift))throw new InvalidDataException("No support under "+name);
            Vector3 Rest(Vector3 q){q.Y+=lift-settle;return q;}
            Tri=new Face[count];for(int i=0;i<count;i++)Tri[i]=new(Rest(idx[3*i]),Rest(idx[3*i+1]),Rest(idx[3*i+2]));
            mesh.Part(name);mesh.Stock(stock,mat*Matrix4x4.CreateTranslation(0,lift-settle,0),0,t=>first<=t&&t<first+count);
        }
        internal float Top(float x,float z)
        {
            float hi=float.NegativeInfinity;
            foreach(var t in Tri){var u=t.B-t.A;var v=t.C-t.A;float det=u.X*v.Z-u.Z*v.X;if(Math.Abs(det)<1e-8f)continue;
                float dx=x-t.A.X,dz=z-t.A.Z,a=(dx*v.Z-dz*v.X)/det,b=(u.X*dz-u.Z*dx)/det;
                if(a>=0&&b>=0&&a+b<=1)hi=Math.Max(hi,t.A.Y+a*u.Y+b*v.Y);}
            return hi;
        }
    }
    internal static void Pack(RigMesh m,OgreMesh g,int s)
    {
        Railwork(m,s);float flip=s<0?MathF.PI:0;
        float? Board(Vector3 p)=>Math.Abs(p.X)>=5.25f&&Math.Abs(p.X)<=Math.Abs(Spine(s,p.Z).X)&&p.Z>=PannierFrame.Rear&&p.Z<=Nose?Deck(p.X,p.Z):null;
        var aft=new Bundle(m,g,"sack-aft-"+s,174,330,new(5.1f,23.15f,-6.05f),new(1.06f,.96f,1.02f),flip+.22f*s,new(s*11.2f,0,5.1f),Board,.32f);
        var fore=new Bundle(m,g,"sack-fore-"+s,1118,260,new(3.75f,21.6f,-9.85f),new(1.14f,.86f,1.04f),flip-.53f*s,new(s*11.45f,0,9.72f),Board,.32f);
        float? Stacked(Vector3 p){float h=Math.Max(aft.Top(p.X,p.Z),fore.Top(p.X,p.Z));return float.IsFinite(h)?h:null;}
        var cap=new Bundle(m,g,"sack-cap-"+s,1378,224,new(-4.45f,21.15f,-10.3f),new(.98f,.85f,1.02f),flip+.88f*s,new(s*9.9f,0,7.1f),Stacked,.50f);
        var all=new[]{aft,fore,cap};
        for(int k=0;k<2;k++){float z=k==0?4.7f:9.75f, skew=k==0?1.15f:-.92f;
            Bind(m,"girth-"+s+"-"+k,all,Inner(s,z-skew),Spine(s,z+skew),.68f,0);}
        // A separate, thinner lengthwise stay joins the bundle to the rear panel and the front crossbar.
        var rear=PannierFrame.Cap(s,PannierFrame.End-.18f);
        var nose=Vector3.Lerp(Inner(s,13.2f),Spine(s,13.2f),.68f);
        Bind(m,"fore-stay-"+s,all,rear,nose,.28f,4);
    }
    // Cross-section of the actual bags. The upper convex envelope from anchor to anchor is a taut strap path.
    // It can bridge the valley between two touching bags but cannot pass through their outer surface.
    static void Bind(RigMesh m,string label,Bundle[] bundles,Vector3 start,Vector3 end,float width,int sw)
    {
        var origin=new Vector3(start.X,0,start.Z);var axis=Vector3.Normalize(new Vector3(end.X-start.X,0,end.Z-start.Z));var across=new Vector3(-axis.Z,0,axis.X);
        var a=new Vector2(0,start.Y);var b=new Vector2(Vector3.Dot(end-origin,axis),end.Y);var all=new List<Vector2>{a,b};
        foreach(var bun in bundles)foreach(var f in bun.Tri){Cut(f.A,f.B);Cut(f.B,f.C);Cut(f.C,f.A);}
        void Cut(Vector3 p,Vector3 q){float x=Vector3.Dot(p-origin,across),y=Vector3.Dot(q-origin,across);if((x>0)==(y>0)||Math.Abs(x-y)<1e-7f)return;
            var v=Vector3.Lerp(p,q,x/(x-y));float along=Vector3.Dot(v-origin,axis);if(along>.001f&&along<b.X-.001f)all.Add(new(along,v.Y));}
        if(all.Count<5)throw new InvalidDataException("No cargo at lashing "+label);
        var hull=new List<Vector2>();foreach(var v in all.Distinct().OrderBy(p=>p.X).ThenByDescending(p=>p.Y)){
            while(hull.Count>1 && Turn(hull[^2],hull[^1],v)>=-.00001f)hull.RemoveAt(hull.Count-1);hull.Add(v);}
        static float Turn(Vector2 p,Vector2 q,Vector2 r)=>(q.X-p.X)*(r.Y-p.Y)-(q.Y-p.Y)*(r.X-p.X);
        Vector3 At(int j){var point=hull[j];if(j>0&&j<hull.Count-1){var t=Vector2.Normalize(Vector2.Normalize(point-hull[j-1])+Vector2.Normalize(hull[j+1]-point));point+=new Vector2(-t.Y,t.X)*.065f;}return origin+axis*point.X+Vector3.UnitY*point.Y;}
        m.Part(label);for(int j=1;j<hull.Count;j++){var p=At(j-1);var q=At(j);m.Strap(p,q,width,sw,across);
            if(sw==0){var seam=across*(width*.37f);m.Tube(p+seam,q+seam,.046f,4,5);}}
        foreach(var pivot in new[]{start,end})m.Tube(pivot-width*.58f*across,pivot+width*.58f*across,.23f,7,9);
    }
}
