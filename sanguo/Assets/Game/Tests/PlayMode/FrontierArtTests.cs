#if UNITY_EDITOR_WIN
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class FrontierArtTests : LoadedCityFixture
    {
        private IEnumerator Frame(string label, Vector3 focus, float size)
        {
            world.FlyTo(troops.WorldPoint(focus), size, BiomeWorldStreaming.FocusTarget.SystemCity);
            double deadline = Now + 10;
            yield return null;
            while (!world.ViewReady && Now < deadline) yield return null;
            Assert.IsTrue(world.ViewReady);
            Assert.That(view.orthographicSize, Is.EqualTo(size).Within(.05f));
            Assert.IsFalse(city.Inside);
            Assert.AreEqual(9, troops.StructureMeshes);
            yield return null;
            if (label != null)
                CameraEvidenceCapture.Save(view, Path.Combine(Output("frontier"), label + ".png"), 720, 1280);
        }

        private static MeshRenderer[] Trees() => Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
            .Where(r => r.enabled && !r.forceRenderingOff &&
                        (r.name.StartsWith("Grove") || r.name == "TreeSilhouettes")).ToArray();

        private Color32[] RenderPixels(string path, int width, int height)
        {
            Texture2D capture = CameraEvidenceCapture.Capture(view, width, height);
            try
            {
                if (path != null) File.WriteAllBytes(path, capture.EncodeToPNG());
                return capture.GetPixels32();
            }
            finally { Object.Destroy(capture); }
        }

        private static bool Different(Color32 a, Color32 b) =>
            Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) > 24;

        // Same camera and frame. Intersect the canopy and terrace masks so that a
        // tree in the foreground beside the entrance never counts as an occluder.
        private int BlockedRampPixels()
        {
            var ridge = GameObject.Find("Frontier and ridge").transform.Find("Terrace").GetComponent<MeshRenderer>();
            var trees = Trees();
            Assert.IsTrue(ridge.enabled && !ridge.forceRenderingOff);
            Assert.IsNotEmpty(trees);
            try
            {
                var scene = RenderPixels(null, 720, 1280);
                foreach (var tree in trees) tree.forceRenderingOff = true;
                var clear = RenderPixels(null, 720, 1280);
                ridge.forceRenderingOff = true;
                var ground = RenderPixels(null, 720, 1280);
                int ramp = 0, blocked = 0;
                // Lower ramp and threshold in the original H=15 shot, top-left coordinates.
                for (int y = 830; y < 1000; y++)
                for (int x = 400; x < 630; x++)
                {
                    int k = (1279 - y) * 720 + x;
                    if (!Different(clear[k], ground[k])) continue;
                    ramp++;
                    if (Different(scene[k], clear[k])) blocked++;
                }
                Assert.Greater(ramp, 9000, "Expected the lower ramp in frame");
                File.WriteAllText(Path.Combine(Output("frontier"), "ramp.csv"),
                    $"blocked,ramp\n{blocked},{ramp}\n");
                return blocked;
            }
            finally
            {
                ridge.forceRenderingOff = false;
                foreach (var tree in trees) tree.forceRenderingOff = false;
            }
        }

        [UnityTest]
        public IEnumerator SouthRampIsClearAfterZoom()
        {
            var focus = new Vector3(15, 32, 2);
            yield return Frame("south", new Vector3(19.57f, 23.09f, 0), 10);
            yield return Frame(null, focus, 60);
            yield return Frame("approach", focus, 15);
            Assert.Zero(BlockedRampPixels());
        }

        private int TreeCoverage(string name, bool far, bool[] mask = null)
        {
            var trees = Trees();
            Assert.IsNotEmpty(trees);
            Assert.IsTrue(trees.All(r => (r.name == "TreeSilhouettes") == far), name);
            try
            {
                var scene = RenderPixels(Path.Combine(Output("canopy"), name + ".png"), 540, 960);
                foreach (var tree in trees) tree.forceRenderingOff = true;
                var ground = RenderPixels(null, 540, 960);
                int visible = 0;
                for (int i = 0; i < scene.Length; i++)
                {
                    bool tree = Different(scene[i], ground[i]);
                    if (tree) visible++;
                    if (mask != null) mask[i] = tree;
                }
                Assert.Greater(visible, 1000, name);
                File.AppendAllText(Path.Combine(Output("canopy"), "coverage.csv"),
                    $"{name},{visible},{scene.Length}\n");
                return visible;
            }
            finally { foreach (var tree in trees) tree.forceRenderingOff = false; }
        }

        private IEnumerator ForestView(Vector3 target, float size)
        {
            world.FlyTo(target, size, BiomeWorldStreaming.FocusTarget.Empty);
            double deadline = Now + 12;
            yield return null;
            while (!world.ViewReady && Now < deadline) yield return null;
            Assert.IsTrue(world.ViewReady);
            Assert.That(view.orthographicSize, Is.EqualTo(size).Within(.05f));
            yield return null;
        }

        [UnityTest, Explicit("Inspect the snow pass while toggling only the tree road mask")]
        public IEnumerator SnowPassTreeClearance()
        {
            var target = new Vector3(662, 0, 598);
            yield return ForestView(target, 28);
            view.transform.rotation = Quaternion.Euler(45, 0, 0);
            view.transform.position = target - view.transform.forward * 220;
            yield return null;
            var trees = Trees();
            Assert.IsNotEmpty(trees);
            var original = trees.Select(r =>
            {
                var block = new MaterialPropertyBlock();
                r.GetPropertyBlock(block);
                return block;
            }).ToArray();
            var folder = Output("snow-clearance");
            var normal = RenderPixels(Path.Combine(folder, "normal.png"), 540, 960);
            try
            {
                var block = new MaterialPropertyBlock();
                foreach (var tree in trees)
                {
                    tree.GetPropertyBlock(block);
                    block.SetFloat("_HillRoadActive", 0);
                    tree.SetPropertyBlock(block);
                }
                var off = RenderPixels(Path.Combine(folder, "without-road-mask.png"), 540, 960);
                int changed = 0;
                for (int y = 120; y < 208; y++)
                for (int x = 94; x < 156; x++)
                {
                    int i = (959 - y) * 540 + x;
                    if (Different(normal[i], off[i])) changed++;
                }
                File.WriteAllText(Path.Combine(folder, "difference.txt"), changed.ToString());
            }
            finally
            {
                for (int i = 0; i < trees.Length; i++)
                    trees[i].SetPropertyBlock(original[i]);
            }
        }

        [UnityTest]
        public IEnumerator CrownShapesSurviveBothApproachesToTheSameZoom()
        {
            // Equal total coverage alone also passes when cones replace branched trees.
            var near = new bool[540 * 960];
            var far = new bool[near.Length];
            string csv = Path.Combine(Output("canopy-shapes"), "overlap.csv");
            File.WriteAllText(csv, "site,near,far,intersection,union\n");
            foreach (var (key, center) in new[]
            {
                ("creek", new Vector3(-16, 0, -18)), ("snow", new Vector3(662, 0, 598)),
                ("rice", new Vector3(0, 0, 960)), ("sand", new Vector3(653, 0, 382))
            })
            {
                yield return ForestView(center, 48);
                yield return ForestView(center, 50);
                var position = view.transform.position;
                int n = TreeCoverage(key + "-near", false, near);
                yield return ForestView(center, 60);
                yield return ForestView(center, 50);
                Assert.Less(Vector3.Distance(position, view.transform.position), .01f, key);
                int f = TreeCoverage(key + "-far", true, far);
                int overlap = 0;
                for (int i = 0; i < near.Length; i++)
                    if (near[i] && far[i]) overlap++;
                int union = n + f - overlap;
                File.AppendAllText(csv, $"{key},{n},{f},{overlap},{union}\n");
                Assert.GreaterOrEqual((float)overlap / union, .80f, key + " canopy overlap");
            }
        }

        [UnityTest]
        public IEnumerator CanopyAtSameZoomFromBothDirections()
        {
            // H=50 is inside the hysteresis band. Approach it from both sides
            // to compare the two production LODs at identical scale.
            var valley = new Vector3(0, 0, 384);
            File.WriteAllText(Path.Combine(Output("canopy"), "coverage.csv"), "view,treePixels,framePixels\n");
            yield return ForestView(valley, 48);
            yield return ForestView(valley, 50);
            int near = TreeCoverage("valley-near", false);
            yield return ForestView(valley, 60);
            TreeCoverage("valley-far", true);
            yield return ForestView(valley, 50);
            int far = TreeCoverage("valley-return", true);
            yield return ForestView(valley, 48);
            Assert.IsTrue(Trees().Any(r => r.name.StartsWith("Grove")));
            yield return ForestView(new Vector3(528, 0, 1152), 60);
            TreeCoverage("snow-far", true);
            Assert.That((float)far / near, Is.InRange(.90f, 1.10f),
                $"Creek H=50 far/near visible pixels {far}/{near}");
        }

        // A solid atlas makes the entire quad observable, including the part that
        // would be invisible with the cutout texture. Keep the actual site uniforms.
        [Test]
        public void RidgeBoundaryRejectsWholeGrassCards()
        {
            Vector4 site = Shader.GetGlobalVector("_RidgeSite");
            Assert.Greater(site.z, 0);
            var eye = new GameObject("Grass boundary camera").AddComponent<Camera>();
            var card = new GameObject("Grass boundary card", typeof(MeshFilter), typeof(MeshRenderer));
            var mesh = new Mesh();
            var paint = new Material(Shader.Find("Sanguo/TerrainLab/Cutout"));
            try
            {
                eye.enabled = false;
                eye.orthographic = true;
                eye.orthographicSize = 1.5f;
                eye.clearFlags = CameraClearFlags.SolidColor;
                eye.backgroundColor = Color.black;
                eye.farClipPlane = 10f;
                eye.allowMSAA = false;
                // The production card has its width along XZ (0.835, 0.55).
                var side = new Vector3(.835f, 0, .55f);
                mesh.vertices = new[] { -side, side, side + Vector3.up, -side + Vector3.up };
                mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
                mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                paint.SetTexture("_Atlas", Texture2D.whiteTexture);
                paint.SetFloat("_HillRoadActive", 0);
                card.GetComponent<MeshFilter>().sharedMesh = mesh;
                card.GetComponent<MeshRenderer>().sharedMaterial = paint;

                int VisiblePixels(float offset)
                {
                    // Above the scene, isolated from terrain occlusion and ground clipping.
                    card.transform.position = new Vector3(site.x + site.z + offset, 100, site.y);
                    eye.transform.position = card.transform.position + Vector3.up * .5f - eye.transform.forward * 4;
                    Texture2D image = CameraEvidenceCapture.Capture(eye, 128, 128);
                    try { return image.GetPixels32().Count(c => c.r > 128); }
                    finally { Object.Destroy(image); }
                }

                for (int slot = 0; slot < 4; slot++)
                {
                    float left = (slot * 256 + 6) / 1024f;
                    float right = left + 244 / 1024f;
                    mesh.uv = new[] { new Vector2(left, .025f), new Vector2(right, .025f),
                        new Vector2(right, .975f), new Vector2(left, .975f) };
                    eye.transform.rotation = Quaternion.Euler(45, 0, 0);
                    int outside = VisiblePixels(2f);
                    Assert.Greater(outside, 500, "Visible control, atlas cell " + slot);
                    Assert.AreEqual(outside, VisiblePixels(.9f), 12, "Card just outside " + slot);
                    Assert.Zero(VisiblePixels(-1f), "Card inside " + slot);
                    Assert.Zero(VisiblePixels(.3f), "Clipped card with centre outside " + slot);
                    Assert.Zero(VisiblePixels(-.3f), "Clipped card with centre inside " + slot);
                }
            }
            finally
            {
                Object.Destroy(eye.gameObject);
                Object.Destroy(card);
                Object.Destroy(mesh);
                Object.Destroy(paint);
            }
        }

        [UnityTest]
        public IEnumerator VisitFourCitiesAndReloadTheSnowTile()
        {
            var hud = WorldHudLayout.Current;
            var root = GameObject.Find("Frontier and ridge").transform;
            var session = troops.Session;
            var site = city.Position;
            void Press(Rect rect)
            {
                Vector2 p = new(rect.center.x, Screen.height - rect.center.y);
                Assert.IsTrue(city.OverButton(p));
                Assert.IsTrue(city.PressButton(p));
            }
            var textures = new System.Collections.Generic.HashSet<Texture>();
            foreach (int i in new[] { 1, 2, 3, 0, 1 })
            {
                var landmark = troops.Arena.systemCities[i];
                Press(hud.CityDirectory);
                if (i == 1 && textures.Count == 0 && !Application.isBatchMode)
                    yield return CaptureGameView("landmarks", "directory");
                Press(hud.Landmark(i));
                yield return null;
                double deadline = Now + 15;
                while (!world.ViewReady && Now < deadline) yield return null;
                Assert.IsTrue(world.ViewReady, landmark.DisplayName);
                Assert.AreSame(session, troops.Session);
                Assert.AreEqual(site, city.Position);
                Assert.IsFalse(city.Inside);
                Assert.AreEqual(BiomeWorldStreaming.FocusTarget.SystemCity, world.Target);
                Assert.Less(Vector2.Distance(new Vector2(world.Focus.x, world.Focus.z), landmark.Center), 8);
                var body = root.Find(i == 0 ? "Citadel" : "Citadel " + landmark.Art).GetComponent<MeshRenderer>();
                var material = body.sharedMaterial;
                Assert.AreEqual("Sanguo/Frontier Painted", material.shader.name);
                Assert.AreEqual(1024, material.mainTexture.width);
                // Cast shadows extend the citadel bounds asymmetrically. Use the live
                // passage for alignment and check that the wall vertices fit the body.
                var gate = landmark.Parts.Single(p => p.Kind == RegionKind.Passage).Polygon;
                var panel = root.Find(i == 0 ? "Door" : "Door " + landmark.Art).GetComponent<MeshRenderer>();
                var point = panel.bounds.center;
                Assert.Less(Vector2.Distance(new Vector2(point.x, point.z), (gate[0] + gate[2]) * .5f), 2);
                foreach (Vector2 corner in landmark.Corners)
                    Assert.IsTrue(body.bounds.Contains(new Vector3(corner.x, body.bounds.center.y, corner.y)));
                if (i > 0)
                {
                    var block = new MaterialPropertyBlock();
                    Assert.IsTrue(Trees().Any(r =>
                    {
                        r.GetPropertyBlock(block);
                        var mask = block.GetVector("_FrontierSite");
                        return mask.z > 21 && Vector2.Distance(new Vector2(mask.x, mask.y), landmark.Center) < .01f;
                    }), landmark.DisplayName + " streamed vegetation mask");
                }
                if (textures.Add(material.mainTexture))
                    CameraEvidenceCapture.Save(view, Path.Combine(Output("landmarks"), landmark.Definition.cityId + ".png"), 720, 1280);
            }
            Assert.AreEqual(4, textures.Count);
        }

        [UnityTest]
        public IEnumerator PortraitViews()
        {
            const string gate = "frontier:south";
            var fortress = troops.Arena.systemCities[0];
            Vector2 origin = new(troops.Arena.OriginX, troops.Arena.OriginZ);
            var opening = fortress.Parts.Single(part => part.Kind == RegionKind.Passage).Polygon;
            var mid = (opening[0] + opening[2]) * .5f - origin;
            var entrance = new Vector3(mid.x, mid.y, 2);
            yield return Frame("city", (Vector3)(fortress.Center - origin) + Vector3.forward * 2, 44);
            var root = GameObject.Find("Frontier and ridge").transform;
            var door = root.Find("Door").GetComponent<MeshRenderer>();
            var cityWall = root.Find("Citadel").GetComponent<MeshRenderer>();
            var ridge = root.Find("Terrace").GetComponent<MeshRenderer>();
            Assert.AreEqual("Sanguo/Frontier Painted", cityWall.sharedMaterial.shader.name);
            Assert.AreEqual(1024, cityWall.sharedMaterial.mainTexture.width);
            Assert.AreSame(cityWall.sharedMaterial, door.sharedMaterial);
            Assert.AreSame(cityWall.sharedMaterial, ridge.sharedMaterial);
            // The projected shadows extend past the walls. Compare to the walkable opening.
            Assert.Greater(cityWall.bounds.size.x, 41);
            Assert.That(door.bounds.min.x, Is.EqualTo(opening.Min(p => p.x)).Within(.01f));
            Assert.That(door.bounds.max.x, Is.EqualTo(opening.Max(p => p.x)).Within(.01f));
            Assert.That(door.bounds.center.z, Is.InRange(opening.Min(p => p.y), opening.Max(p => p.y)));
            Assert.Greater(ridge.bounds.center.x, troops.WorldPoint(new Vector3(15, 32)).x, "Side rock should be east");
            Assert.IsFalse(door.gameObject.activeSelf);
            yield return Frame("open", entrance, 10);
            Assert.IsTrue(troops.Session.nav.RequestGateStatus(gate, GateStatus.Closed));
            yield return Frame("closed", entrance, 10);
            Assert.IsTrue(door.gameObject.activeSelf);
            Assert.IsTrue(troops.Session.nav.RequestGateStatus(gate, GateStatus.Open));
            var focus = new Vector3(15, 32, 2);
            yield return Frame("ridge", focus, 15);
            Assert.IsFalse(door.gameObject.activeSelf);
            yield return Frame("ridge-pan", focus + 2 * Vector3.right, 15);
            yield return Frame(null, focus, 43);
            bool HasCover() => Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                .Any(r => r.name == "GroundCover" && r.enabled);
            Assert.IsFalse(HasCover(), "Ground cover at H = 43");
            yield return Frame(null, focus, 15);
            Assert.IsTrue(HasCover(), "Ground cover must return after zooming back in");
            var reference = new Texture2D(2, 2);
            var actual = CameraEvidenceCapture.Capture(view, 720, 1280);
            try
            {
                Assert.IsTrue(reference.LoadImage(File.ReadAllBytes(Path.Combine(Output("frontier"), "ridge.png"))));
                // Exclude moving units and the HUD. Compare the two former cut edges.
                Color[] before = reference.GetPixels(470, 850, 245, 120);
                Color[] after = actual.GetPixels(470, 850, 245, 120);
                int changed = before.Zip(after, (a, b) => Mathf.Abs(a.g - b.g)).Count(v => v > .05f);
                Assert.Less(changed, before.Length / 100, "Unstable right edge after zoom");
            }
            finally
            {
                Object.Destroy(reference);
                Object.Destroy(actual);
            }
        }
    }
}
#endif
