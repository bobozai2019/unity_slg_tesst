using UnityEngine;

namespace Sanguo.Streaming
{
    public sealed class BiomeTileLod : MonoBehaviour
    {
        [SerializeField] private Renderer nearScenery;
        [SerializeField] private Renderer farScenery;
        [SerializeField] private Renderer[] groundDetails;
        [SerializeField] private Renderer[] nearSections;

        public void SetNearSections(Renderer[] sections)
        {
            nearSections = sections;
        }

        public void Configure(Renderer near,Renderer far,params Renderer[] details)
        {
            nearScenery = near;
            farScenery = far;
            groundDetails = details;
            if (farScenery) farScenery.enabled = false;
        }

        public void Apply(int level)
        {
            if (nearScenery) nearScenery.enabled = level<2;
            if (nearSections != null)
                foreach (Renderer section in nearSections)
                    section.enabled = level<2;
            if (farScenery) farScenery.enabled = level>=2;
            foreach (Renderer detail in groundDetails)
                detail.enabled = level==0;
        }
    }
}
