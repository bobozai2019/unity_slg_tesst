using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Data
{
    public enum TerrainKind { Grass, Dirt, Water, Stone }
    public enum RoadKind { None, Dirt, Stone }
    public enum ModuleKind { Rock, Tree, House, Wall, Gate, Stair, Shrub, Banner }
    public enum SurfaceRole { Ground, GatePassage, Stair, WallTop }
    public enum GateStatus { Closed, Open, Destroyed }
    public enum SquadStatus { Idle, Moving, Waiting, Passing, Reforming, Approaching, Attacking, Dead }
    public enum PathStatus { Success, OUTSIDE_MAP, INVALID_SURFACE, BLOCKED, UNREACHABLE, PROFILE_DENIED, STALE_NAV }

    [Serializable]
    public struct TerrainCell
    {
        public Vector2Int coord;
        public TerrainKind terrain;
        public RoadKind road;
    }

    [Serializable]
    public class ChunkDefinition
    {
        public string chunkId;
        public Vector2Int coordXY;
        public Rect boundsUV;
        public string contentRef;
        public int contentRevision;
        public List<string> neighborIds = new();
        public string navSummaryRef;
    }

    [Serializable]
    public class ModuleInstance
    {
        public string instanceId;
        public string moduleId;
        public ModuleKind kind;
        public Vector3 positionUVH;
        public Vector2 sizeUV = Vector2.one;
        public int orientationVariant;
        public bool hasPropFootprint;
        public PropFootprintSnapshot propFootprint = new();
        public string owningChunkId;
        public List<string> overlappedChunkIds = new();
    }

    [Serializable]
    public class HeightModel
    {
        public float baseHeight;
        public Vector2 slopeUV;
        public float At(Vector2 uv) => baseHeight + Vector2.Dot(slopeUV, uv);
    }

    [Serializable]
    public class NavigationSurface
    {
        public string surfaceId;
        public SurfaceRole role;
        public string movementMedium = "land";
        public List<Vector2> walkPolygonUV = new();
        public HeightModel heightModel = new();
    }

    [Serializable]
    public class ObstacleDefinition
    {
        public string obstacleId;
        public List<string> surfaceIds = new();
        public List<Vector2> polygonUV = new();
    }

    [Serializable]
    public class ConnectorDefinition
    {
        public string connectorId;
        public string fromSurfaceId;
        public string toSurfaceId;
        public Vector3 entryUVH;
        public Vector3 exitUVH;
        public float width;
        public List<string> allowedProfiles = new() { "infantry", "archer" };
        public bool bidirectional = true;
        public string gateId;
        public List<string> chunkIds = new();
    }

    [Serializable]
    public class SpawnDefinition
    {
        public string squadId;
        public int teamId;
        public string unitTypeId;
        public Vector3 positionUVH;
        public string surfaceId;
    }

    [Serializable]
    public class ValidationIssue
    {
        public string code;
        public string objectId;
        public string reason;
        public Vector3 positionUVH;
    }

    [Serializable]
    public class GateState
    {
        public string gateId;
        public GateStatus status;
        public float hp = 1000;
        public float maxHp = 1000;
        public bool pendingClose;
        public List<string> closingOccupants = new();
    }

    [Serializable]
    public class MemberState
    {
        public string memberId;
        public int slotIndex;
        public Vector2 headingUV = Vector2.one;
        public Vector3 positionUVH;
        public string surfaceId;
        public string transitionConnectorId;
        public float transitionProgress;
        public SquadStatus localState;
    }

    [Serializable]
    public class SquadState
    {
        public string squadId;
        public int teamId;
        public string unitTypeId;
        public string agentProfileId;
        public float movementFootprintRadius;
        public Vector3 anchorUVH;
        public string anchorSurfaceId;
        public Vector2 headingUV = Vector2.one;
        public string formationId = "6x6";
        public float hp = 3600;
        public float maxHp = 3600;
        public string commandId;
        public SquadStatus state;
        public List<MemberState> members = new();
    }

    public class MapState
    {
        public int navRevision;
        public int permissionRevision;
        public long tick;
        public readonly Dictionary<string, GateState> gates = new();
        public readonly Dictionary<string, SquadState> squads = new();
    }

    [Serializable]
    public class PathWaypoint
    {
        public Vector3 uvh;
        public string surfaceId;
        public string connectorId;
    }

    public class PathResult
    {
        public string mapId;
        public string sourceHash;
        public int worldRevision;
        public PathStatus status;
        public List<PathWaypoint> waypoints = new();
        public int navRevision;
        public string reason;
    }
}
