using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private static readonly Vector2Int FullSplatSize = new Vector2Int(1024,1024);
        private static readonly Vector2Int ControlSplatSize = new Vector2Int(384,512);
        private static readonly Vector2Int DressingSplatSize = new Vector2Int(512,768);

        public static void CompareSplatSizes()
        {
            string output = Environment.GetEnvironmentVariable("SANGUO_FOOTHILLS_CAPTURE_DETAILS");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set SANGUO_FOOTHILLS_CAPTURE_DETAILS to an output directory.");
            Directory.CreateDirectory(output);
            EditorSceneManager.OpenScene(ScenePath);
            Camera camera = Camera.main;
            var renderer = GameObject.Find("Grassland, ridge and creek").GetComponent<MeshRenderer>();
            Material original = renderer.sharedMaterial;
            var material = new Material(original);
            renderer.sharedMaterial = material;
            var control = (Texture2D)original.GetTexture("_Control");
            var dressing = (Texture2D)original.GetTexture("_Dressing");
            Vector3 start = camera.transform.position;
            float originalSize = camera.orthographicSize;
            var candidates = new[]
            {
                new Vector2Int(256,384), new Vector2Int(384,512), new Vector2Int(512,512),
                new Vector2Int(512,768), new Vector2Int(768,768)
            };
            try
            {
                CaptureSplatViews(camera,start,originalSize,output,"baseline");
                CaptureCreekView(camera,start,Path.Combine(output,"baseline-creek.png"));
                foreach (Vector2Int size in candidates)
                {
                    var reducedControl = ResizeSplat(control,size,true);
                    var reducedDressing = ResizeSplat(dressing,size,false);
                    try
                    {
                        string suffix = $"{size.x}x{size.y}";
                        material.SetTexture("_Control",reducedControl);
                        CaptureSplatViews(camera,start,originalSize,output,"control-"+suffix);
                        material.SetTexture("_Control",control);
                        material.SetTexture("_Dressing",reducedDressing);
                        CaptureSplatViews(camera,start,originalSize,output,"dressing-"+suffix);
                    }
                    finally
                    {
                        material.SetTexture("_Control",control);
                        material.SetTexture("_Dressing",dressing);
                        UnityEngine.Object.DestroyImmediate(reducedControl);
                        UnityEngine.Object.DestroyImmediate(reducedDressing);
                    }
                }
            }
            finally
            {
                renderer.sharedMaterial = original;
                camera.transform.position = start;
                camera.orthographicSize = originalSize;
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        private static void CaptureCreekView(Camera camera,Vector3 start,string path)
        {
            camera.orthographicSize=12f;
            camera.transform.position=start+new Vector3(43f,0,39f);
            CaptureFrame(camera,path);
        }

        private static void CaptureSplatViews(Camera camera,Vector3 start,float originalSize,string folder,string prefix)
        {
            camera.orthographicSize = originalSize;
            camera.transform.position = start;
            CaptureFrame(camera,Path.Combine(folder,prefix+"-portrait.png"));
            camera.orthographicSize = 12f;
            camera.transform.position = start+new Vector3(-4f,0,-4f);
            CaptureFrame(camera,Path.Combine(folder,prefix+"-scree.png"));
            camera.transform.position = start+new Vector3(7f,0,14f);
            CaptureFrame(camera,Path.Combine(folder,prefix+"-woodland.png"));
        }

        private static Texture2D ResizeForBuild(Texture2D source,Vector2Int target,bool control)
        {
            if (source.width==target.x && source.height==target.y) return source;
            var scaled=ResizeSplat(source,target,control);
            UnityEngine.Object.DestroyImmediate(source);
            return scaled;
        }

        private static Texture2D ResizeSplat(Texture2D source,Vector2Int target,bool splitAlpha)
        {
            var result = new Texture2D(target.x,target.y,TextureFormat.RGBA32,false,true)
            {
                name = source.name,
                filterMode = source.filterMode,
                wrapMode = source.wrapMode
            };
            Color32[] input = source.GetPixels32(), output = new Color32[target.x*target.y];
            float scaleX=(float)source.width/target.x, scaleY=(float)source.height/target.y;
            float area=scaleX*scaleY;
            for (int y=0;y<target.y;y++)
                for (int x=0;x<target.x;x++)
                {
                    float left=x*scaleX, right=(x+1)*scaleX, bottom=y*scaleY, top=(y+1)*scaleY;
                    float r=0,g=0,b=0,a=0,shore=0,water=0;
                    int lastY=Mathf.Min(source.height,Mathf.CeilToInt(top));
                    int lastX=Mathf.Min(source.width,Mathf.CeilToInt(right));
                    for (int sy=Mathf.FloorToInt(bottom);sy<lastY;sy++)
                    {
                        float row=Mathf.Min(sy+1,top)-Mathf.Max(sy,bottom);
                        for (int sx=Mathf.FloorToInt(left);sx<lastX;sx++)
                        {
                            float part=row*(Mathf.Min(sx+1,right)-Mathf.Max(sx,left));
                            Color32 c=input[sy*source.width+sx];
                            r+=c.r*part;
                            g+=c.g*part;
                            b+=c.b*part;
                            if (splitAlpha && c.a>=128)
                            {
                                water+=(c.a-127.5f)*part;
                                shore+=part;
                            }
                            else
                            {
                                a+=c.a*part;
                            }
                        }
                    }
                    // A water texel cannot also encode a shadow. Decode before averaging.
                    float alpha=splitAlpha && shore>=area*.24f ? 127.5f+water/area : a/area;
                    output[y*target.x+x]=new Color32(Byte(r/area),Byte(g/area),Byte(b/area),Byte(alpha));
                }
            result.SetPixels32(output);
            result.Apply();
            return result;
        }

        private static byte Byte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value),0,255);
    }
}
