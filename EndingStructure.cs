using UnityEngine;
using UnityEngine.Tilemaps;
using System.Collections.Generic;
using static UnityEngine.Mathf;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    private Texture2D AssembleFacility()
    {
        Sprite MaterialTile(string id)
        {
            var t=Art(id);
            return Slice(t,new Rect(0,0,t.width,t.height));
        }
        var steel=MaterialTile("steelplate");
        var alloy=MaterialTile("heatresistantalloy");
        var world=WorldGeneration.world;
        var tiles=(TileBase[])world.tiles.Clone();
        void Reskin(int id,Sprite sprite)
        {
            var tile=Instantiate((Tile)world.tiles[id]);
            tile.sprite=sprite;
            assets.Add(tile);
            tiles[id]=tile;
        }
        Reskin(6,steel);Reskin(10,alloy);
        if (TogetherBridge.IsRunning) world.tiles = tiles;

        var repeat=new Texture2D(8,8,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
        assets.Add(repeat);
        for(int y=0;y<8;y++) for(int x=0;x<8;x++)
        {
            Color c=Color.black;
            for(int j=-8;j<=8;j+=8)for(int i=-8;i<=8;i+=8)
            {
                int u=x+1-i,v=y+1+j;
                if((uint)u>=10 || (uint)v>=10)continue;
                Color a=steel.texture.GetPixel(u,v);
                c=Color.Lerp(c,a,a.a);
            }
            repeat.SetPixel(x,y,new Color(c.r*.5f,c.g*.5f,c.b*.5f,1));
        }
        repeat.Apply();
        var wall=Slice(repeat,new Rect(0,0,8,8));
        var backing=new GameObject("Rear steel",typeof(Tilemap),typeof(TilemapRenderer));
        backing.transform.SetParent(world.GetClosestChunk(world.WorldToBlockPos(At(80,220))).transform.parent,false);
        backing.transform.position=At(0,240);
        backing.GetComponent<TilemapRenderer>().sortingOrder=-360;
        var background=backing.GetComponent<Tilemap>();
        var panel=ScriptableObject.CreateInstance<Tile>();
        panel.sprite=wall; panel.colliderType=Tile.ColliderType.None;assets.Add(panel);
        BuildShell(world, tiles, background, panel);
        Sprite Element(int w,int h,System.Func<int,int,Color32> sample)
        {
            var t=new Texture2D(w,h,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            assets.Add(t);
            var p=new Color32[w*h];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)p[(h-1-y)*w+x]=sample(x,y);
            t.SetPixels32(p);t.Apply();return Slice(t,new Rect(0,0,w,h));
        }
        Color32 Ink(int rgb)=>new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        var litMaterial=world.defaultMat;
        backing.GetComponent<TilemapRenderer>().sharedMaterial=litMaterial;
        void Lights(int start,int end,int step,int y,int width)
        {
            var fixture=Element(width,5,(i,j)=>Ink(EndingGlass.Lamp(i,j,width)));
            for(int x=start;x<end;x+=step)
            {
                Draw(fixture,x+width*.5f,y+2.5f,-351);
                if(y==56)reflectedFixtures.Add((x,width));
                float radius=y==56?104:y==160?60:36;
                var lamp=RoomLight(x+width*.5f,y+5,radius,.38f);
                lamp.transform.rotation=Quaternion.Euler(0,0,180);
                lamp.pointLightOuterAngle=180;
                lamp.pointLightInnerAngle=110;
            }
        }
        Lights(48,225,120,160,56); Lights(280,448,64,192,30);
        Lights(533,780,177,56,69); Lights(880,EndX,64,184,30);
        var lintel=Element(16,8,(x,y)=>Ink(y==7?0x101e28:y==0 && x>0 && x<15?0x93aebb:y>=2 && y<6 && x>=2 && x<14?0x152a34:0x344e5d));
        Draw(lintel,264,188,1001);Draw(lintel,856,180,1001);
        var frame=Element(196,116,(x,y)=>{
            int d=Min(Min(x,195-x),Min(y,115-y));
            if(d>=10)return default;
            if((x==4 || x==191) && y>=14 && (y-14)%20<2)return Ink(0x192e3f);
            if(y==3 && x>=22 && (x-22)%32<5)return Ink(0x304958);
            return Ink(d==0?0x162936:d<3?0x7192a1:d==3?0xbccdd4:d<6?0x73909f:d==6?0x314e5e:d<9?0x10202c:0x81b0bd);
        });
        Draw(frame,656,176,-349).sharedMaterial=litMaterial;
        foreach(int x in new[]{566,610,656,702,746})
            foreach(int y in new[]{130,176,220})
                windowLights.Add(RoomLight(x,y,42,.4f));
        return repeat;
    }

    private void BuildShell(WorldGeneration world, TileBase[] tiles, Tilemap? background = null, Tile? panel = null)
    {
        var chunks=new HashSet<Tilemap>();
        void Block(int x,int y,ushort id)
        {
            var pos=world.WorldToBlockPos(At(x+4,y+4));
            world.SetBlockNoUpdate(pos,id);
            var map=world.GetClosestChunk(pos);
            if(chunks.Add(map))
            {
                map.GetComponent<ChunkScript>().enabled=false;
            }
            int size=WorldGeneration.CHUNKSIZE, half=world.HALFCHUNKSIZE;
            map.SetTile(new Vector3Int(pos.x%size-half,pos.y%size-half,0),tiles[id]);
        }
        void Bay(int x,int end,int top)
        {
            for(int i=x;i<end;i+=8)
            {
                Block(i,top-16,6);Block(i,top-8,10);
                Block(i,240,10);Block(i,248,6);
                if (background) for(int j=top;j<240;j+=8) background!.SetTile(new Vector3Int(i/8,(232-j)/8,0),panel);
            }
        }
        Bay(32,256,160); Bay(256,464,192); Bay(464,848,56); Bay(848,EndX,184);
        void Divider(int x,int top,int end)
        {
            for(int y=top;y<end;y+=8){Block(x,y,6);Block(x+8,y,10);}
        }
        Divider(EndX,168,256);
        Divider(16,144,256); Divider(256,144,192); Divider(448,40,192); Divider(848,40,184);
        string[] bed={"A.......","AARRRRRR","SSSSSSSS",".P....P."};
        for(int row=0;row<bed.Length;row++)for(int i=0;i<8;i++)
        {
            char part=bed[row][i];
            if(part!='.')Block(48+8*i,208+8*row,(ushort)(part=='A'?10:part=='S'?6:part=='R'?8:9));
        }
        foreach(var chunk in chunks)chunk.GetComponent<TilemapCollider2D>().ProcessTilemapChanges();
    }
}
