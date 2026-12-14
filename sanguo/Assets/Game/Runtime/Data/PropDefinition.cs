using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Data
{
    public enum PropLayerRole
    {
        Body,
        Trunk,
        Canopy,
        Cloth
    }

    [Serializable]
    public sealed class PropVisualLayer
    {
        public PropLayerRole role;
        public Sprite sprite;
        public Vector2 displayOffset;
        public Vector2 sliceY = new(0, 1);
        public Rect occlusionRect = new(0, 0, 1, 1);
        [Range(0, 1)]
        public float opacity = 1;
    }

    [CreateAssetMenu(menuName = "Sanguo/Prop Definition")]
    public sealed class PropDefinition : ScriptableObject
    {
        public PropFootprintSnapshot footprint = new();
        public Vector2 defaultSizeUV = Vector2.one;
        public float displayWidth = 3;
        public bool dyeNeutralCloth;
        public List<PropVisualLayer> layers = new();
        public List<string> Validate()
        {
            var errors = footprint == null ? new List<string>
            {
                "Missing prop footprint definition"
            }

            : footprint.Validate();
            if (!float.IsFinite(defaultSizeUV.x) || !float.IsFinite(defaultSizeUV.y) || defaultSizeUV.x <= 0 || defaultSizeUV.y <= 0 || !float.IsFinite(displayWidth) || displayWidth <= 0)
                errors.Add("Invalid prop dimensions");
            if (layers == null || layers.Count == 0)
            {
                errors.Add("Missing prop art layers");
                return errors;
            }

            foreach (var layer in layers)
                if (layer == null || layer.sprite == null || !float.IsFinite(layer.displayOffset.x) || !float.IsFinite(layer.displayOffset.y) || !float.IsFinite(layer.sliceY.x) || !float.IsFinite(layer.sliceY.y) || layer.sliceY.x < 0 || layer.sliceY.y > 1 || layer.sliceY.y <= layer.sliceY.x || !float.IsFinite(layer.opacity) || layer.opacity < 0 || layer.opacity > 1 || !float.IsFinite(layer.occlusionRect.x) || !float.IsFinite(layer.occlusionRect.y) || !float.IsFinite(layer.occlusionRect.width) || !float.IsFinite(layer.occlusionRect.height) || layer.occlusionRect.xMin < 0 || layer.occlusionRect.yMin < 0 || layer.occlusionRect.xMax > 1 || layer.occlusionRect.yMax > 1 || layer.occlusionRect.width <= 0 || layer.occlusionRect.height <= 0)
                    errors.Add("Invalid prop art layer");
            if (footprint != null && footprint.kind == ModuleKind.Tree)
            {
                var trunk = layers.FindAll(x => x != null && x.role == PropLayerRole.Trunk);
                var canopy = layers.FindAll(x => x != null && x.role == PropLayerRole.Canopy);
                if (layers.Count != 2 || trunk.Count != 1 || canopy.Count != 1 || layers[0].role != PropLayerRole.Trunk || trunk[0].sprite == canopy[0].sprite)
                    errors.Add("Tree requires independent trunk then canopy sprites on a common canvas");
            }

            return errors;
        }
    }
}
