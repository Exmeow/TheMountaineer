using UnityEngine;
using static UnityEngine.Mathf;
namespace TheMountaineer;

internal sealed partial class EndingNews
{
    private void Logo()
    {
        float p=Ease((clock-BrandStart)/.6f),x=W/2,y=220-35*p;
        Line(x-96,y,x-96+192*Ease(clock/1.04f),y,Blue,3);
        float u=1-Clamp01((clock-.52f)/.59f);u=1-u*u;
        for(int i=0;i<=CeilToInt(80*u) && u>0;i++)
        {
            float q=Min(u,i/80f),a=3*q*(1-q)*(1-q),b=3*q*q*(1-q),c=q*q*q;
            for(int sign=-1;sign<=1;sign+=2)
            {
                Fill(R(x-15*a-26*b-61*c),R(y+sign*(24*a+33*b+30*c)),3,3,Blue);
                Fill(R(x+25*a+58*b+58*c),R(y-sign*(40*a+32*b)),3,3,Blue);
            }
        }
        alpha=p;Text(S("brand"),W/2,241,32,Blue,.5f,R(Lerp(31,7,p)));alpha=1;
    }
    private void Strip(bool outer,int dx)
    {
        Clip(dx,0,W,H);
        if(!outer)
        {
            int x=dx+R(Min(W*.143f,78)-145);
            int n=R(Sqrt(sun.Length));
            int start=Max(left,x-n/2),count=Min(right,x+n/2)-start;
            if(count>0)for(int y=0;y<n;y++)
                System.Array.Copy(sun,(n-1-y)*n+start-x+n/2,pixels,(H-1-216+n/2-y)*W+start,count);
            for(int i=0;i<11;i++)
            {
                float phase=time*.48f+i*1.9f,h=.5f+.5f*Sin(phase);
                for(int j=0;j<=16;j++)
                {
                    float a=(i-5)*.185f+.055f*(j/8f-1)+.008f*Cos(phase),r=145+Sin(PI*j/16)*(2+8*h*h);
                    Fill(R(x+Cos(a)*r),R(216+Sin(a)*r),1,1,0xffb62c);
                }
            }
        }
        for(int i=outer?4:0;i<(outer?8:4);i++)
        {
            int x=X(i)+dx;
            bool live=Feeds[i].Length>0,hot=i>=2 && turn==1 && Hit(x-26,183,52,66);
            int r=i==planet || hot?6:i<2?3:4;
            for(int j=-r;j<=r;j++){int a=FloorToInt(Sqrt(r*r-j*j));Fill(x-a,216+j,2*a+1,1,live?Blue:0x444c5a);}
            if(hot && i!=planet)Text(S("planet"+i),x,167,16,live?Ice:Gray,.5f);
        }
        Clip(0,0,W,H);
    }
    private void Map()
    {
        Fill(0,0,W,H,Night);
        bool outer=planet>=4;
        if(outer!=(from>=4) && turn<1)
        {
            int d=outer?W:-W;
            Strip(!outer,-R(d*Ease(turn)));Strip(outer,d-R(d*Ease(turn)));
        }
        else
        {
            Strip(outer,0);
            int toggle=outer?19:W-20;
            Arrow(toggle,216,outer?-1:1,0,Hit(toggle-18,186,36,60)?Ice:Blue);
        }
        int x=R(Lerp(X(from),X(planet),Ease(turn))),id=turn<.5f?from:planet;
        bool live=Feeds[id].Length>0;
        int ink=live?Blue:0x657084;
        for(int side=-1;side<=1;side+=2)
        {
            float Y(int i)=>216+side*(38-11*i*i/1024f);
            for(int i=-32;i<32;i++)Line(x+i,Y(i),x+i+1,Y(i+1),ink);
            Arrow(x,216+side*51,0,-side,ink);
        }
        alpha=Ease(Abs(turn*2-1));Text(S("planet"+id),x,130,20,live?Ice:Gray,.5f,2);alpha=1;
        int close=Hit(5,5,43,42)?Ice:Gray;
        Line(19,18,32,31,close);Line(19,31,32,18,close);
        Text(S("messages"),W-24,21,32,Ice,1,7);Text(S("system"),W-24,65,16,Blue,1);
        bool old=turn<.44f;
        var feed=Feeds[old?from:planet];
        float pos=old?oldSlot:Lerp(oldSlot,slot,Ease(slide)),fade=old?1-Ease(turn/.44f):Ease((turn-.44f)/.56f);
        for(int i=0;i<feed.Length;i++)Card(feed[i],i-pos,fade);
    }
    private void Paint()
    {
        Clip(0,0,W,H);
        usedLabels=0;
        float t=Ease((clock-3.91f)/.2f);
        if(t<1)
        {
            Fill(0,0,W,H,0x01040a);
            textFade=(1-t)*(1-t);
            textScale=1-.13f*t;
            textShift=-t*H*.09f*textScale;
            Logo();
            if(t>0)
            {
                splash ??= new Color32[pixels.Length];
                System.Array.Copy(pixels,splash,pixels.Length);
            }
        }
        if(t>0)
        {
            textShift=0;
            textScale=.84f+.16f*t;
            textFade=t*(1-reader);
            if(reader<1)Map();
            textFade=t;
            if(reader>0)Page();
            if(t<1)
            {
                var dark=new Color32(1,4,10,255);
                mapCopy ??= new Color32[pixels.Length];
                System.Array.Copy(pixels,mapCopy,pixels.Length);
                float a=1-.13f*t,b=.84f+.16f*t;
                for(int x=0;x<W;x++)
                {
                    logoX[x]=R((x-W/2)/a)+W/2;
                    mapX[x]=R((x-W/2)/b)+W/2;
                }
                for(int y=0;y<H;y++)
                {
                    int v=R((y-H/2+t*H*.09f)/a)+H/2;
                    int w=R((y-H/2)/b)+H/2;
                    for(int x=0;x<W;x++)
                    {
                        var logo=(uint)v<H && (uint)logoX[x]<W?splash![v*W+logoX[x]]:dark;
                        var map=(uint)w<H && (uint)mapX[x]<W?mapCopy[w*W+mapX[x]]:dark;
                        pixels[y*W+x]=Color32.Lerp(Color32.Lerp(dark,logo,1-t),map,t);
                    }
                }
            }
        }
        Fill(0,0,W,1,0x203653);Fill(0,H-1,W,1,0x203653);Fill(0,0,1,H,0x203653);Fill(W-1,0,1,H,0x203653);
        for(int i=usedLabels;i<labels.Count;i++)
            if(labels[i].mask.gameObject.activeSelf)labels[i].mask.gameObject.SetActive(false);
        surface.SetPixels32(pixels);surface.Apply(false);
    }
}
