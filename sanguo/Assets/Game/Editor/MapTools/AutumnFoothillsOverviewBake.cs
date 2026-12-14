using System;
using System.Collections.Generic;
using Sanguo.Streaming;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private static Renderer BakeWorldOverview(string folder,Rect bounds,IReadOnlyList<BiomeWorldStreaming.Tile> tiles)
        {
            const int tileWidth = 96, tileHeight = 128;
            int columns = Mathf.RoundToInt(bounds.width/MapSize);
            int rows = Mathf.RoundToInt(bounds.height/MapDepth);
            int width = columns*tileWidth, height = rows*tileHeight;
            var pixels = new ushort[width*height];
            var camera = new GameObject("Bake camera",typeof(Camera)).GetComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.55f,.58f,.43f);
            camera.orthographic = true;
            camera.orthographicSize = MapDepth*.5f;
            camera.aspect = MapSize/MapDepth;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.farClipPlane = 150f;
            camera.transform.rotation = Quaternion.Euler(90f,0f,0f);
            var target = RenderTexture.GetTemporary(tileWidth,tileHeight,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            var readback = new Texture2D(tileWidth,tileHeight,TextureFormat.RGBA32,false);
            RenderTexture oldActive = RenderTexture.active;
            try
            {
                var request = new RenderPipeline.StandardRequest { destination=target };
                if (!RenderPipeline.SupportsRenderRequest(camera,request))
                    throw new InvalidOperationException("The active pipeline cannot bake the world overview.");
                foreach (BiomeWorldStreaming.Tile tile in tiles)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(tile.prefabPath);
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    try
                    {
                        instance.GetComponent<BiomeTileLod>().Apply(2);
                        // The 90-degree atlas sees facets hidden in the oblique
                        // distant canopy. Keep all other layers at their far LOD.
                        foreach (var part in instance.GetComponentsInChildren<MeshRenderer>())
                        {
                            if (part.name == "TreeSilhouettes") part.enabled = false;
                            else if (part.name.StartsWith("Grove", StringComparison.Ordinal)) part.enabled = true;
                        }
                        Vector2 center = tile.bounds.center;
                        camera.transform.position = new Vector3(center.x,62f,center.y);
                        RenderPipeline.SubmitRenderRequest(camera,request);
                        RenderTexture.active = target;
                        readback.ReadPixels(new Rect(0,0,tileWidth,tileHeight),0,0,false);
                        Color32[] surface = readback.GetPixels32();
                        int dstX = Mathf.RoundToInt((tile.bounds.xMin-bounds.xMin)/MapSize)*tileWidth;
                        int dstZ = Mathf.RoundToInt((tile.bounds.yMin-bounds.yMin)/MapDepth)*tileHeight;
                        for (int z=0;z<tileHeight;z++)
                            for (int x=0;x<tileWidth;x++)
                            {
                                Color32 color = surface[z*tileWidth+x];
                                pixels[(dstZ+z)*width+dstX+x] =
                                    (ushort)(((color.r>>3)<<11)|((color.g>>2)<<5)|(color.b>>3));
                            }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(instance); }
                }
            }
            finally
            {
                RenderTexture.active = oldActive;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }

            var atlas = new Texture2D(width,height,TextureFormat.RGB565,true)
            {
                name="World overview",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear
            };
            atlas.SetPixelData(pixels,0);
            atlas.Apply(true,true);
            var material = new Material(Shader.Find("Sanguo/AutumnFoothills/Overview"));
            material.mainTexture = PersistWorldAsset(atlas,folder+"/Overview.asset");
            material = PersistWorldAsset(material,folder+"/Overview.mat");
            const float y = -.57f;
            var plane = new Mesh
            {
                name="Overview surface",
                vertices=new[] { new Vector3(bounds.xMin,y,bounds.yMin),new Vector3(bounds.xMin,y,bounds.yMax),
                    new Vector3(bounds.xMax,y,bounds.yMin),new Vector3(bounds.xMax,y,bounds.yMax) },
                uv=new[] { Vector2.zero,Vector2.up,Vector2.right,Vector2.one },
                triangles=new[] { 0,1,2,2,1,3 }
            };
            var root = new GameObject("World overview",typeof(MeshFilter),typeof(MeshRenderer));
            root.GetComponent<MeshFilter>().sharedMesh = PersistWorldAsset(plane,folder+"/OverviewMesh.asset");
            var renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }
    }
}
