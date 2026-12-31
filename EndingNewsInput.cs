using System;
using UnityEngine;
using static UnityEngine.Mathf;
namespace TheMountaineer;

internal sealed partial class EndingNews
{
    private static readonly int[][] Feeds={Array.Empty<int>(),Array.Empty<int>(),new[]{0,1},new[]{2},new[]{4},Array.Empty<int>(),Array.Empty<int>(),new[]{3}};
    private static readonly float[] Axis={.2f,.294f,.5f,.8f,.15f,.347f,.565f,.813f};
    private int X(int id)=>R(W*Axis[id]);
    private int planet=2,from=2,slot,oldSlot,direction=1;
    private float clock,time,turn=1,slide=1,reader,wheelAt=-1;
    private bool reading,dragging,rail;
    private Action exit=null!;
    private Vector2 mouse,start;
    private int offset;
    private int Selected=>Feeds[planet].Length==0?-1:Feeds[planet][slot];
    private bool Hit(int x,int y,int w,int h)=>mouse.x>=x && mouse.x<x+w && mouse.y>=y && mouse.y<y+h;
    private void Select(int id)
    {
        if(id<2 || id>7 || id==planet || turn<1)return;
        from=planet;oldSlot=slot;planet=id;slot=0;slide=1;turn=0;
    }
    private void Choose(int index)
    {
        if(index<0 || index>=Feeds[planet].Length || index==slot || turn<1)return;
        oldSlot=slot;slot=index;slide=0;
    }
    private void Scroll(float y)=>scroll[Selected]=Clamp(R(y),0,maximum[Selected]);
    private bool Animating => direction!=0 || turn<1 || slide<1 || reader!=(reading?1f:0f);
    private const float BrandStart=1.31f;
    private EndingRoom room=null!;
    private static void Play(AudioSource sound)
    {
        if(sound.clip)sound.PlayOneShot(sound.clip);
    }
    private void OpenEntry()
    {
        reading=true;
        Play(room.EnterEntry);
    }
    private void Back()
    {
        if (Animating) return;
        dragging=false;
        if(reading)
        {
            reading=false;
            Play(room.ExitEntry);
        }
        else
        {
            direction=-1;
            Play(room.CloseTerminal);
        }
    }
    private void InputFrame()
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,Input.mousePosition,null,out var p);
        var size=((RectTransform)transform).rect.size;
        mouse=new Vector2((.5f+p.x/size.x)*W,(.5f-p.y/size.y)*H);
        bool Key(KeyCode k)=>Input.GetKeyDown(k);
        if(Key(KeyCode.Escape)||Key(KeyCode.Backspace)||Input.GetMouseButtonDown(1)){Back();return;}
        bool enter=Key(KeyCode.Return)||Key(KeyCode.Space);
        if(Input.GetMouseButtonDown(0))
        {
            dragging=true;start=mouse;offset=Selected<0?0:scroll[Selected];
            rail=reading && maximum[Selected]>0 && Hit(W-20,48,20,372);
        }
        bool release=dragging && Input.GetMouseButtonUp(0);
        bool moved=dragging && (mouse-start).sqrMagnitude>25;
        bool click=release && !moved;
        if(release)dragging=false;
        if(click && !Hit(0,0,W,H)){Back();return;}
        float wheel=Input.mouseScrollDelta.y;
        if(reading)
        {
            if(click && Hit(6,3,90,42)){Back();return;}
            if((dragging||release) && rail)Scroll((mouse.y-48-Thumb*.5f)/(372-Thumb)*maximum[Selected]);
            else if(moved)Scroll(offset+start.y-mouse.y);
            else if(Key(KeyCode.Home))Scroll(0);
            else if(Key(KeyCode.End))Scroll(maximum[Selected]);
            else Scroll(scroll[Selected]-wheel*54+(Key(KeyCode.UpArrow)?-30:Key(KeyCode.DownArrow)?30:Key(KeyCode.PageUp)?-330:Key(KeyCode.PageDown)||enter?330:0));
            return;
        }
        if(reader>0 || turn<1)return;
        if(click && Hit(5,5,43,42)){Back();return;}
        if(release && Abs(mouse.x-start.x)>35)
        {
            int d=start.x>mouse.x?1:-1;
            if(start.y>300)Choose(slot+d);else if((planet<4)==(d>0))Select(d>0?4:3);
            return;
        }
        if(wheel!=0 && time-wheelAt>.26f){Choose(slot+(wheel<0?1:-1));wheelAt=time;return;}
        if(Key(KeyCode.LeftArrow))Select(planet-1);
        else if(Key(KeyCode.RightArrow))Select(planet+1);
        else if(Key(KeyCode.UpArrow))Choose(slot-1);
        else if(Key(KeyCode.DownArrow))Choose(slot+1);
        else if(enter && Selected>=0)OpenEntry();
        else if(click)
        {
            bool outer=planet>=4;
            if(Hit(outer?1:W-38,186,36,60)){Select(outer?3:4);return;}
            for(int i=outer?4:2;i<(outer?8:4);i++)if(Hit(X(i)-26,183,52,66)){Select(i);return;}
            if(slide<1)return;
            for(int i=0;i<Feeds[planet].Length;i++)
            {
                var box=Box(i-slot);
                if(!Hit(box.x,box.y,box.w,H-box.y))continue;
                if(i==slot)OpenEntry();else Choose(i);
                return;
            }
        }
    }
    private int openedFrame;
    private (int id,int scroll,bool back,bool rail)? lastPage;
    internal void Tick()
    {
        if(layoutSize.x!=Screen.width || layoutSize.y!=Screen.height)
        {
            Layout();
            lastPage=null;
        }
        if(Animating)dragging=false;
        else if(Time.frameCount!=openedFrame)InputFrame();
        float dt=Time.unscaledDeltaTime;
        float previousClock=clock, previousTurn=turn;
        time+=dt;clock=Clamp(clock+direction*dt,0,4.11f);
        if(previousClock<=BrandStart && clock>BrandStart)Play(room.LaunchSound);
        if(direction<0 && clock<=3.91f && clock>1.91f)clock-=2f;
        if(clock<=0 && direction<0){exit();return;}
        if(clock>=4.11f)direction=0;
        turn=Clamp01(turn+dt/((from<4)==(planet<4)?.26f:.46f));
        if(previousTurn<1 && turn==1 && Selected>=0)Play(room.SelectPlanet);
        slide=Clamp01(slide+dt*4);reader=Clamp01(reader+(reading?4:-4)*dt);
        if(reader==1 && !Animating)
        {
            var page=(Selected,scroll[Selected],Hit(6,3,90,42),Hit(W-20,48,20,372));
            if(lastPage==page)return;
            lastPage=page;
        }
        else lastPage=null;
        Paint();
    }
}
