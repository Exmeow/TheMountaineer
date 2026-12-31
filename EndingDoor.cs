using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    private Transform Door(float x,int height)
    {
        if (TogetherBridge.IsRunning && TeamEnding.Dedicated)
        {
            var gate = new GameObject("Door", typeof(BoxCollider2D));
            gate.transform.SetParent(transform, false);
            gate.transform.position = At(x,240-height/2);
            gate.layer = LayerMask.NameToLayer("Ground");
            gate.GetComponent<BoxCollider2D>().size = new Vector2(2,height/8f);
            return gate.transform;
        }
        var tex = new Texture2D(16,height) { filterMode = FilterMode.Point };
        assets.Add(tex);
        for (int y=0;y<height;y++) for (int i=0;i<16;i++)
        {
            int edge = Mathf.Min(i,15-i);
            float value = edge==0 ? .32f : edge==1 || y==height/2 ? .58f : .95f;
            if (y<2) value *= .52f;
            tex.SetPixel(i,y,new Color(value*.88f,value*.96f,value));
        }
        tex.Apply();
        var door = Draw(Slice(tex,new Rect(0,0,16,height)),x,240-height/2,-342).gameObject;
        door.layer = LayerMask.NameToLayer("Ground");
        door.AddComponent<BoxCollider2D>();
        return door.transform;
    }
    private readonly Dictionary<Transform,SpriteRenderer> lamps=new();
    private readonly HashSet<Transform> opening=new();
    private void Sensor(Transform door, bool unlocked)
    {
        if (door.TryGetComponent<SpriteRenderer>(out _)) UpdateLamp(door, unlocked);
        if (!unlocked || opening.Contains(door)) return;
        if (TogetherBridge.IsRunning ? TeamEnding.DoorOpen(door == first) : NearDoor(door, body))
        {
            opening.Add(door);
            StartCoroutine(Lift(door));
        }
    }

    private void UpdateLamp(Transform door, bool unlocked)
    {
        if (!lamps.TryGetValue(door,out var lamp))
        {
            var tex=new Texture2D(10,2){filterMode=FilterMode.Point};
            assets.Add(tex);
            tex.SetPixels(Enumerable.Repeat(Color.white,20).ToArray()); tex.Apply();
            lamp=Draw(Slice(tex,new Rect(0,0,10,2)),0,0,1002);
            lamp.transform.position=door.position+Vector3.up*(door.GetComponent<BoxCollider2D>().size.y/2+.5f);
            lamps.Add(door,lamp);
        }
        lamp.color=unlocked?new Color(.3f,1,.84f):new Color(1,.61f,.14f);
    }
    internal bool NearDoor(bool entrance, Body visitor) => NearDoor(entrance ? first : second, visitor);

    private static bool NearDoor(Transform door, Body visitor)
    {
        Vector2 centre = door.position + new Vector3(-1.5f,-1,0);
        var bounds = visitor.col.bounds;
        return Mathf.Abs(bounds.center.x-centre.x)<=bounds.extents.x+.5f && Mathf.Abs(bounds.center.y-centre.y)<=bounds.extents.y+.5f;
    }
    private IEnumerator Lift(Transform door)
    {
        if (!TogetherBridge.IsRunning || !TeamEnding.Dedicated)
            global::Sound.Play("shuttleOpen", door.position, false, false, null, 1f, 1f, false, false);
        var renderer=door.GetComponent<SpriteRenderer>();
        var collider=door.GetComponent<BoxCollider2D>();
        int height=Mathf.RoundToInt(collider.size.y*8), last=height;
        Vector3 start=door.position;
        for(float t=0;t<1;t+=Time.deltaTime*2.8f)
        {
            int remaining=height-Mathf.FloorToInt(height*Mathf.SmoothStep(0,1,t));
            if(remaining<=0) break;
            if(remaining!=last)
            {
                last=remaining;
                if (renderer) renderer.sprite=Slice(renderer.sprite.texture,new Rect(0,0,16,remaining));
                collider.size=new Vector2(2,remaining/8f);
                door.position=start+Vector3.up*((height-remaining)/16f);
            }
            yield return null;
        }
        door.gameObject.SetActive(false);
    }
}
