using UnityEngine;
using static UnityEngine.Mathf;
namespace TheMountaineer;

internal sealed class EndingGlass
{
    private readonly Texture2D pane;
    private readonly Color32[] steel, pixels = new Color32[176*96];
    private readonly float[] falloff = new float[3201];
    private Vector2 last = Vector2.positiveInfinity;
    private bool lit;
    private readonly System.Collections.Generic.List<(int x,int width)> fixtures;
    internal EndingGlass(Texture2D pane, Texture2D source,System.Collections.Generic.List<(int x,int width)> lamps)
    {
        this.pane=pane;
        fixtures=lamps;
        steel=source.GetPixels32();
        for(int i=0;i<falloff.Length;i++) falloff[i]=Exp(-i/200f);
        for(int i=0;i<48;i++)
        {
            rimLight[i]=E((i+.5f)*.85f);
            transmission[i]=.68f+.32f*SmoothStep(0,1,(i+.5f)*.1f);
        }
    }
    private float E(float v) => falloff[v>=16 ? 3200 : (int)(v*200+.5f)];
    private struct Column
    {
        internal int mirror;
        internal float rear, floor, chair, head, torso, baseBody, trim, desk;
    }
    private readonly Column[] columns=new Column[176];
    private readonly float[] rimLight=new float[48], transmission=new float[48];
    private static float Sq(float x)=>x*x;
    private static float Box(float d,float r,float b)=>1-SmoothStep(0,1,(Abs(d)-r+b)/(2*b));
    private static byte Gamma(float v)=>v>=1 ? (byte)255 : (byte)(System.Math.Sqrt(v)*255+.5f);
    internal static int Lamp(int x,int y,int width) => x==0 || x==width-1 || y==0 || y==4
        ? 0x172b39 : x==1 || x==width-2 || y==3 ? 0x75b8c5 : 0xe6ffff;
    private Color32 Reflection(int x,int y)
    {
        var c=steel[(7-(y&7))*8+(x&7)];
        float halo=0;
        for(int i=0;i<fixtures.Count;i++)
        {
            var (left,width)=fixtures[i];
            int u=x-left,v=y-14;
            if((uint)u<width && (uint)v<5)
            {
                int rgb=Lamp(u,v,width);
                c=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
            }
            float dx=u-width*.5f;
            halo+=50*E(Sq(dx/33.6f)+Sq((v-2)/5f))+40*E(Sq(dx/43.2f)+Sq((v-12)/33f));
        }
        return new Color32((byte)Min(255,c.r+.63f*halo),(byte)Min(255,c.g+.93f*halo),(byte)Min(255,c.b+1.04f*halo),255);
    }
    internal void Render(Vector2 eye,bool on)
    {
        if(lit==on && (last-eye).sqrMagnitude<.0025f)return;
        last=eye;lit=on;
        float motion=eye.x/122;
        for(int i=0;i<columns.Length;i++)
        {
            ref var col=ref columns[i];
            float x=i+.5f;
            col.mirror=FloorToInt(656+(88-x)*1.45f+motion*26);
            if(!on)continue;
            col.rear=Sq((x-eye.x*.17f-88)/91);
            col.floor=.49f+.14f*E(col.rear);
            col.chair=Box(x-88-eye.x*.099f,10,4.8125f);
            float h=Sq(x-88-eye.x*.085f);
            col.head=h/14.526f;col.torso=h/40.916f;col.baseBody=h/28.926f;
            float dx=x-88-eye.x*.047f;
            col.trim=.54f*Box(dx,176f/6,3.8125f);
            col.desk=Box(dx,176f/6,2.8125f);
        }
        for(int j=0;j<96;j++)
        {
            float y=j+.5f, rear=y-eye.y*.17f, desk=y-80-eye.y*.047f, head=y-56-eye.y*.085f;
            float chairY=Box(y-68-eye.y*.099f,7.5f,4.8125f);
            float top=.105f+.14f*E(Abs(desk+7.8f)*.95f);
            float wall=.36f+.13f*E(Abs(rear-17)*.08f);
            float floor=SmoothStep(0,1,(rear-72)/7);
            float band=.058f*E(Abs(y-92)*.72f)-.105f*E(Abs(rear-76)*.68f);
            float rearY=Sq((rear-46)/74), headY=Sq(head)/19.356f;
            float torsoY=Sq(head-9.6f)/19.356f, baseY=Sq(head-16)/31.956f;
            float trimY=Box(desk-9,1.25f,3.8125f), deskY=Box(desk,9,2.8125f);
            int rowEdge=Min(j,95-j);
            for(int i=0;i<176;i++)
            {
                ref var col=ref columns[i];
                int edge=i<rowEdge?i:175-i<rowEdge?175-i:rowEdge;
                float light=0;
                if(on)
                {
                    light=Lerp(wall+.78f*E(col.rear+rearY),col.floor,floor)+band;
                    light=Lerp(light,.32f,chairY*col.chair);
                    float person=.92f*E(.5f*(col.head+headY))+.72f*E(.5f*(col.torso+torsoY))+.77f*E(.5f*(col.baseBody+baseY));
                    light=Lerp(light,.09f,person);
                    light*=1-col.trim*trimY;
                    light=.36f*Lerp(light,top,col.desk*deskY);
                }
                var m=Reflection(col.mirror,j+6);
                float s=i+.5f+.34f*y-motion*48;
                float g=.015f*E(Abs(s-37)*.08f)+.009f*E(Abs(s-45)*.6f);
                float k=transmission[edge], rim=rimLight[edge];
                pixels[(95-j)*176+i]=new Color32(
                    Gamma(k*(Sq(m.r/255f)*.1078f+.6f*g+.61f*light)+.002f+.026f*rim),
                    Gamma(k*(Sq(m.g/255f)*.15484f+.9f*g+.87f*light)+.006f+.06f*rim),
                    Gamma(k*(Sq(m.b/255f)*.18228f+g+light)+.012f+.085f*rim),255);
            }
        }
        pane.SetPixels32(pixels); pane.Apply(false);
    }
}
