using System;

namespace Sanguo.Navigation
{
    [Serializable]
    public class NavigationAgentProfile
    {
        public string profileId;
        public float radius = 0.18f;
        public string movementMedium = "land";
    }
}
