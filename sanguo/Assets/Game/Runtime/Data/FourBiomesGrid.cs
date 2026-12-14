using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Sanguo.Data
{
    // The 528 x 960 source samples live on odd world coordinates.
    // Every two adjacent integer coordinates use the same four samples for clearance.
    public sealed class FourBiomesGrid
    {
        public const int Left=-198, Bottom=-480, Width=1056, Height=1920;
        public const int TileWidth=132, TileHeight=192;
        public const int OffsetX=295, OffsetZ=445;
        public readonly Rect Bounds=new(Left-OffsetX,Bottom-OffsetZ,Width,Height);
        public readonly string Signature;
        private readonly byte[] sites;
        private readonly byte[] roadMask;
        public const int MaxStep = 9;
        public readonly IReadOnlyList<HillRoad> Roads;
        private readonly byte[] terrain=new byte[528*960];
        public readonly Vector2 Origin=new(OffsetX,OffsetZ);

        public FourBiomesGrid(byte[] heights,SystemCityGeometry city,TerraceGeometry terrace,
            IReadOnlyList<HillRoad> roads = null)
            : this(heights, new[] { city }, terrace, roads) { }

        public FourBiomesGrid(byte[] heights,IReadOnlyList<SystemCityGeometry> cities,TerraceGeometry terrace,
            IReadOnlyList<HillRoad> roads = null)
        {
            if (cities == null || cities.Count == 0) throw new ArgumentException("Missing system cities");
            if (heights==null || heights.Length!=528*960) throw new ArgumentException("Invalid world samples");
            Roads = roads ?? Array.Empty<HillRoad>();
            sites=(byte[])heights.Clone();
            roadMask = new byte[sites.Length];
            foreach (var road in Roads) road.Grade(heights,sites,roadMask);
            for(int z=0;z<959;z++)
            for(int x=0;x<527;x++)
            {
                int i=z*528+x;
                int a=sites[i],b=sites[i+1],c=sites[i+528],d=sites[i+529];
                int low=Math.Min(Math.Min(a,b),Math.Min(c,d));
                int high=Math.Max(Math.Max(a,b),Math.Max(c,d));
                if (low>0 && high-low<=MaxStep) terrain[i]=1;
            }
            using var hash=SHA256.Create();
            string input="four-biomes-hills-v3|"+MaxStep+"|"+Convert.ToBase64String(hash.ComputeHash(heights))+"|"+
                Convert.ToBase64String(hash.ComputeHash(sites))+"|"+Convert.ToBase64String(hash.ComputeHash(roadMask))+"|"+
                string.Join("|", System.Linq.Enumerable.Select(cities, city => city.BakeKey))+
                "|"+terrace.Signature+"|"+MapCompiler.Version+"|0.5";
            Signature=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(input))).Replace("-","");
        }

        public Texture2D CreateRoadMap()
        {
            var texture = new Texture2D(528,960,TextureFormat.RGBA32,false,true)
            {
                name = "Hill grades and road verge",
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[sites.Length];
            for(int i=0;i<sites.Length;i++)
            {
                pixels[i].r = roadMask[i];
                pixels[i].g = sites[i];
                if (roadMask[i]<128) continue;
                // Give the crowns of trees one extra sample of clearance around the trail.
                for (int z=-2;z<=2;z++)
                for (int x=-2;x<=2;x++)
                {
                    int j = i+528*z+x;
                    int distance = x*x+z*z;
                    if (distance<=2) pixels[j].b = 255;
                    else if (distance<=5 && pixels[j].b==0) pixels[j].b = 95;
                }
            }
            // A describes wear only. Round the shoulders into the foot and crest,
            // staggering their ends so the last pair of grade samples is not a bar.
            foreach (var road in Roads)
            {
                int x0=road.start%528, z0=road.start/528;
                int x1=road.end%528, z1=road.end/528;
                var v=new Vector2(x1-x0,z1-z0);
                float length=v.magnitude;
                var axis=v.normalized;
                float runout=Mathf.Min(3.6f,length*.42f+.35f);
                float drift=Mathf.Sin(.37f*x0+.53f*z0);
                for (int z=Mathf.Min(z0,z1)-1; z<=Mathf.Max(z0,z1)+2; z++)
                for (int x=Mathf.Min(x0,x1)-1; x<=Mathf.Max(x0,x1)+2; x++)
                {
                    int i=z*528+x;
                    if (roadMask[i]==0) continue;
                    var p=new Vector2(x-x0-.5f,z-z0-.5f);
                    float t=Vector2.Dot(p,axis);
                    if ((p-axis*Mathf.Clamp(t,0,length)).sqrMagnitude>3.25f) continue;
                    float side=axis.x*p.y-axis.y*p.x;
                    float inset=.72f*side*side+.63f*side*drift*(1-2*Mathf.Clamp01(t/length));
                    float falloff=Mathf.InverseLerp(-.85f,runout,Mathf.Min(t,length-t)-inset);
                    pixels[i].a=(byte)Mathf.Max(pixels[i].a,Mathf.RoundToInt(255*falloff));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            return texture;
        }

        public bool Contains(int u,int v) => (uint)(u+OffsetX-Left)<Width && (uint)(v+OffsetZ-Bottom)<Height;

        public bool Land(int u,int v)
        {
            if(!Contains(u,v) || u+OffsetX==Left || v+OffsetZ==Bottom) return false;
            int x=(u+OffsetX-Left-1)/2;
            int z=(v+OffsetZ-Bottom-1)/2;
            return terrain[z*528+x]!=0;
        }

        public float Elevation(float u,float v)
        {
            float x=(u+OffsetX-Left-1)*.5f;
            float z=(v+OffsetZ-Bottom-1)*.5f;
            if(x<0 || z<0 || x>=527 || z>=959) return -2;
            int i=(int)z*528+(int)x;
            float fx=x-(int)x, fz=z-(int)z;
            return (Mathf.Lerp(Mathf.Lerp(sites[i],sites[i+1],fx),
                Mathf.Lerp(sites[i+528],sites[i+529],fx),fz)-20)*.1f;
        }

        public IEnumerable<TerrainCell> Region(Rect bounds)
        {
            for(int z=(int)bounds.yMin;z<(int)bounds.yMax;z++)
            for(int x=(int)bounds.xMin;x<(int)bounds.xMax;x++)
                yield return new TerrainCell {coord=new Vector2Int(x,z),terrain=Land(x,z)?TerrainKind.Grass:TerrainKind.Water};
        }

        public static Rect Tile(int x,int y) => new(Left-OffsetX+x*TileWidth,Bottom-OffsetZ+y*TileHeight,TileWidth,TileHeight);

        public void Expand(MapDefinition map)
        {
            map.mapId="four-biomes-world";
            map.sourceHash=Signature;
            map.worldRevision=1;
            map.worldGrid=this;
            map.boundsUV=Bounds;
            map.surfaces.Find(s=>s.surfaceId=="ground").walkPolygonUV=MapCompiler.Rectangle(Bounds);
            map.terrainCells.Clear();
            map.obstacles.RemoveAll(o=>o.obstacleId.StartsWith("water:",StringComparison.Ordinal));
        }
    }
}
