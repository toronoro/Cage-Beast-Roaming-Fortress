using System;
using System.Numerics;
using Meitou.Data.Ogre;
namespace CageBeastMobile;
internal static class CaravanDesign
{
    static Vector3 V(float x,float y,float z)=>new(x,y,z);
    internal static float Crown(float x,float z){float v=Math.Clamp((z+13f)/29f,0,1);float top=40.8f+7.25f*v+.36f*MathF.Sin(v*MathF.PI);float side=MathF.Abs(x);return top-.063f*side*side-.015f*MathF.Max(0,side-5)*MathF.Max(0,side-5)*(1.25f-.6f*v);}
    internal static RigMesh Make(OgreMesh cage,OgreMesh garru,OgreMesh ruck)
    {
        var m=new RigMesh();m.Part("blanket");Pad(m);m.Part("tree");Frame(m);
        SaddleBridge.Fit(m);
        for(int slot=0;slot<6;slot++)CageMount.Hang(m,cage,slot);
        for(int sign=-1;sign<=1;sign+=2){
            LoadBed.Pack(m,garru,sign);PannierFrame.Frame(m,sign);PannierFrame.Bag(m,ruck,sign);
        }
        return m;
    }
    static void Pad(RigMesh m)
    {
        Vector3 P(int i,int j,float delta){float z=-12.5f+j*28.0f/12,width=8.5f+2.8f*(j/12f),x=(-1+i/7f)*width;z+=.45f*MathF.Cos(x*.33f)*MathF.Pow((j-6)/6f,4);float t=MathF.Abs(x)/width;return V(x,Crown(x,z)+.16f*MathF.Cos(z*1.13f+x*.18f)*t*t+delta,z);}
        for(int j=0;j<12;j++)for(int i=0;i<14;i++){float u=i/14f,v=j/12f;var a=P(i,j,0);var b=P(i,j+1,0);var c=P(i+1,j+1,0);var d=P(i+1,j,0);
            m.Quad(1,a,b,c,d,v,u,(j+1)/12f,(i+1)/14f);if(i==0||i==13){int h=i==0?0:14;var l=P(h,j,-.55f);var k=P(h,j+1,-.55f);m.Strap(l,k,.65f,5,Vector3.UnitY);}if(j==0||j==11){int h=j==0?0:12;m.Tube(P(i,h,-.05f),P(i+1,h,-.05f),.30f,0,7);}}
    }
    static void Frame(RigMesh m)
    {
        foreach(int s in new[]{-1,1}){var back=V(s*8.9f,Crown(8.9f,-13.4f)+1.2f,-14);var fore=V(s*8.3f,Crown(8.3f,16.9f)+1.6f,17.1f);m.Tube(back,fore,.56f,2,9,.49f);
            foreach(float z in new[]{-10f,-4f,4.8f,13.6f}){float y=Crown(8.6f,z)+1.2f;for(int k=0;k<4;k++){float zz=z-.41f+.24f*k;m.Tube(V(s*8.6f,y,zz-.11f),V(s*8.6f,y+.05f,zz+.11f),.64f,4,11);}}
        }
        // Transverse bows share joints with BOTH load beds. They pass underneath the hide, never over the empty saddle.
        foreach(float z in new[]{PannierFrame.Rear+.18f,PannierFrame.End-.18f,13.2f}){
            var crown=V(0,Crown(0,z)+.44f,z);foreach(int s in new[]{-1,1}){
                var rail=Vector3.Lerp(V(s*8.9f,Crown(8.9f,-13.4f)+1.2f,-14),V(s*8.3f,Crown(8.3f,16.9f)+1.6f,17.1f),(z+14f)/31.1f);
                var shoulder=V(s*4.5f,Crown(4.5f,z)+.42f,z);m.Tube(rail,shoulder,.48f,2,9);m.Tube(shoulder,crown,.48f,2,9);
            }} 
        // Broad leather belly straps follow the chest rather than straight lines through it.
        foreach(float z in new[]{-7.7f,10.6f})foreach(int s in new[]{-1,1}){Vector3[] v=[V(s*8, Crown(8,z)+.3f,z),V(s*13.8f,38.3f+.14f*z,z),V(s*15.8f,32+.10f*z,z),V(s*14.5f,25.5f+.08f*z,z),V(s*9.8f,21.6f+.05f*z,z),V(0,20.9f+.06f*z,z)];for(int k=1;k<v.Length;k++)m.Strap(v[k-1],v[k],1.7f,0);}
    }

}
