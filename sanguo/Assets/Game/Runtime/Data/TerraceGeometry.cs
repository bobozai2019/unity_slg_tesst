using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public sealed class TerracePlan
    {
        public string id = "ridge";
        public int revision = 1;
        public Vector2 center = new(310,477);
        public float rotation = 30, height = 3, length = 6, width = 3, offset = .5f;
    }

    public sealed class TerraceGeometry
    {
        public readonly string Id, Signature;
        public readonly Rect Bounds;
        public readonly List<CityPart> Parts = new();
        public readonly List<CityEdge> Edges = new();
        public readonly HashSet<HexCoord> Occupied = new();
        public readonly Vector2 Center;

        public TerraceGeometry(TerracePlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            Id = plan.id;
            Center = plan.center;
            if (!SystemGate.ValidId(Id) || !GridSpec.Finite(Center) || plan.revision < 1 ||
                !float.IsFinite(plan.rotation) || !(plan.width >= 2 && plan.width <= 4 &&
                Mathf.Abs(plan.offset) + plan.width*.5f <= 2.8f && plan.height >= 1 &&
                plan.height <= 4 && plan.length >= plan.height * 1.4f && plan.length <= 8))
                throw new ArgumentException($"{Id} at {Center}: invalid plateau, ramp slope or width");
            float angle = plan.rotation*Mathf.Deg2Rad;
            Vector2 t = new(Mathf.Cos(angle),Mathf.Sin(angle)), n = Vector2.Perpendicular(t);
            Vector2 P(float x,float y) => Center + t*x + n*y;
            string top = Id + ":top";
            Parts.Add(new CityPart(top,RegionKind.Plateau,new[] { P(-3,-4), P(3,-4), P(4,-3), P(4,3),
                P(3,4), P(-3,4), P(-4,3), P(-4,-3) },plan.height));
            Parts.Add(new CityPart(Id + ":rock",null,new[] { P(6,-1), P(8,-2), P(9,0), P(8,2), P(6,1) },4));
            foreach (int side in new[] {-1,1})
            {
                string ramp = Id + (side < 0 ? ":south" : ":north");
                float a = side * (plan.offset - plan.width*.5f);
                float b = side * (plan.offset + plan.width*.5f);
                float foot = side*(4+plan.length), crest = side*4;
                var ring = new[] { P(a,foot),P(b,foot),P(b,crest),P(a,crest) };
                Parts.Add(new CityPart(ramp,RegionKind.Ramp,ring,0,-side*n*(plan.height/plan.length)));
                Edges.Add(new CityEdge(ramp,"ground",ring[0],ring[1],0));
                Edges.Add(new CityEdge(ramp,top,ring[3],ring[2],plan.height));
            }
            Bounds = MapCompiler.PolygonBounds(Parts.SelectMany(p=>p.Polygon).ToList());
            foreach (var cell in GridSpec.World.Resolve(Center).Disk(16))
            {
                Vector2 point = GridSpec.World.Center(cell);
                foreach (var part in Parts)
                {
                    bool inside = true;
                    for (int i=0;i<part.Polygon.Length;i++)
                    {
                        var start = part.Polygon[i];
                        var edge = part.Polygon[(i+1)%part.Polygon.Length]-start;
                        float signed = Vector2.Dot(Vector2.Perpendicular(edge.normalized), point-start);
                        if ((part.Kind == RegionKind.Ramp ? -signed : signed) < -.57736f)
                        {
                            inside = false;
                            break;
                        }
                    }
                    if (inside) Occupied.Add(cell);
                }
            }
            Signature = FormattableString.Invariant($"terrace-v1|{Id}|{plan.revision}|{Center.x:F5},{Center.y:F5}|{plan.rotation:F5}|{plan.height:F5}|{plan.length:F5}|{plan.width:F5}|{plan.offset:F5}");
        }

        internal void Append(MapDefinition map, Vector2 origin)
        {
            foreach (var part in Parts)
            {
                var ring = part.Polygon.Select(p => p-origin).ToList();
                if (ring.Any(p=>!map.boundsUV.Contains(p)))
                    map.validationIssues.Add(new ValidationIssue { code="OUTSIDE_TERRACE", objectId=part.Id,
                        positionUVH=ring[0], reason="Incomplete terrace in navigation window" });
                map.obstacles.Add(new ObstacleDefinition { obstacleId=part.Id, polygonUV=ring,
                    surfaceIds=new List<string> { "ground" } });
                if (!part.Kind.HasValue) continue;
                bool ramp = part.Kind == RegionKind.Ramp;
                map.surfaces.Add(new NavigationSurface { surfaceId=part.Id,
                    role=ramp ? SurfaceRole.Stair : SurfaceRole.WallTop, walkPolygonUV=new List<Vector2>(ring),
                    heightModel=new HeightModel { baseHeight=part.Base-Vector2.Dot(part.Rise,ring[0]), slopeUV=part.Rise } });
                if (!ramp) continue;
                Rect bounds = MapCompiler.PolygonBounds(ring);
                map.moduleInstances.Add(new ModuleInstance { instanceId=part.Id, moduleId="single-layer-ramp",
                    kind=ModuleKind.Stair, positionUVH=bounds.center, sizeUV=bounds.size,
                    owningChunkId=MapEditing.ChunkId(MapEditing.ChunkCoord(bounds.center,map.chunkSizeUV)),
                    overlappedChunkIds=map.chunks.Where(c=>MapCompilationCache.Touches(c.boundsUV,bounds)).Select(c=>c.chunkId).ToList() });
                map.initialGates.Add(new GateState { gateId=part.Id, status=GateStatus.Open });
            }
            foreach (var edge in Edges)
            {
                var mid = (edge.A+edge.B)*.5f-origin;
                Vector3 p = new(mid.x,mid.y,edge.Height);
                map.connectors.Add(new ConnectorDefinition { connectorId=edge.From+"-"+edge.To, gateId=edge.From,
                    entryUVH=p,exitUVH=p,fromSurfaceId=edge.From,toSurfaceId=edge.To,width=Vector2.Distance(edge.A,edge.B) });
            }
        }
    }
}
