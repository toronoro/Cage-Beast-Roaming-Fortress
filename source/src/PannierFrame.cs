using System;
using System.Numerics;
using Meitou.Data.Ogre;
namespace CageBeastMobile;

// Rear/End are the cut edges of BOTH the fabric and the shelf. +Z is forward.
internal static class PannierFrame
{
    internal const float Rear=-12.70f, End=2.90f;
    internal static float WoodY(float z)=>44.55f+.079f*z;
    static float Upper(float z)=>51.4f+(z+13f)*.19f;
    static float Plane(float y,float z)=>10.08f-.175f*(y-45f)+.016f*z;
    static Vector3 On(int s,float y,float z,float outwards=0)=>new(s*(Plane(y,z)+outwards),y,z);
    internal static Vector3 Cap(int s,float z)=>On(s,Upper(z),z);
    static Vector3 Point(int s,float z,float h,float face)
    {
        float bottom=LoadBed.Deck(10,z)-.035f,top=Upper(z)-.23f,y=bottom+h*(top-bottom);
        float v=(z-Rear)/(End-Rear);float sag=.065f*MathF.Sin(v*MathF.PI*4)*MathF.Sin(h*MathF.PI);
        return On(s,y,z,sag+face*.09f);
    }
    // A closed 0.18-unit double cloth. Independent outward normals, same weave on the inside,
    // with the two surfaces sewn to one another at the top, bottom and two ends.
    static void Canvas(RigMesh m,int s)
    {
        const int nz=18,ny=4;
        foreach(int side in new[]{-1,1}){
            m.Part((side==1?"canvas-out-":"canvas-in-")+s);
            for(int j=0;j<nz;j++)for(int i=0;i<ny;i++){
                float v=j/(float)nz,w=(j+1f)/nz,h=i/(float)ny,t=(i+1f)/ny,z=Rear+(End-Rear)*v,zz=Rear+(End-Rear)*w;
                var a=Point(s,z,t,side);var b=Point(s,zz,t,side);var c=Point(s,zz,h,side);var e=Point(s,z,h,side);
                if(s*side>0)m.Quad(1,a,b,c,e,v,1-t,w,1-h);else m.Quad(1,b,a,e,c,w,1-t,v,1-h);
            }
        }
        m.Part("canvas-seam-"+s);
        void Seam(Vector3 a,Vector3 b,Vector3 c,Vector3 e){if(s>0)m.Quad(0,a,b,c,e);else m.Quad(0,e,c,b,a);}
        for(int j=0;j<nz;j++){
            float z=Rear+(End-Rear)*j/nz,zz=Rear+(End-Rear)*(j+1)/nz;
            Seam(Point(s,z,1,1),Point(s,z,1,-1),Point(s,zz,1,-1),Point(s,zz,1,1));
            Seam(Point(s,z,0,-1),Point(s,z,0,1),Point(s,zz,0,1),Point(s,zz,0,-1));
            m.Tube(Point(s,z,0,1),Point(s,zz,0,1),.12f,0,7);
        }
        for(int i=0;i<ny;i++){float h=i/(float)ny,t=(i+1f)/ny;
            Seam(Point(s,Rear,h,1),Point(s,Rear,h,-1),Point(s,Rear,t,-1),Point(s,Rear,t,1));
            Seam(Point(s,End,h,-1),Point(s,End,h,1),Point(s,End,t,1),Point(s,End,t,-1));}
    }
    // Broad thin timber cleats. Their backs lie against the cloth and their ends lap the posts;
    // the outside plane bears on the five-unit-wide, pressed back of the cargo shell.
    static void Cleat(RigMesh m,int s,float height,string name)
    {
        m.Part("bag-cleat-"+name+"-"+s);
        float a=Rear+.17f,b=End-.17f;
        Vector3 P(float z,float y,float x)=>On(s,WoodY(z)+height+y,z,x);
        var p=P(a,-.27f,.38f);var q=P(a,.27f,.38f);var r=P(b,.27f,.38f);var t=P(b,-.27f,.38f);
        var u=P(a,-.27f,.048f);var v=P(a,.27f,.048f);var w=P(b,.27f,.048f);var x=P(b,-.27f,.048f);
        void Q(Vector3 a,Vector3 b,Vector3 c,Vector3 d){if(s>0)m.Quad(2,a,b,c,d);else m.Quad(2,d,c,b,a);}
        Q(p,q,r,t);Q(x,w,v,u);Q(q,v,w,r);Q(u,p,t,x);Q(u,v,q,p);Q(t,r,w,x);
    }
    static void JointWrap(RigMesh m,int s,float z)
    {
        var p=Cap(s,z);const int n=9;for(int k=0;k<3;k++){float zz=-.24f+.26f*k;
        for(int i=0;i<n;i++){Vector3 W(int j){float a=j*MathF.Tau/n;return p+new Vector3(.51f*MathF.Cos(a),.50f*MathF.Sin(a),zz+.25f*j/n);}m.Tube(W(i),W(i+1),.067f,4,5);}}
    }
    internal static void Frame(RigMesh m,int s)
    {
        Canvas(m,s);
        foreach(var (z,n) in new[]{(Rear+.18f,"rear"),(End-.18f,"fore")}){
            m.Part("wall-post-"+n+"-"+s);m.Tube(On(s,WoodY(z)-.13f,z),Cap(s,z)+Vector3.UnitY*.16f,.42f,2,10,.39f);
        }
        m.Part("panel-"+s);m.Tube(Cap(s,Rear-.09f),Cap(s,End+.09f),.48f,2,11,.44f);
        JointWrap(m,s,Rear+.18f);JointWrap(m,s,End-.18f);
        Cleat(m,s,2.85f,"lower");Cleat(m,s,5.70f,"upper");
    }
    internal static void Bag(RigMesh m,OgreMesh stock,int s)
    {
        // In the stock large pack 0..418 are the flap, pockets and body. 419..939 are the
        // clasp straps and dangling tails; 940..1170 are the wearable shoulder harness. Drop both.
        // Shape only the back: gentle compression up to the back-panel fold preserves the flap and pockets.
        Vector3 Fit(Vector3 p){float z=-5.05f+s*(p.X-.145f)*1.40f, y=LoadBed.Deck(12,z)+(p.Y-9.296f)*1.015f-.17f;
            float depth=-p.Z-2.75f,compressed=depth*(depth<0?.032f:1.23f);
            return On(s,y,z,.32f+compressed);}
        m.Part("ruck-"+s);m.FitStockBody(stock,419,2,Fit,"bag-lined-back-"+s);
    }
}
