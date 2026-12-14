using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;
using Building = Sanguo.Data.CityBuilding;

namespace Sanguo.Presentation
{
    public sealed partial class PlayerCity
    {
        private Transform[] sprites;
        private Transform preview, foundation, marker, hall;
        private Material hallPaint;
        private Material highlight;
        private readonly List<Material> materials = new();
        private readonly Dictionary<int, Material> spriteMaterials = new();

        private Material Paint(Texture2D image, int queue, int mode = 0)
        {
            var material = new Material(surface) { renderQueue = queue };
            if (image) material.mainTexture = image;
            material.SetFloat("_Mode", mode);
            if (queue >= 3000)
            {
                material.SetFloat("_Write", 0);
                material.SetFloat("_Test", 8);
            }
            materials.Add(material);
            return material;
        }

        private static Transform Shape(string name, Transform parent, PrimitiveType type, Material material)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go.transform;
        }

        private Mesh wallMesh, selectionMesh;
        private Transform floor, selection;
        private Material masonry, selectionPaint;
        private HomeUpgrade upgrade;
        private const float HomeScale = .45f;

        private Transform MeshPart(string name, Mesh mesh, Material material)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
            part.transform.SetParent(foundation, false);
            return part.transform;
        }

        private void ShowWalls(CityLayoutV2 data, bool pending)
        {
            float span = (data.innerRadius + data.wallRings + .65f) * HexHomeLayout.Grid.Spacing * 2;
            floor.localScale = new Vector3(span, .48f, span);
            HomeWallMesh.Fill(wallMesh, data);
            masonry.SetColor("_Tint", pending ? new Color(.66f, 1f, .85f) : Color.white);
            if (pending) HomeWallMesh.Highlight(selectionMesh, upgrade.Added);
        }

        private void SelectCells(Building building)
        {
            HomeWallMesh.Highlight(selectionMesh, HexHomeLayout.Cells(building));
        }

        // Width in local scene units and the foundation center above the sprite's lower edge.
        private static (float Width, float Foundation) StarterFraming(int type) => type switch
        {
            1 => (1.18f, .18f),
            7 => (.76f, .13f),
            9 => (.88f, .17f),
            14 => (.73f, .14f),
            15 => (.78f, .13f),
            29 => (.36f, .07f),
            51 => (.48f, .12f),
            52 => (.64f, .09f),
            53 => (.66f, .10f),
            _ => (0, 0)
        };

        private static Vector4 ConstructionFraming(int type) => type switch
        {
            34 => new Vector4(.045f, .066f, .045f, .1328125f),
            39 => new Vector4(.012f, .020f, .012f, .1171875f),
            >= 30 and <= 35 => new Vector4(.08f, .12f, .08f, .1328125f),
            >= 36 and <= 39 => new Vector4(.032f, .052f, .032f, .1171875f),
            _ => Vector4.zero
        };

        private Vector3 SpritePoint(Building building)
        {
            var framing = StarterFraming(building.type);
            if (framing.Width == 0)
                return building.Center + (Vector3)ConstructionFraming(building.type);
            Texture2D image = art[building.type];
            float height = framing.Width * image.height / image.width;
            Vector3 billboardUp = city.InverseTransformDirection(view.transform.up);
            return building.Center + billboardUp * (height * (.5f - framing.Foundation));
        }

        private Transform CreateBuilding(Building b)
        {
            if (b.Size == 0) return null;
            if (!spriteMaterials.TryGetValue(b.type, out Material paint))
            {
                paint = Paint(art[b.type], 3050);
                if (b.type < teamMasks.Length && teamMasks[b.type])
                    paint.SetTexture("_TeamMask", teamMasks[b.type]);
                spriteMaterials.Add(b.type, paint);
            }
            var sprite = Shape($"Building {b.id} type {b.type}", city, PrimitiveType.Quad, paint);
            sprite.localPosition = SpritePoint(b);
            return sprite;
        }

        private void CreateVisuals()
        {
            foundation = new GameObject("Fortifications").transform;
            foundation.SetParent(city, false);
            floor = Shape("Courtyard", foundation, PrimitiveType.Cube, Paint(null, 2050, 1));
            floor.localPosition = Vector3.down * .24f;
            wallMesh = new Mesh { name = "Home perimeter" };
            selectionMesh = new Mesh { name = "Home footprint" };
            masonry = Paint(null, 2100, 5);
            selectionPaint = Paint(null, 3150, 4);
            MeshPart("Perimeter", wallMesh, masonry);
            selection = MeshPart("Cells", selectionMesh, selectionPaint);
            selection.GetComponent<Renderer>().sortingOrder = 240;
            ShowWalls(layout, false);

            sprites = System.Array.ConvertAll(layout.buildings, CreateBuilding);
            hall = sprites[System.Array.FindIndex(layout.buildings, b => b.type == 1)];
            hallPaint = spriteMaterials[1];
            marker = Shape("World marker", city, PrimitiveType.Quad, Paint(mapIcons, 3040, 3));
            marker.GetComponent<Renderer>().sortingOrder = 10;
            highlight = Paint(null, 3150, 2);
            preview = Shape("Placement", city, PrimitiveType.Quad, highlight);
            preview.SetParent(null, true);
            preview.GetComponent<Renderer>().sortingOrder = 250;
        }

        // The shared tile camera stays orthographic. Match the near lens on billboard centers
        // and dimensions using their signed depth from the ground under the screen center.
        private void ProjectSprite(Transform sprite, Building building, Vector3 focus, float distance)
        {
            Vector3 local = SpritePoint(building);
            Texture2D image = art[building.type];
            float width = StarterFraming(building.type).Width;
            if (width == 0)
                width = image.width * ConstructionFraming(building.type).w * .01f;
            Vector3 center = city.TransformPoint(local);
            Vector3 delta = center - focus;
            Vector3 forward = view.transform.forward;
            float depth = Vector3.Dot(delta, forward);
            float factor = distance / Mathf.Max(1, distance + depth);
            sprite.position = center + (delta - forward * depth) * (factor - 1);
            sprite.localScale = new Vector3(width * factor, width * factor * image.height / image.width, 1);
        }

        private void UpdateVisuals(float size)
        {
            bool strategic = Strategic;
            marker.gameObject.SetActive(strategic);
            if (strategic)
            {
                marker.rotation = view.transform.rotation;
                float height = size * .098f;
                marker.localScale = new Vector3(height * 2.65f, height * 1.93f, 1) / HomeScale;
            }
            foundation.gameObject.SetActive(inside);
            Vector3 focus = Project(view.pixelRect.center, Position.y);
            float distance = Sanguo.Streaming.CityZoomLens.BillboardDistance(view.orthographicSize);
            for (int i = 0; i < sprites.Length; i++)
            {
                Transform sprite = sprites[i];
                if (!sprite) continue;
                Building b = moving && selected == i ? candidate : layout.buildings[i];
                bool active = inside;
                sprite.gameObject.SetActive(active);
                if (!active) continue;
                sprite.rotation = view.transform.rotation;
                ProjectSprite(sprite, b, focus, distance);
                sprite.GetComponent<Renderer>().sortingOrder = moving && selected == i ? 200 :
                    100 + Mathf.RoundToInt(-Vector3.Dot(sprite.position - Position, view.transform.forward) * 10);
            }

            preview.gameObject.SetActive(relocating);
            selection.gameObject.SetActive(!relocating && (selected >= 0 || upgrade != null));
            selectionPaint.SetColor("_Tint", moving && !valid ? new Color(1,.15f,.1f) :
                moving || upgrade != null ? new Color(.13f,.91f,.59f) : new Color(1,.81f,.3f));
            highlight.SetColor("_Tint", !moving && !relocating ? new Color(1,.78f,.28f) :
                valid ? new Color(.18f,1,.62f) : new Color(1,.2f,.1f));
        }

        private void OnDestroy()
        {
            if (hillMap)
            {
                if (Shader.GetGlobalTexture("_HillRoadMap") == hillMap)
                {
                    Shader.SetGlobalFloat("_HillRoadActive",0);
                    Shader.SetGlobalTexture("_HillRoadMap",null);
                }
                Destroy(hillMap);
            }
            Shader.SetGlobalVector("_PlayerCitySite", Vector4.zero);
            if (wallMesh) Destroy(wallMesh);
            if (selectionMesh) Destroy(selectionMesh);
            if (city) Destroy(city.gameObject);
            if (preview) Destroy(preview.gameObject);
            foreach (var paint in materials) Destroy(paint);
        }
    }
}
