using System;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public class ArtAssetRecord
    {
        public string assetId;
        public string familyId;
        public int revision;
        public string prompt;
        public string[] referenceRoles;
        public string toolMode;
        public string rawPath;
        public string acceptedPath;
        public string runtimePath;
        public string fileHash;
        // Optional overrides for derived runtime files such as packed atlases.
        // Missing overrides keep the original copied-file contract.
        public string rawFileHash;
        public string runtimeFileHash;
        public Vector2Int canvasPx;
        public string alphaMode;
        public float pixelsPerUnit = 64;
        public Vector2 pivot;
        public Vector2 sourceOffset;
        public string direction;
        public string action;
        public int frameIndex;
        public float frameDuration;
        public string moduleSlice;
        public string footprintRef;
        public string occlusionRef;
        public string atlasGroup;
        public string qaState;
        public string[] evidence;
    }
}
