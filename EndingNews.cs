using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using static UnityEngine.Mathf;
namespace TheMountaineer;

internal sealed partial class EndingNews : MonoBehaviour
{
    private const int Blue=0x487dff, Ice=0x78bcff, White=0xd9e9ff, Gray=0x758ba8, Red=0xef5151, Night=0x030811, H=440;
    private Vector2Int layoutSize;
    private int W, left, top, right, bottom;
    private float alpha=1;
    private Color32[] pixels=null!, sun=null!;
    private Color32[]? splash,mapCopy;
    private int[] logoX=null!,mapX=null!;
    private Texture2D surface=null!;
    private readonly List<(RectTransform mask, TextMeshProUGUI label)> labels = new();
    private int usedLabels;
    private float textScale=1, textFade=1, textShift;
    private RawImage image=null!;
    private static string S(string key)=>StoryText.Get(key);
    private static int R(float x)=>FloorToInt(x+.5f);
    private static float Ease(float x)=>SmoothStep(0,1,x);
    private void Clip(int x,int y,int w,int h)
    {
        left=Max(0,x);top=Max(0,y);right=Min(W,x+w);bottom=Min(H,y+h);
    }
    private void Fill(int x,int y,int w,int h,int rgb)
    {
        var c=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        int x0=Max(left,x),x1=Min(right,x+w),y1=Min(bottom,y+h);
        if(x1<=x0)return;
        for(int j=Max(top,y);j<y1;j++)
        {
            int k=(H-1-j)*W+x0;
            if(alpha>=1)Array.Fill(pixels,c,k,x1-x0);
            else for(int i=x0;i<x1;i++,k++)pixels[k]=Color32.Lerp(pixels[k],c,alpha);
        }
    }
    private void Line(float x,float y,float u,float v,int ink,int size=2)
    {
        int n=Max(1,CeilToInt(Max(Abs(u-x),Abs(v-y))));
        for(int i=0;i<=n;i++)Fill(R(Lerp(x,u,(float)i/n)),R(Lerp(y,v,(float)i/n)),size,size,ink);
    }
    private void Arrow(int x,int y,int dx,int dy,int ink)
    {
        int a=x-4*dx,b=y-4*dy;
        Line(a+5*dy,b-5*dx,a-5*dy,b+5*dx,ink);
        for(int s=-5;s<=5;s+=10)Line(x+5*dx,y+5*dy,a+s*dy,b-s*dx,ink);
    }
    private float fontScale;
    private readonly Dictionary<string,float> advances = new();
    private float Advance(string text)
    {
        if (!advances.TryGetValue(text, out float width))
        {
            var metrics = room.NewsMetrics;
            width = (metrics.GetPreferredValues(text+"日").x - metrics.GetPreferredValues("日").x) / metrics.fontSize;
            advances.Add(text, width);
        }
        return width;
    }
    private int Measure(string text,int size) => CeilToInt(Advance(text)*fontScale*size);
    private static readonly Regex Pieces=new(@"[（《“]?(?:[A-Za-z0-9█]+|.)[，。、；：！？）》”]*");
    private IEnumerable<string> Wrap(string text,int width,int size,int indent=0)
    {
        float used=indent;
        int start=0;
        foreach(Match m in Pieces.Matches(text))
        {
            float w=Advance(m.Value)*fontScale*size;
            if(m.Index>start && used+w>width)
            {
                yield return text.Substring(start,m.Index-start);
                used=0;start=m.Index;
            }
            used+=w;
        }
        if(start<text.Length)yield return text.Substring(start);
    }
    private void Text(string value,int x,int y,int size=16,int ink=White,float align=0,int gap=0)
    {
        if(y>=bottom || y+size<=top || alpha*textFade<=0 || right<=left || bottom<=top)return;
        if(usedLabels==labels.Count)
        {
            var viewport=(RectTransform)new GameObject("News clip",typeof(RectTransform),typeof(RectMask2D)).transform;
            viewport.SetParent(image.transform,false);
            viewport.anchorMin=viewport.anchorMax=viewport.pivot=Vector2.up;
            var text=EndingPrompt.Text(viewport,"",0);
            text.enableWordWrapping=false;
            text.overflowMode=TextOverflowModes.Overflow;
            text.fontStyle=FontStyles.Normal;
            text.margin=Vector4.zero;
            text.rectTransform.anchorMin=text.rectTransform.anchorMax=Vector2.up;
            text.rectTransform.localScale=Vector3.one;
            labels.Add((viewport,text));
        }
        var (mask,label)=labels[usedLabels++];
        if(!mask.gameObject.activeSelf)mask.gameObject.SetActive(true);
        float scale=880f/H*textScale;
        mask.anchoredPosition=new Vector2((left-W*.5f)*scale+W, (H*.5f-top)*scale-H-2*textShift);
        mask.sizeDelta=new Vector2(right-left,bottom-top)*scale;
        var rect=label.rectTransform;
        rect.pivot=new Vector2(align,.5f);
        rect.sizeDelta=new Vector2(W,size*1.5f)*scale;
        rect.anchoredPosition=new Vector2(x-left,top-y-size*.5f)*scale;
        label.alignment=align==0?TextAlignmentOptions.Left:align==1?TextAlignmentOptions.Right:TextAlignmentOptions.Center;
        label.fontSize=size*scale*fontScale;
        label.characterSpacing=gap*100f/(size*fontScale);
        label.color=new Color32((byte)(ink>>16),(byte)(ink>>8),(byte)ink,(byte)R(alpha*textFade*255));
        label.text=value;
    }
    private void OnDestroy(){if(surface)Destroy(surface);}
    private void Layout()
    {
        layoutSize=new Vector2Int(Screen.width,Screen.height);
        splash=mapCopy=null;
        float w=Screen.width*1080f/Screen.height*.51956256f+2;
        W=R(w/880*220)*2;
        logoX=new int[W];mapX=new int[W];
        var frame=(RectTransform)transform;
        frame.sizeDelta=new Vector2(w,880);
        frame.anchoredPosition=new Vector2(1-Screen.width*.844f/Screen.height,.12f);
        if(surface)Destroy(surface);
        surface=new Texture2D(W,H,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
        pixels=new Color32[W*H];
        image.texture=surface;
        for(int i=0;i<5;i++)Typeset(i);
    }
    internal void Open(Action close)
    {
        openedFrame=Time.frameCount;
        exit=close;
        room=EndingRoom.Current!;
        fontScale=1f/Advance("日");
        sun=room.Art("sun").GetPixels32();
        var night=new Color32((byte)(Night>>16),(byte)((Night>>8)&255),(byte)(Night&255),255);
        for(int i=0;i<sun.Length;i++)
        {
            sun[i]=Color32.Lerp(night,sun[i],sun[i].a/255f);
            sun[i].a=255;
        }
        image=new GameObject("News",typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();
        image.transform.SetParent(transform,false);
        image.rectTransform.anchorMin=Vector2.zero;image.rectTransform.anchorMax=Vector2.one;
        image.rectTransform.sizeDelta=Vector2.zero;
        GetComponent<Image>().color=new Color32(32,54,83,255);
        Layout(); Paint();
    }
}
