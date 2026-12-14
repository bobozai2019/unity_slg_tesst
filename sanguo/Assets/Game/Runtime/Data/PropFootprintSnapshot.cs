using System;
using System.Collections.Generic;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public sealed class PropFootprintSnapshot
    {
        public string definitionId;
        public int definitionRevision = 1;
        public ModuleKind kind;
        public int orientationVariant;
        public bool blocksGround = true;
        public List<Vector2> polygonNormalized = new()
        {
            new(-0.5f, -0.5f),
            new(0.5f, -0.5f),
            new(0.5f, 0.5f),
            new(-0.5f, 0.5f)
        };
        public static bool IsProp(ModuleKind kind) => kind == ModuleKind.Rock || kind == ModuleKind.Tree || kind == ModuleKind.House || kind == ModuleKind.Shrub || kind == ModuleKind.Banner;
        public PropFootprintSnapshot Copy() => JsonUtility.FromJson<PropFootprintSnapshot>(JsonUtility.ToJson(this));
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(definitionId) || definitionRevision < 1 || !IsProp(kind) || orientationVariant < 0 || orientationVariant > 3)
                errors.Add("Invalid prop footprint identity or approved orientation");
            if (polygonNormalized == null || polygonNormalized.Count < 3)
            {
                errors.Add("Prop footprint needs a polygon");
                return errors;
            }

            float area = 0;
            for (int i = 0; i < polygonNormalized.Count; i++)
            {
                Vector2 a = polygonNormalized[i], b = polygonNormalized[(i + 1) % polygonNormalized.Count];
                if (!float.IsFinite(a.x) || !float.IsFinite(a.y) || Mathf.Abs(a.x) > .5f || Mathf.Abs(a.y) > .5f)
                    errors.Add("Prop footprint point must be finite and inside normalized bounds");
                if ((a - b).sqrMagnitude < .000001f)
                    errors.Add("Prop footprint has a collapsed edge");
                area += NavGeometry.Cross(a, b);
                for (int j = i + 2; j < polygonNormalized.Count; j++)
                {
                    if (i == 0 && j == polygonNormalized.Count - 1)
                        continue;
                    if (NavGeometry.SegmentDistance(a, b, polygonNormalized[j], polygonNormalized[(j + 1) % polygonNormalized.Count]) < .00001f)
                        errors.Add("Prop footprint must not intersect itself");
                }
            }

            if (!float.IsFinite(area) || Mathf.Abs(area) < .0001f)
                errors.Add("Prop footprint needs positive area");
            return errors;
        }
    }
}
