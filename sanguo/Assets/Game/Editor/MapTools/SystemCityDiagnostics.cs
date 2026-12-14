using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Editor
{
    public static class SystemCityDiagnostics
    {
        public static void Write(SystemCityGeometry city, string folder)
        {
            Directory.CreateDirectory(folder);
            string Point(Vector2 v)
            {
                Vector2 d = (v - city.Center) * 25;
                return (320+d.x).ToString("F2", CultureInfo.InvariantCulture) + "," +
                    (320-d.y).ToString("F2", CultureInfo.InvariantCulture);
            }
            var model = city.Definition;
            foreach (string layer in new[] { "footprint", "obstacles", "edges", "surfaces", "graybox" })
            {
                var svg = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 640 665'><rect width='640' height='665' fill='#f4f4ef'/>");
                void Poly(IEnumerable<Vector2> ring, string color) =>
                    svg.Append($"<polygon points='{string.Join(" ",ring.Select(Point))}' fill='{color}' stroke='#40505a' stroke-width='.8'/>");
                if (layer == "footprint")
                {
                    foreach (var cell in model.footprint.At(model.worldHex.Cell))
                    {
                        var center = GridSpec.World.Center(cell);
                        Poly(Enumerable.Range(0,6).Select(i =>
                        {
                            float angle = (i+.5f)*Mathf.PI/3;
                            return center + new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))/Mathf.Sqrt(3);
                        }), "#d2e7dd");
                    }
                }
                else foreach (var part in city.Parts)
                {
                    var color = part.Kind switch
                    {
                        RegionKind.Stair => "#e9b65e",
                        RegionKind.Passage => "#84cfb4",
                        RegionKind.Wall => "#7999b3",
                        _ => "#484e50"
                    };
                    if (layer == "graybox") color = part.Kind.HasValue ? "#acb1b5" : "#74787c";
                    if (layer == "obstacles") color = part.Kind == RegionKind.Passage ? "#eafff2" :
                        part.Kind.HasValue ? "#e7b19a" : "#a63933";
                    Poly(part.Polygon,color);
                }
                if (layer == "edges")
                {
                    foreach (var edge in city.OpenEdges)
                        svg.Append($"<polyline points='{Point(edge.A)} {Point(edge.B)}' fill='none' stroke='#144e37' stroke-width='6'/>");
                    foreach (var p in city.Clearance)
                    {
                        var pair = Point(p).Split(',');
                        svg.Append($"<circle cx='{pair[0]}' cy='{pair[1]}' r='12.5' fill='#fff' stroke='#194836' stroke-width='2'/>");
                    }
                }
                svg.Append($"<text x='24' y='640' font-size='18' fill='#253539'>{model.cityId} / {layer} / {model.footprint.Count} cells / 25 px per unit</text></svg>");
                File.WriteAllText(Path.Combine(folder, layer + ".svg"),svg.ToString());
            }
        }
    }
}
