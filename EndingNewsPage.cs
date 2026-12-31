using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static UnityEngine.Mathf;
namespace TheMountaineer;

internal sealed partial class EndingNews
{
    private readonly string[][] articles=StoryText.News.Select(s=>s.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)).ToArray();
    private readonly List<Action<int>>[] rows=new List<Action<int>>[5];
    private readonly int[] scroll=new int[5], maximum=new int[5];
    private string Council=>articles[0][articles[0].Length-2];
    private string Title(int id)=>articles[id][0].Trim('[',']');
    private void Rule(int x,int y,int w){Fill(x,y,w,2,Red);Fill(x,y+4,w,1,Red);}
    private void Typeset(int id)
    {
        var page=rows[id]=new List<Action<int>>();
        int y=9,pad=Max(21,R(W*.066f)),w=W-pad*2;
        void Put(string s,int size=16,int ink=White,float align=0,int gap=9,int indent=0,int track=0)
        {
            foreach(var row in Wrap(s,w,size,indent))
            {
                int x=align==1?W-pad:align==.5f?W/2:pad+indent, baseline=y;
                page.Add(d=>Text(row,x,d+baseline,size,ink,align,track));
                y+=size+gap;indent=0;
            }
        }
        var lines=articles[id];string title=Title(id);
        if(id==0)
        {
            int size=W<430?18:24;
            Put(Council,size,Red,.5f,14,0,Min(3,(w-Measure(Council,size))/Max(1,Council.Length-1)));
            int rule=y;page.Add(d=>Rule(pad,rule+d,w));y+=23;
            Put(title.Replace(S("urgent"),""),size,White,.5f,11);
            Put(S("urgent"),16,Red,.5f,20,0,3);
            int split=lines[1].IndexOf('《');
            if(split>0 && Measure(lines[1],16)>w)
            {
                Put(lines[1].Substring(0,split),16,White,.5f,8);
                Put(lines[1].Substring(split),16,White,.5f,8);
            }
            else Put(lines[1],16,White,.5f,8);
            y+=14;
        }
        else
        {
            int split=title.IndexOfAny(new[]{'，','；'})+1;
            if(split>0 && Measure(title,24)>w && Measure(title.Substring(0,split),24)<=w)
            {
                Put(title.Substring(0,split),24,White,0,11);title=title.Substring(split);
            }
            Put(title,24,White,0,11);y+=3;
            Put(lines[1],16,Gray,0,15);
            int rule=y;page.Add(d=>Fill(pad,d+rule,w,1,0x2e4972));y+=20;
        }
        int end=lines.Length-(id==0?2:0);
        for(int i=2;i<end;i++)
        {
            bool last=id==0 && i==end-1;
            if(last)y+=16;
            Put(lines[i],16,last?0xffffff:0xc6d8ef,0,10,id==0?32:0);
            y+=id==0?13:9;
        }
        if(id==0){y+=12;Put(Council,16,White,1);Put(lines.Last(),16,White,1);}
        maximum[id]=Max(0,y+18-372);scroll[id]=Min(maximum[id],scroll[id]);
    }
    private int Thumb=>Max(20,372*372/(maximum[Selected]+372));
    private void Page()
    {
        int id=Selected;
        float t=Ease(reader);
        var box=Box(0);
        int x=R(box.x*(1-t)),y=R(box.y*(1-t)),w=R(Lerp(box.w,W,t));
        Clip(x,y,w,H-y);
        Fill(x,y,w,H-y,id==0?Red:Blue);Fill(x+1,y+1,w-2,H-y-2,Night);
        alpha=Ease((t-.2f)/.8f);
        int ink=Hit(6,3,90,42)?White:Ice;
        Arrow(21,22,-1,0,ink);Text(S("back"),37,15,16,ink);Text(S("planet"+planet),W-20,15,16,Gray,1);
        top=Max(top,48);bottom=420;
        foreach(var row in rows[id])row(48-scroll[id]);
        if(maximum[id]>0)
        {
            Fill(W-11,48,2,372,0x16243a);
            Fill(W-12,48+(372-Thumb)*scroll[id]/maximum[id],4,Thumb,Hit(W-20,48,20,372)?Ice:Blue);
        }
        alpha=1;Clip(0,0,W,H);
    }
    private (int x,int y,int w) Box(float r)
    {
        float width=Clamp(W*.56f,258,296),focus=1-Abs(r),w=width*Lerp(.78f,1,focus);
        return (R(W*.5f+r*(width*.89f+Max(14,W*.055f))-w/2),R(365-54*focus),R(w));
    }
    private void Card(int id,float r,float opacity)
    {
        var (x,y,w)=Box(r);
        bool hot=turn==1 && slide==1 && Hit(x,y,w,H-y);
        y+=R((1-opacity)*70)-(hot?5:0);
        alpha=opacity*Lerp(1,hot?.92f:.64f,Abs(r));
        Clip(x,y,w,192);
        Fill(x,y,w,192,id==0?Red:hot?Ice:Blue);Fill(x+2,y+2,w-4,188,id==0?0x150c14:0x071326);
        if(id==0)
        {
            Text(Council,x+w/2,y+14,w<250?12:16,Red,.5f);Rule(x+16,y+40,w-32);
            Text(S("decree"),x+w/2,y+56,24,White,.5f,1);Text(S("urgent"),x+w/2,y+92,16,Red,.5f,2);
        }
        else
        {
            Text(articles[id][1],x+15,y+13,16,Ice);Fill(x+15,y+37,w-30,1,0x284978);
            int dy=49;
            foreach(string line in Wrap(Title(id),w-32,16)){Text(line,x+15,y+dy);dy+=21;}
            if(dy+10<119)Text(Wrap(articles[id][2],w-50,16).First()+"…",x+15,y+dy+10,16,Gray);
        }
        alpha=1;Clip(0,0,W,H);
    }
}
