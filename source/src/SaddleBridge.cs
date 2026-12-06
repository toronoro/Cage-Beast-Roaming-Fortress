using System;
using System.Numerics;
using System.Collections.Generic;
namespace CageBeastMobile;

// One cut of hide spanning BOTH saddle bars; +Z faces the animal's head. Rest-space units.
internal static class SaddleBridge
{
    const int Across=24, Along=36;
    static readonly Vector3 Up=Vector3.UnitY;
    static float Sqr(float x)=>x*x;
    static float Gauss(float offset,float radius)=>MathF.Exp(-Sqr(offset/radius));
    static float Width(float v)=>7.65f+1.37f*Sqr(2*v-1)+.32f*MathF.Sin(v*MathF.PI*2);
    static float Rear(float u)=>-16.9f+3.65f*MathF.Pow(Math.Abs(u),2.85f);
    static float Front(float u)=>17.35f-3.0f*MathF.Pow(Math.Abs(u),2.8f);
    static float Z(float u,float v)=>Rear(u)+(Front(u)-Rear(u))*v;
    static Vector3 Face(float u,float v)
    {
        float x=u*Width(v),z=Z(u,v),t=Math.Abs(u);
        // The skin actually breaks through the earlier thin blanket at both projecting ends.
        // A contoured padded core rises around the rear and front rolls, not a flat plate.
        float lift=2.62f-.47f*t*t + .96f*Gauss(v-.075f,.095f)+.71f*Gauss(v-.928f,.090f);
        lift+=.11f*Gauss(t-.76f,.12f)-.13f*Gauss(v-.48f,.25f)*(1-t*t);
        float fade=Math.Clamp(MathF.Min(v,1-v)/.088f,0,1);fade=fade*fade*(3-2*fade);
        // The rear half of the animal rolls independently of the saddle bone during walking.
        // Keep the last hand-width above that crest, while still tapering the sides onto the felt.
        float edge=1.72f+(v<.5f?1.55f:.40f)*(1-.64f*t*t);
        lift=edge+(lift-edge)*fade;
        lift+=.57f*(1-t*t)*Gauss(v-.035f,.075f);
        return new(x,CaravanDesign.Crown(x,z)+lift,z);
    }
    static Vector3 Normal(float u,float v)
    {
        const float h=.001f;var du=Face(u+h,v)-Face(u-h,v);var dv=Face(u,v+h)-Face(u,v-h);
        return Vector3.Normalize(Vector3.Cross(dv,du));
    }
    static RigMesh.Vertex Vertex(float u,float v)=>new(Face(u,v),Normal(u,v),RigSurface.Swatch(6,(1+u)*.5f,v));
    // Find the matching point of the curved cutting pattern for placing cargo and hardware on the top.
    internal static float Height(float x,float z)
    {
        float v=Math.Clamp((z+16.9f)/34.25f,0,1),u=0;
        for(int k=0;k<6;k++){u=Math.Clamp(x/Width(v),-1,1);v=Math.Clamp((z-Rear(u))/(Front(u)-Rear(u)),0,1);}
        return Face(u,v).Y;
    }
    internal static void Fit(RigMesh m)
    {
        m.Part("centre-hide");
        for(int j=0;j<Along;j++)for(int i=0;i<Across;i++){
            float a=-1+2f*i/Across,b=-1+2f*(i+1)/Across,v=(float)j/Along,w=(j+1f)/Along;
            m.SmoothQuad(Vertex(a,v),Vertex(a,w),Vertex(b,w),Vertex(b,v));
        }
        // Clockwise outline, enclosed bevel and gusset: from the hide down onto the textile pad.
        m.Part("centre-bound-edge");var outline=new List<(float U,float V)>();
        for(int j=0;j<Along;j++)outline.Add((-1,j/(float)Along));
        for(int i=0;i<Across;i++)outline.Add((-1+2f*i/Across,1));
        for(int j=Along;j>0;j--)outline.Add((1,j/(float)Along));
        for(int i=Across;i>0;i--)outline.Add((-1+2f*i/Across,0));
        for(int i=0;i<outline.Count;i++){
            var a=outline[i];var b=outline[(i+1)%outline.Count]; var t=Face(a.U,a.V);var n=Face(b.U,b.V);
            Vector3 Welt((float U,float V) q,Vector3 p){float w=2*q.V-1;return p+new Vector3(.17f*q.U,-.22f,.21f*w);}
            Vector3 Foot((float U,float V) q,Vector3 p){float xx=p.X-.56f*q.U,zz=p.Z-1.36f*(2*q.V-1);return new(xx,CaravanDesign.Crown(xx,zz)-.04f,zz);}
            var ba=Welt(a,t);var bb=Welt(b,n);var fa=Foot(a,t);var fb=Foot(b,n);
            var la=Vector3.Lerp(ba,fa,.38f);var lb=Vector3.Lerp(bb,fb,.38f);
            var pa=Vector3.Lerp(la,fa,.35f);var pb=Vector3.Lerp(lb,fb,.35f);
            m.Quad(5,t,ba,bb,n);m.Quad(0,ba,la,lb,bb);m.Quad(5,la,pa,pb,lb);m.Quad(1,pa,fa,fb,pb);
        }
        foreach(int side in new[]{-1,1})foreach(float z in new[]{-9.15f,10.35f}) Billet(m,side,z);
    }
    static Vector3 Tree(int side,float z)=>Vector3.Lerp(new(side*8.9f,CaravanDesign.Crown(8.9f,-13.4f)+1.2f,-14f),new(side*8.3f,CaravanDesign.Crown(8.3f,16.9f)+1.6f,17.1f),(z+14f)/31.1f);
    static void Billet(RigMesh m,int s,float z)
    {
        m.Part("centre-billet-"+s+"-"+(z<0?"rear":"front"));
        float skew=z<0?-.62f:.70f; var line=new List<Vector3>();float start=3.24f;
        var rail=Tree(s,z+skew);float ex=Math.Max(Math.Abs(rail.X)+.83f,8.83f);const int stations=12;
        for(int i=0;i<=stations;i++){float t=i/(float)stations, x=s*(start+(ex-start)*t),zz=z+t*skew;line.Add(new(x,Height(x,zz)+.105f,zz));}
        // Return around the outside, then under the wooden rail. The belt bites slightly into its surface.
        for(int j=0;j<=9;j++){float a=.28f-j*(MathF.PI+.70f)/9;line.Add(rail+new Vector3(s*.53f*MathF.Cos(a),.53f*MathF.Sin(a),0));}
        for(int j=1;j<line.Count;j++)m.Strap(line[j-1],line[j],.92f,0);
        var at=line[1];var norm=Normal(s*.45f,(z+16.9f)/34.25f);m.Tube(at-.05f*norm,at+.18f*norm,.16f,7,10);
        // Low, tarnished keeper around the tab, with a tongue (the opening stays visibly leather).
        var ctr=line[5];var axis=Vector3.Normalize(line[6]-line[4]);var across=Vector3.Normalize(Vector3.Cross(axis,norm));var h=.15f*norm;
        Vector3 A(float along,float wide)=>ctr+h+along*axis+wide*across;
        m.Tube(A(-.36f,-.55f),A(-.36f,.55f),.089f,7,7);m.Tube(A(.36f,-.55f),A(.36f,.55f),.089f,7,7);
        m.Tube(A(-.36f,-.55f),A(.36f,-.55f),.089f,7,7);m.Tube(A(-.36f,.55f),A(.36f,.55f),.089f,7,7);m.Tube(A(-.36f,0),A(.29f,0),.067f,7,6);
    }
}
