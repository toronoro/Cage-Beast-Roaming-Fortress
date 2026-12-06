using System;
using System.IO;
using System.Numerics;
using Meitou.Data.Textures;
namespace CageBeastMobile;
internal static class RigSurface
{
    // Four pages: Garru cargo, prison cage, travel pack, original saddle-maker's materials.
    internal const int Side=2048, Tile=Side/2;
    static float Border(float t,int n)=>(2+Math.Clamp(t,0,1)*(n-5))/n;
    internal static Vector2 Page(int page,float u,float v)=>new(((page%2)+Border(u,Tile))*.5f,((page/2)+Border(v,Tile))*.5f);
    internal static Vector2 Swatch(int sw,float u,float v)=>Page(3,((sw%4)+Border(u,Tile/4))*.25f,((sw/4)+Border(v,Tile/2))*.5f);
    static int Noise(int x,int y){uint a=unchecked((uint)(x*73244475)^(uint)y*277803737u);a=(a^(a>>16))*2246822519u;return (int)((a^(a>>13))&255)-128;}
    static double Weather(float x,float y,int cell){float a=x/cell,b=y/cell;int i=(int)MathF.Floor(a),j=(int)MathF.Floor(b);a-=i;b-=j;a=a*a*(3-2*a);b=b*b*(3-2*b);return (1-b)*((1-a)*Noise(i,j)+a*Noise(i+1,j))+b*((1-a)*Noise(i,j+1)+a*Noise(i+1,j+1));}
    static byte B(double d)=>(byte)Math.Clamp((int)Math.Round(d),0,255);
    static readonly (int R,int G,int B)[] Earth=[(81,48,29),(111,91,63),(91,68,46),(91,70,46),(151,120,77),(96,73,54),(123,79,49),(101,87,74)];
    static void Patina(byte[] dst,int i,int x,int y,bool normal){int sw=x/(Tile/4)+4*(y/(Tile/2)),u=x%(Tile/4),v=y%(Tile/2);var c=Earth[sw];int grain=Noise(u,v);double g=0;
        switch(sw){case 0:case 5:g=grain*.09+Noise(u/3,v/3)*.055+Math.Cos(v*.046+Math.Sin(u*.08))*4;g+=u<7||u>248?12:0;if((u==11||u==244)&&v%21<11)g+=44;break;
        case 6:{
            // Oiled hide: fine pores, slow mottling, a burnished binding and recessed, broken waxed stitch runs.
            double ex=Math.Min(u,255-u),ey=Math.Min(v,511-v),ed=Math.Min(ex,ey),run=ex<ey?v:u;
            g=grain*.085+Weather(u,v,51)*.15+Weather(u+19,v+43,109)*.22+Weather(u,v,9)*.07;
            g+=3.7*Math.Sin(u*.067+Math.Sin(v*.025)*2.1)+2.5*Math.Sin(v*.135+u*.035);
            g+=12*Math.Exp(-Math.Pow((ed-8)/5.5,2))-25*Math.Exp(-ed/3.1);
            g-=10*Math.Exp(-Math.Pow((ed-13)/1.9,2));if(ed>=12&&ed<=14&&run%13<7)g+=39;
            double arc=32+14*Math.Pow(Math.Abs(u-127.5)/127.5,1.8),hem=ey-arc;
            g-=20*Math.Exp(-hem*hem/9);g+=6*Math.Exp(-Math.Pow((hem-3)/3,2));
            if(ey<arc-3)g-=6;if(hem>3&&hem<5&&u%15<7)g+=27;
            break;}
        case 1:g=(u%5==0?-13:4)+(v%4==0?-12:3)+grain*.11+Weather(u,v,67)*.23+Weather(u,v,23)*.17+Weather(u,v,142)*.29+Math.Sin(u*.058+Math.Sin(v*.018)*2)*6;g-=28*Math.Exp(-Math.Min(u,255-u)/19.0)+16*Math.Exp(-Math.Min(v,511-v)/35.0);g-=11*Math.Exp(-Math.Pow((u-152-6*Math.Sin(v*.016))*.09,2));break;
        case 2: g=grain*.09+Math.Sin(u*.37+.9*Math.Sin(v*.043)+Math.Sin(v*.013+u*.021))*15+Weather(u,v/4f,27)*.19+Noise(u/3,v/44)*.09;break;
        case 3:case 7:g=grain*.14+Noise(u/4,v/4)*.08+Noise(u/17,v/13)*.075;break;
        case 4:g=Math.Cos((u*.22+v*.26))*15+grain*.08;break;}
        if(normal){dst[i]=B(128+grain*.035);dst[i+1]=B(128+g*.18);dst[i+2]=255;}else{dst[i]=B(c.R+g);dst[i+1]=B(c.G+g*.86);dst[i+2]=B(c.B+g*.72);}dst[i+3]=normal?(byte)255:(byte)(sw is 3 or 7?69:sw==6?45:sw is 0 or 5?39:19);
    }
    internal static void Bake(string dest,string[] paths,bool normal){var dst=new byte[Side*Side*4];for(int t=0;t<3;t++){var im=DdsDecoder.Decode(DdsReader.ReadFile(paths[t]));int ox=(t%2)*Tile,oy=t/2*Tile;
        for(int y=0;y<Tile;y++){int sy=Math.Clamp((int)((y-2+.5)*im.Height/(Tile-4)),0,im.Height-1);for(int x=0;x<Tile;x++){int sx=Math.Clamp((int)((x-2+.5)*im.Width/(Tile-4)),0,im.Width-1);int d=((oy+y)*Side+ox+x)*4,i=(sy*im.Width+sx)*4;
            if(normal){int nx=im.Pixels[i],ny=im.Pixels[i+1];dst[d]=(byte)nx;dst[d+1]=(byte)ny;dst[d+2]=im.Pixels[i+2];}else if(t==1){double l=.29*im.Pixels[i]+.56*im.Pixels[i+1]+.15*im.Pixels[i+2];dst[d]=B(.52*l+.48*im.Pixels[i]);dst[d+1]=B(.52*l+.48*im.Pixels[i+1]);dst[d+2]=B(.53*l+.47*im.Pixels[i+2]+2);}else{dst[d]=im.Pixels[i];dst[d+1]=im.Pixels[i+1];dst[d+2]=im.Pixels[i+2];}dst[d+3]=normal?(byte)255:(byte)(t==1?38+im.Pixels[i+3]/5:t==2?21+im.Pixels[i+3]/7:10+im.Pixels[i+3]/16);}}}
        for(int y=0;y<Tile;y++)for(int x=0;x<Tile;x++)Patina(dst,((Tile+y)*Side+Tile+x)*4,x,y,normal);Dds(dest,dst);
    }
    static void Dds(string dest,byte[] rgba){using var w=new BinaryWriter(File.Create(dest));w.Write(0x20534444);w.Write(124);w.Write(0x2100f);w.Write(Side);w.Write(Side);w.Write(Side*4);w.Write(0);w.Write(12);for(int i=0;i<11;i++)w.Write(0);w.Write(32);w.Write(0x41);w.Write(0);w.Write(32);w.Write(0xff);w.Write(0xff00);w.Write(0xff0000);w.Write(0xff000000u);w.Write(0x401008);for(int i=0;i<4;i++)w.Write(0);
        for(int d=Side;;d/=2){w.Write(rgba);if(d==1)break;int h=d/2;var mip=new byte[h*h*4];for(int y=0;y<h;y++)for(int x=0;x<h;x++)for(int c=0;c<4;c++){int a=((y*2)*d+x*2)*4+c;mip[(y*h+x)*4+c]=(byte)((rgba[a]+rgba[a+4]+rgba[a+d*4]+rgba[a+d*4+4]+2)/4);}rgba=mip;}}
}
