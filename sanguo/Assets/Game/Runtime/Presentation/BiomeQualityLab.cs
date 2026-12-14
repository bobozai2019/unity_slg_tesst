using System;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.Scripting;

namespace Sanguo.Presentation
{
    [RequireComponent(typeof(Camera))]
    public sealed class BiomeQualityLab : MonoBehaviour
    {
        [Serializable]
        public sealed class Sample
        {
            public BiomeTileLod original;
            public GameObject revised;
            public Renderer ground;
            public Vector2 focus;
            public Vector2 center;
            public Renderer[] layers;
        }

        [Serializable]
        public sealed class Look
        {
            [Range(0, 3)] public int region;
            public bool baseline;
            [Range(0, 3)] public int cliff = 2;
            [Range(0, 3)] public int trees = 2;
            [Range(0, 3)] public int bank = 2;
            [Range(0, 3)] public int grass = 2;
            [Range(0, 100)] public int paint = 65;
            [Range(0, 100)] public int shadow = 80;
            [Range(0, 100)] public int gravel = 75;
            [Range(16, 54)] public float zoom = 36;
            public float x, z;
        }

        public Sample[] samples;
        public Look look = new Look();
        private Camera view;
        private MaterialPropertyBlock properties;
        private bool dirty;

        private void Awake()
        {
            view = GetComponent<Camera>();
            properties = new MaterialPropertyBlock();
            Apply();
        }

        private void OnValidate() => dirty = true;

        private void LateUpdate()
        {
            if (dirty) Apply();
        }

        [Preserve]
        public void SetLook(string json)
        {
            JsonUtility.FromJsonOverwrite(json, look);
            dirty = true;
        }

        private static float Strength(int level, int index) => level > index ? 1f : 0f;

        private void Apply()
        {
            dirty = false;
            int region = Mathf.Clamp(look.region, 0, samples.Length - 1);
            float size = Mathf.Clamp(look.zoom, 16f, 54f);
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i].original.gameObject.SetActive(i == region && look.baseline);
                samples[i].revised.SetActive(i == region && !look.baseline);
            }
            Sample sample = samples[region];
            float dx = Mathf.Max(0f, 65 - size * view.aspect);
            float dz = Mathf.Max(0f, 94 - size * 1.415f);
            float x = sample.center.x + Mathf.Clamp(sample.focus.x + look.x, -dx, dx);
            float z = sample.center.y + Mathf.Clamp(sample.focus.y + look.z, -dz, dz);
            transform.position = new Vector3(x, 111, z - 110);
            view.orthographicSize = size;
            sample.original.Apply(size >= 51 ? 2 : size >= 38 ? 1 : 0);
            if (look.baseline) return;
            // Groups are cumulative, so changing a single setting never re-rolls placement.
            for (int i = 0; i < 3; i++)
            {
                sample.layers[i].enabled = look.cliff > i;
                sample.layers[3+i].gameObject.SetActive(look.trees > i);
                sample.layers[6+i].enabled = look.bank > i;
                sample.layers[9+i].enabled = look.grass > i;
            }
            properties.SetVector("_Canopy", new Vector4(Strength(look.trees,0), Strength(look.trees,1),
                Strength(look.trees,2), Strength(look.cliff,0)));
            properties.SetVector("_Finish", new Vector4(Mathf.Clamp01(look.paint * .01f),
                Mathf.Clamp01(look.shadow * .01f), Mathf.Clamp01(look.gravel * .01f), 0f));
            sample.ground.SetPropertyBlock(properties);
        }
    }
}
