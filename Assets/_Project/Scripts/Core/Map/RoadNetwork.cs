using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    public enum SegKind : byte { Lane = 0, Connector = 1 }
    public enum TurnKind : byte { Straight = 0, Left = 1, Right = 2, UTurn = 3 }
    public enum SignalState : byte { Green = 0, Yellow = 1, Red = 2 }

    public struct Segment
    {
        public SegKind Kind;
        public int Road;          // şerit: yol no; bağlantı: -1
        public int Dir;           // şerit: 0 = A→B, 1 = B→A
        public int StartNode, EndNode;
        public int FromLane, ToLane;
        public TurnKind Turn;
        public float Length, Speed;
        public int PtStart, PtCount;
        public int Axis;          // şerit: varış kavşağındaki ışık ekseni (0/1), -1 ışıksız
        public byte District;
        public bool Enabled;
        public float RoadS0;      // şerit: başlangıcın yol orta çizgisindeki s değeri
    }

    /// <summary>Kavşak: ışık fazı, bağlantı eğrileri arası çakışma tablosu ve rezervasyonlar.</summary>
    public sealed class Junction
    {
        public int Node;
        public Vec2 Pos;
        public bool Signal;
        public int[] Incoming = Array.Empty<int>();
        public int[] Outgoing = Array.Empty<int>();
        public int[] Connectors = Array.Empty<int>();
        public bool[] Conflict = Array.Empty<bool>();
        public readonly Dictionary<int, int> LocalIndex = new Dictionary<int, int>();
        public int Phase;
        public float PhaseTime;
        public float Green0 = 13f, Green1 = 13f;
        public const float Yellow = 2.5f, AllRed = 1.5f;
        public readonly List<int> ResConn = new List<int>(8);
        public readonly List<int> ResVeh = new List<int>(8);

        public float PhaseLength(int phase)
        {
            switch (phase)
            {
                case 0: return Green0;
                case 3: return Green1;
                case 1: case 4: return Yellow;
                default: return AllRed;
            }
        }

        public SignalState StateFor(int axis)
        {
            if (!Signal || axis < 0) return SignalState.Green;
            if (axis == 0) return Phase == 0 ? SignalState.Green : (Phase == 1 ? SignalState.Yellow : SignalState.Red);
            return Phase == 3 ? SignalState.Green : (Phase == 4 ? SignalState.Yellow : SignalState.Red);
        }

        public void Tick(float dt)
        {
            if (!Signal) return;
            PhaseTime += dt;
            float len = PhaseLength(Phase);
            while (PhaseTime >= len)
            {
                PhaseTime -= len;
                Phase = (Phase + 1) % 6;
                len = PhaseLength(Phase);
            }
        }

        public bool ConflictsWithReserved(int connector)
        {
            if (!LocalIndex.TryGetValue(connector, out int li)) return false;
            int n = Connectors.Length;
            for (int k = 0; k < ResConn.Count; k++)
            {
                int other = ResConn[k];
                if (other == li) continue;
                if (Conflict[li * n + other]) return true;
            }
            return false;
        }

        public int CountReservedInto(int toLane, RoadNetwork net)
        {
            int c = 0;
            for (int k = 0; k < ResConn.Count; k++)
                if (net.Segments[Connectors[ResConn[k]]].ToLane == toLane) c++;
            return c;
        }

        public void Reserve(int connector, int vehicle)
        {
            if (!LocalIndex.TryGetValue(connector, out int li)) return;
            for (int k = 0; k < ResVeh.Count; k++) if (ResVeh[k] == vehicle) { ResConn[k] = li; return; }
            ResConn.Add(li);
            ResVeh.Add(vehicle);
        }

        public void Release(int vehicle)
        {
            for (int k = ResVeh.Count - 1; k >= 0; k--)
                if (ResVeh[k] == vehicle) { ResVeh.RemoveAt(k); ResConn.RemoveAt(k); }
        }

        public bool HasReservation(int vehicle)
        {
            for (int k = 0; k < ResVeh.Count; k++) if (ResVeh[k] == vehicle) return true;
            return false;
        }
    }

    /// <summary>
    /// Haritadan simülasyon grafiği: her yol için iki şerit (sağdan trafik), kavşaklarda Bezier bağlantı eğrileri,
    /// ışık eksenleri ve çakışma tabloları. Tüm geometri tek bir nokta dizisinde tutulur (bellek dostu).
    /// </summary>
    public sealed class RoadNetwork
    {
        public readonly CityMap Map;
        public Segment[] Segments;
        public int LaneCount;
        public Junction[] Junctions;
        public int[][] SegOut;            // şerit → çıkan bağlantılar; bağlantı → [hedef şerit]
        public Vec2[] Pts;
        public float[] Cum;
        public float MaxSpeed = 1f;

        private readonly List<Vec2> _pts = new List<Vec2>(8192);
        private readonly List<float> _cum = new List<float>(8192);

        public RoadNetwork(CityMap map)
        {
            Map = map;
            Build();
        }

        public static int LaneId(int road, int dir) => road * 2 + dir;

        private float TrimFor(int node)
        {
            int deg = Map.Degree(node);
            if (deg >= 3) return CityMap.JunctionTrim;
            if (deg == 2) return CityMap.BendTrim;
            return 1.0f;
        }

        private void Build()
        {
            var roads = Map.Roads;
            LaneCount = roads.Length * 2;
            var segs = new List<Segment>(LaneCount * 3);
            _buildSegs = segs;
            for (int r = 0; r < roads.Length; r++)
            {
                var road = roads[r];
                float tA = TrimFor(road.A), tB = TrimFor(road.B);
                float maxTrim = Math.Max(0.5f, road.Length - 2f);
                if (tA + tB > maxTrim) { float k = maxTrim / (tA + tB); tA *= k; tB *= k; }
                bool oneWay = (road.Flags & RoadFlags.OneWay) != 0;
                float offset = oneWay ? 0f : CityMap.LaneOffset;
                for (int dir = 0; dir < 2; dir++)
                {
                    var seg = new Segment
                    {
                        Kind = SegKind.Lane,
                        Road = r,
                        Dir = dir,
                        StartNode = dir == 0 ? road.A : road.B,
                        EndNode = dir == 0 ? road.B : road.A,
                        FromLane = -1,
                        ToLane = -1,
                        Speed = road.Speed,
                        Axis = -1,
                        District = road.District,
                        Enabled = dir == 0 || !oneWay,
                        RoadS0 = dir == 0 ? tA : road.Length - tB,
                    };
                    seg.PtStart = _pts.Count;
                    if (dir == 0) AddOffsetPolyline(road, tA, road.Length - tB, offset);
                    else AddOffsetPolyline(road, road.Length - tB, tA, -offset);
                    seg.PtCount = _pts.Count - seg.PtStart;
                    seg.Length = _cum[_pts.Count - 1];
                    segs.Add(seg);
                    MaxSpeed = Math.Max(MaxSpeed, road.Speed);
                }
            }

            Junctions = new Junction[Map.Nodes.Length];
            var outLists = new List<int>[LaneCount];
            for (int i = 0; i < LaneCount; i++) outLists[i] = new List<int>(4);
            var conOut = new List<int[]>();
            for (int n = 0; n < Map.Nodes.Length; n++)
            {
                var j = new Junction { Node = n, Pos = Map.Nodes[n].Pos, Signal = (Map.Nodes[n].Flags & NodeFlags.Signal) != 0 && Map.Degree(n) >= 3 };
                Junctions[n] = j;
                var inc = new List<int>(4);
                var outg = new List<int>(4);
                foreach (int r in Map.NodeRoads[n])
                {
                    var road = roads[r];
                    for (int dir = 0; dir < 2; dir++)
                    {
                        int lane = LaneId(r, dir);
                        if (!segs[lane].Enabled) continue;
                        if (segs[lane].EndNode == n) inc.Add(lane);
                        if (segs[lane].StartNode == n) outg.Add(lane);
                    }
                    if (road.A == road.B) continue;
                }
                j.Incoming = inc.ToArray();
                j.Outgoing = outg.ToArray();
                int deg = Map.Degree(n);
                var cons = new List<int>(8);
                foreach (int a in inc)
                {
                    var la = segs[a];
                    LaneEnd(a, out Vec2 p0, out Vec2 d0);
                    foreach (int b in outg)
                    {
                        var lb = segs[b];
                        bool uturn = lb.Road == la.Road;
                        if (uturn && deg > 1) continue;
                        LaneStart(b, out Vec2 p3, out Vec2 d3);
                        float ang = (float)(Math.Atan2(Vec2.Cross(d0, d3), Vec2.Dot(d0, d3)) * 180.0 / Math.PI);
                        TurnKind turn = uturn || Math.Abs(ang) > 150f ? TurnKind.UTurn : (ang > 25f ? TurnKind.Left : (ang < -25f ? TurnKind.Right : TurnKind.Straight));
                        var c = new Segment
                        {
                            Kind = SegKind.Connector,
                            Road = -1,
                            Dir = 0,
                            StartNode = n,
                            EndNode = n,
                            FromLane = a,
                            ToLane = b,
                            Turn = turn,
                            Axis = -1,
                            District = Map.Nodes[n].District,
                            Enabled = true,
                            Speed = turn == TurnKind.Straight ? Math.Min(la.Speed, lb.Speed) : Math.Min(6.5f, Math.Min(la.Speed, lb.Speed)),
                        };
                        float dist = Vec2.Distance(p0, p3);
                        float ctrl = turn == TurnKind.UTurn ? 4.5f : (turn == TurnKind.Straight ? dist / 3f : dist * 0.55f);
                        c.PtStart = _pts.Count;
                        AddBezier(p0, p0 + d0 * ctrl, p3 - d3 * ctrl, p3, 10);
                        c.PtCount = _pts.Count - c.PtStart;
                        c.Length = _cum[_pts.Count - 1];
                        int id = segs.Count;
                        segs.Add(c);
                        cons.Add(id);
                        outLists[a].Add(id);
                    }
                }
                j.Connectors = cons.ToArray();
                for (int k = 0; k < j.Connectors.Length; k++) j.LocalIndex[j.Connectors[k]] = k;
            }
            Segments = segs.ToArray();
            Pts = _pts.ToArray();
            Cum = _cum.ToArray();
            _buildSegs = null;

            SegOut = new int[Segments.Length][];
            for (int i = 0; i < Segments.Length; i++)
            {
                if (Segments[i].Kind == SegKind.Lane) SegOut[i] = outLists[i].ToArray();
                else SegOut[i] = new[] { Segments[i].ToLane };
            }

            // ışık eksenleri ve çakışmalar
            foreach (var j in Junctions)
            {
                if (j.Signal && j.Incoming.Length > 0)
                {
                    LaneEnd(j.Incoming[0], out _, out Vec2 refDir);
                    foreach (int lane in j.Incoming)
                    {
                        LaneEnd(lane, out _, out Vec2 d);
                        Segments[lane].Axis = Math.Abs(Vec2.Dot(d, refDir)) > 0.7f ? 0 : 1;
                    }
                    // kavşaklar aynı anda yeşile dönmesin: düğüme göre faz kaydırma
                    float cycle = j.Green0 + j.Green1 + 2 * (Junction.Yellow + Junction.AllRed);
                    float off = (float)(Rng.Hash((ulong)j.Node, 77) % 1000) / 1000f * cycle;
                    j.Tick(off);
                }
                int n = j.Connectors.Length;
                j.Conflict = new bool[n * n];
                for (int a = 0; a < n; a++)
                {
                    for (int b = a + 1; b < n; b++)
                    {
                        var sa = Segments[j.Connectors[a]];
                        var sb = Segments[j.Connectors[b]];
                        bool c = false;
                        if (sa.ToLane == sb.ToLane) c = true;
                        else if (sa.FromLane != sb.FromLane) c = PolylinesIntersect(sa, sb);
                        j.Conflict[a * n + b] = c;
                        j.Conflict[b * n + a] = c;
                    }
                }
            }
        }

        private void AddOffsetPolyline(MapRoad road, float s0, float s1, float offset)
        {
            // örnek noktaları: s0, aradaki köşe noktaları, s1 (azalan yönde de çalışır)
            var ss = new List<float>(road.Points.Length + 2) { s0 };
            bool asc = s1 >= s0;
            if (asc) { for (int i = 1; i < road.Points.Length - 1; i++) if (road.Cum[i] > s0 + 0.05f && road.Cum[i] < s1 - 0.05f) ss.Add(road.Cum[i]); }
            else { for (int i = road.Points.Length - 2; i >= 1; i--) if (road.Cum[i] < s0 - 0.05f && road.Cum[i] > s1 + 0.05f) ss.Add(road.Cum[i]); }
            ss.Add(s1);
            float acc = 0f;
            Vec2 prev = default;
            for (int k = 0; k < ss.Count; k++)
            {
                float s = ss[k];
                Vec2 p = road.Eval(s, out Vec2 d);
                // köşede iki parçanın ortalama normali (gönye)
                int vi = Array.IndexOf(road.Cum, s);
                Vec2 n = d.RightPerp;
                float miter = 1f;
                if (vi > 0 && vi < road.Points.Length - 1)
                {
                    Vec2 d1 = (road.Points[vi] - road.Points[vi - 1]).Normalized;
                    Vec2 d2 = (road.Points[vi + 1] - road.Points[vi]).Normalized;
                    Vec2 avg = (d1 + d2).Normalized;
                    if (avg.SqrLength < 1e-6f) avg = d2;
                    n = avg.RightPerp;
                    float cos = Vec2.Dot(avg, d2);
                    miter = 1f / Math.Max(0.5f, cos);
                }
                Vec2 q = p + n * (offset * miter);
                if (k > 0) acc += Vec2.Distance(prev, q);
                _pts.Add(q);
                _cum.Add(acc);
                prev = q;
            }
        }

        private void AddBezier(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, int steps)
        {
            float acc = 0f;
            Vec2 prev = p0;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps, u = 1f - t;
                Vec2 q = p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t);
                if (i > 0) acc += Vec2.Distance(prev, q);
                _pts.Add(q);
                _cum.Add(acc);
                prev = q;
            }
        }

        private bool PolylinesIntersect(Segment a, Segment b)
        {
            for (int i = 0; i < a.PtCount - 1; i++)
            {
                Vec2 a0 = Pts[a.PtStart + i], a1 = Pts[a.PtStart + i + 1];
                for (int k = 0; k < b.PtCount - 1; k++)
                    if (Vec2.SegmentsIntersect(a0, a1, Pts[b.PtStart + k], Pts[b.PtStart + k + 1])) return true;
            }
            return false;
        }

        public void LaneEnd(int seg, out Vec2 pos, out Vec2 dir)
        {
            if (Segments == null) { BuildEnd(_buildSegs[seg], out pos, out dir); return; }
            ref Segment sg = ref Segments[seg];
            pos = Pts[sg.PtStart + sg.PtCount - 1];
            dir = (Pts[sg.PtStart + sg.PtCount - 1] - Pts[sg.PtStart + sg.PtCount - 2]).Normalized;
        }

        public void LaneStart(int seg, out Vec2 pos, out Vec2 dir)
        {
            if (Segments == null) { BuildStart(_buildSegs[seg], out pos, out dir); return; }
            ref Segment sg = ref Segments[seg];
            pos = Pts[sg.PtStart];
            dir = (Pts[sg.PtStart + 1] - Pts[sg.PtStart]).Normalized;
        }

        // Kurulum sırasında (Segments/Pts henüz dizi değilken) liste üzerinden okuma
        private List<Segment> _buildSegs;

        private void BuildEnd(Segment sg, out Vec2 pos, out Vec2 dir)
        {
            pos = _pts[sg.PtStart + sg.PtCount - 1];
            dir = (_pts[sg.PtStart + sg.PtCount - 1] - _pts[sg.PtStart + sg.PtCount - 2]).Normalized;
        }

        private void BuildStart(Segment sg, out Vec2 pos, out Vec2 dir)
        {
            pos = _pts[sg.PtStart];
            dir = (_pts[sg.PtStart + 1] - _pts[sg.PtStart]).Normalized;
        }

        /// <summary>Parça üzerindeki s mesafesinde konum ve yön.</summary>
        public Vec2 Eval(int seg, float s, out Vec2 dir)
        {
            ref Segment sg = ref Segments[seg];
            int a = sg.PtStart, n = sg.PtCount;
            if (s <= 0f) { dir = (Pts[a + 1] - Pts[a]).Normalized; return Pts[a]; }
            if (s >= sg.Length) { dir = (Pts[a + n - 1] - Pts[a + n - 2]).Normalized; return Pts[a + n - 1]; }
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (Cum[a + mid] <= s) lo = mid; else hi = mid;
            }
            float span = Cum[a + hi] - Cum[a + lo];
            float t = span > 1e-6f ? (s - Cum[a + lo]) / span : 0f;
            Vec2 p0 = Pts[a + lo], p1 = Pts[a + hi];
            dir = (p1 - p0).Normalized;
            if (dir.SqrLength < 1e-6f) dir = new Vec2(0, 1);
            return Vec2.Lerp(p0, p1, t);
        }

        public Vec2 Eval(int seg, float s) => Eval(seg, s, out _);

        public SignalState SignalAtEnd(int lane)
        {
            ref Segment sg = ref Segments[lane];
            if (sg.Kind != SegKind.Lane || sg.Axis < 0) return SignalState.Green;
            return Junctions[sg.EndNode].StateFor(sg.Axis);
        }

        public void TickSignals(float dt)
        {
            for (int i = 0; i < Junctions.Length; i++) Junctions[i].Tick(dt);
        }

        /// <summary>Yol kenarındaki bir noktaya (yol, taraf, s) hizmet eden şerit ve şerit üzerindeki konum.</summary>
        public void CurbToLane(int road, int side, float roadS, out int lane, out float laneS)
        {
            int dir = side == 0 ? 0 : 1;
            lane = LaneId(road, dir);
            if (!Segments[lane].Enabled) { lane = LaneId(road, 0); dir = 0; }
            ref Segment sg = ref Segments[lane];
            laneS = dir == 0 ? roadS - sg.RoadS0 : sg.RoadS0 - roadS;
            float margin = Math.Min(3f, sg.Length * 0.3f);
            laneS = Mathx.Clamp(laneS, margin, Math.Max(margin, sg.Length - margin));
        }

        public int NearestLane(Vec2 p, out float laneS, Func<int, bool> filter = null)
        {
            int best = -1;
            float bestD = float.MaxValue;
            laneS = 0f;
            for (int i = 0; i < LaneCount; i++)
            {
                ref Segment sg = ref Segments[i];
                if (!sg.Enabled) continue;
                if (filter != null && !filter(i)) continue;
                for (int k = 0; k < sg.PtCount - 1; k++)
                {
                    Vec2 a = Pts[sg.PtStart + k], b = Pts[sg.PtStart + k + 1];
                    float t = Vec2.ClosestT(a, b, p);
                    Vec2 q = Vec2.Lerp(a, b, t);
                    float d = Vec2.SqrDistance(q, p);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = i;
                        laneS = Cum[sg.PtStart + k] + (Cum[sg.PtStart + k + 1] - Cum[sg.PtStart + k]) * t;
                    }
                }
            }
            return best;
        }

        /// <summary>Yaya geçidi: yolun bir ucundaki karşıdan karşıya geçiş noktaları (iki kaldırım kenarı).</summary>
        public void Crosswalk(int road, int node, out Vec2 sideRight, out Vec2 sideLeft)
        {
            var r = Map.Roads[road];
            float s = node == r.A ? CityMap.CrosswalkDist : r.Length - CityMap.CrosswalkDist;
            s = Mathx.Clamp(s, 0.5f, r.Length - 0.5f);
            sideRight = r.SidePoint(s, 0, CityMap.RoadHalfWidth + 0.7f);
            sideLeft = r.SidePoint(s, 1, CityMap.RoadHalfWidth + 0.7f);
        }

        /// <summary>Yaya geçişi açık mı: ışıklı kavşakta o yolun araç ışığı kırmızıysa.</summary>
        public bool PedestrianMayCross(int road, int node)
        {
            var j = Junctions[node];
            if (!j.Signal) return true;
            var r = Map.Roads[road];
            int lane = LaneId(road, r.B == node ? 0 : 1);
            if (!Segments[lane].Enabled) lane = LaneId(road, r.B == node ? 1 : 0);
            return SignalAtEnd(lane) == SignalState.Red;
        }
    }
}
