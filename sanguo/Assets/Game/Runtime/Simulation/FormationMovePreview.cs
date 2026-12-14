using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Simulation
{
    public sealed class FormationLanding
    {
        public string memberId, surfaceId;
        public int slotIndex;
        public Vector3 positionUVH;
        public bool occupied;
    }

    // Preview uses a single regiment route. Member landings are display positions.
    public sealed class FormationMovePreview
    {
        public bool accepted, finalLandings;
        public string reason = "", phase = "";
        public PathResult route;
        public readonly List<FormationLanding> landings = new();
    }
}
