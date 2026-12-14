using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Koddan ızgara şehir haritası kurar (testler ve şehir dosyası yoksa yedek). Gerçek İstanbul haritası
    /// Tools/baker ile üretilir; bu sınıf aynı veri modelini kullanır.
    /// </summary>
    public static class CityMapBuilder
    {
        /// <param name="cols">sütun sayısı (düğüm)</param>
        /// <param name="rows">satır sayısı (düğüm)</param>
        /// <param name="spacing">blok aralığı (m)</param>
        /// <param name="districtCols">ilçeleri x eksenine göre böler</param>
        public static CityMap CreateGrid(int cols, int rows, float spacing, int districtCount, string[] districtKeys = null, bool signals = true)
        {
            var map = new CityMap { CityId = "test" };
            var nodes = new List<MapNode>();
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++)
                {
                    int d = Math.Min(districtCount - 1, x * districtCount / cols);
                    bool interior = x > 0 && y > 0 && x < cols - 1 && y < rows - 1;
                    var flags = signals && interior && (x + y) % 2 == 0 ? NodeFlags.Signal : NodeFlags.None;
                    nodes.Add(new MapNode { Pos = new Vec2(x * spacing, y * spacing), District = (byte)d, Flags = flags });
                }
            // havalimanı çıkışı: sağ alt köşeden dışarı uzanan yol
            int exitNode = nodes.Count;
            nodes.Add(new MapNode { Pos = new Vec2((cols - 1) * spacing + spacing, 0), District = (byte)(districtCount - 1), Flags = NodeFlags.AirportExit | NodeFlags.MapEdge });
            map.Nodes = nodes.ToArray();
            var roads = new List<MapRoad>();
            int Id(int x, int y) => y * cols + x;
            void AddRoad(int a, int b, RoadFlags f)
            {
                var r = new MapRoad
                {
                    Id = roads.Count, A = a, B = b, District = map.Nodes[a].District, Flags = f, Speed = (f & RoadFlags.Avenue) != 0 ? 12f : 10f,
                    Points = new[] { map.Nodes[a].Pos, map.Nodes[b].Pos },
                };
                r.Prepare();
                roads.Add(r);
            }
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++)
                {
                    if (x + 1 < cols) AddRoad(Id(x, y), Id(x + 1, y), y == 0 ? RoadFlags.Avenue : RoadFlags.None);
                    if (y + 1 < rows) AddRoad(Id(x, y), Id(x, y + 1), RoadFlags.None);
                }
            AddRoad(Id(cols - 1, 0), exitNode, RoadFlags.Avenue | RoadFlags.NoPedestrians);
            map.Roads = roads.ToArray();
            map.MinX = -spacing; map.MinY = -spacing; map.MaxX = cols * spacing + spacing; map.MaxY = rows * spacing;
            map.Districts = new MapDistrict[districtCount];
            for (int d = 0; d < districtCount; d++)
            {
                float x0 = d * (cols - 1) * spacing / districtCount - spacing * 0.5f;
                float x1 = (d + 1) * (cols - 1) * spacing / districtCount + spacing * 0.5f;
                map.Districts[d] = new MapDistrict
                {
                    Index = d,
                    Key = districtKeys != null && d < districtKeys.Length ? districtKeys[d] : "d" + d,
                    Center = new Vec2((x0 + x1) * 0.5f, rows * spacing * 0.5f),
                    Rects = new[] { new MapRect { X0 = x0, Y0 = -spacing, X1 = x1, Y1 = rows * spacing } },
                };
            }
            // her yolun iki yanına kapılar
            var spots = new List<MapSpot>();
            var kinds = new[] { SpotKind.Residential, SpotKind.Business, SpotKind.Shopping, SpotKind.Residential, SpotKind.Tourism, SpotKind.Hotel, SpotKind.Nightlife, SpotKind.Hospital };
            int k = 0;
            foreach (var r in map.Roads)
            {
                if ((r.Flags & RoadFlags.NoPedestrians) != 0) continue;
                for (int side = 0; side < 2; side++)
                {
                    float s = r.Length * 0.5f;
                    var p = r.SidePoint(s, side, CityMap.SidewalkOuter + 1.5f);
                    spots.Add(new MapSpot { Kind = kinds[k++ % kinds.Length], District = r.District, Road = r.Id, Side = (byte)side, S = s, Door = p, Weight = 1f });
                }
            }
            map.Spots = spots.ToArray();
            var fac = new List<MapFacility>();
            for (int d = 0; d < districtCount; d++)
            {
                // ilçedeki ilk yatay iç yola garaj, ikinciye benzinlik/şarj
                int found = 0;
                foreach (var r in map.Roads)
                {
                    if (r.District != d || (r.Flags & RoadFlags.NoPedestrians) != 0) continue;
                    var kind = found == 0 ? FacilityKind.Garage : (found == 1 ? FacilityKind.Fuel : (found == 2 ? FacilityKind.Charger : FacilityKind.BusStop));
                    fac.Add(new MapFacility { Kind = kind, District = (byte)d, Road = r.Id, Side = 0, S = r.Length * 0.35f, Pos = r.SidePoint(r.Length * 0.35f, 0, CityMap.SidewalkOuter + 3f) });
                    if (++found >= 4) break;
                }
            }
            map.Facilities = fac.ToArray();
            map.Landmarks = Array.Empty<MapLandmark>();
            map.AirportExits = new[] { new AirportExit { Node = exitNode, Key = "airport" } };
            map.FinishBuild();
            return map;
        }
    }
}
