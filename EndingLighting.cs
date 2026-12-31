using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    private readonly System.Collections.Generic.List<Light2D> windowLights = new();
    private readonly System.Collections.Generic.List<(int x,int width)> reflectedFixtures = new();
    private Light2D RoomLight(float x,float y,float radius,float intensity)
    {
        var go=new GameObject("Facility light");
        go.transform.SetParent(transform,false);
        go.transform.position=At(x,y);
        var light=go.AddComponent<Light2D>();
        light.lightType=Light2D.LightType.Point;
        light.color=new Color(.78f,.94f,1);
        light.intensity=intensity;
        light.pointLightInnerRadius=radius*.22f/8;
        light.pointLightOuterRadius=radius/8;
        return light;
    }

    private void ExitScattering(Light2D source)
    {
        const int start=864, step=8, rows=8;
        int columns=(EndX-start)/step+1;
        var vertices=new Vector3[columns*rows];
        var colors=new Color[vertices.Length];
        var indices=new int[(columns-1)*(rows-1)*6];
        float origin=(source.transform.position.x-transform.position.x)*8;
        int index=0;
        for(int i=0;i<columns;i++)
        {
            int x=start+i*step;
            float travel=Mathf.InverseLerp(start,origin,x);
            for(int j=0;j<rows;j++)
            {
                int k=i*rows+j;
                float y=184+j*8;
                vertices[k]=At(x,y)-transform.position;
                float edge=Mathf.Abs(y-212)/28;
                float depth=source.intensity*4.2f*Mathf.Pow(travel*(origin-start)/(Handoff-start),5)*(1-.12f*edge*edge);
                colors[k]=new Color(.985f,.995f,1,1-Mathf.Exp(-depth));
                if(i==0 || j==0)continue;
                indices[index++]=k-rows-1; indices[index++]=k-1; indices[index++]=k;
                indices[index++]=k-rows-1; indices[index++]=k; indices[index++]=k-rows;
            }
        }
        var mesh=new Mesh { name="Exit volume", vertices=vertices, colors=colors, triangles=indices };
        assets.Add(mesh);
        var volume=new GameObject("Exit scattering",typeof(MeshFilter),typeof(MeshRenderer));
        volume.transform.SetParent(transform,false);
        volume.GetComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=volume.GetComponent<MeshRenderer>();
        renderer.sharedMaterial=first.GetComponent<SpriteRenderer>().sharedMaterial;
        renderer.sortingOrder=990;
    }

    private bool? windowLit;
    private void Illuminate()
    {
        var ambient=WorldGeneration.world.ambientLight;
        ambient.color=new Color(.93f,.97f,1);
        ambient.intensity=.74f;
        if (windowLit==Lit) return;
        windowLit=Lit;
        foreach(var light in windowLights) light.enabled=Lit;
    }
}
