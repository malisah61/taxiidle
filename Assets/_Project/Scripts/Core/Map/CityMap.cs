using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TaxiEmpire.Core
{
    public enum SpotKind : byte { Residential = 0, Business = 1, Tourism = 2, Hotel = 3, Shopping = 4, Transit = 5, Nightlife = 6, Hospital = 7 }
    public enum FacilityKind : byte { Garage = 0, Fuel = 1, Charger = 2, TaxiStand = 3, BusStop = 4 }
    public enum LandmarkKind : byte { Mosque = 0, Church = 1, Pier = 2, Tower = 3, Park = 4, Stadium = 5, Palace = 6, Bazaar = 7, Bridge = 8, Market = 9, Skyscraper = 10 }

    [Flags]
    public enum RoadFlags : byte { None = 0, Bridge = 1, Shore = 2, Avenue = 4, NoPedestrians = 8, OneWay = 16 }

    [Flags]
    public enum NodeFlags : byte { None = 0, Signal = 1, AirportExit = 2, MapEdge = 4 }

    public struct MapRect
    {
        public float X0, Y0, X1, Y1;
        public bool Contains(Vec2 p) => p.X >= X0 && p.X <= X1 && p.Y >= Y0 && p.Y <= Y1;
    }

    public sealed class MapDistrict
    {
        public int Index;
        public string Key;
        public Vec2 Center;
        public MapRect[] Rects;
        public bool Contains(Vec2 p)
        {
            for (int i = 0; i < Rects.Length; i++) if (Rects[i].Contains(p)) return true;
            return false;
        }
    }

    public struct MapNode
    {
        public Vec2 Pos;
        public byte District;
        public NodeFlags Flags;
    }

    public sealed class MapRoad
    {
        public int Id, A, B;
        public byte District;
        public RoadFlags Flags;
        public float Speed;
        public Vec2[] Points;
        public float[] Cum;
        public float Length;

        public void Prepare()
        {
            Cum = new float[Points.Length];
            float acc = 0f;
            for (int i = 1; i < Points.Length; i++)
            {
                acc += Vec2.Distance(Points[i - 1], Points[i]);
                Cum[i] = acc;
            }
            Length = acc;
        }

        /// <summary>Orta çizgide s mesafesindeki nokta ve yön (A→B).</summary>
        public Vec2 Eval(float s, out Vec2 dir)
        {
            if (s <= 0f) { dir = (Points[1] - Points[0]).Normalized; return Points[0] + dir * s; }
            int n = Points.Length;
            if (s >= Length) { dir = (Points[n - 1] - Points[n - 2]).Normalized; return Points[n - 1] + dir * (s - Length); }
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (Cum[mid] <= s) lo = mid; else hi = mid;
            }
            float segLen = Cum[hi] - Cum[lo];
            float t = segLen > 1e-6f ? (s - Cum[lo]) / segLen : 0f;
            dir = (Points[hi] - Points[lo]).Normalized;
            return Vec2.Lerp(Points[lo], Points[hi], t);
        }

        /// <summary>Yolun yan tarafındaki nokta: side 0 = A→B yönünün sağı, 1 = solu.</summary>
        public Vec2 SidePoint(float s, int side, float offset)
        {
            var p = Eval(s, out var d);
            var r = d.RightPerp;
            return side == 0 ? p + r * offset : p - r * offset;
        }

        public int Other(int node) => node == A ? B : A;
    }

    public struct MapSpot
    {
        public SpotKind Kind;
        public byte District;
        public int Road;
        public byte Side;
        public float S;
        public Vec2 Door;
        public float Weight;
    }

    public struct MapFacility
    {
        public FacilityKind Kind;
        public byte District;
        public int Road;
        public byte Side;
        public float S;
        public Vec2 Pos;
        public float Heading;
    }

    public struct MapLandmark
    {
        public LandmarkKind Kind;
        public byte District;
        public Vec2 Pos;
        public float Radius;
        public string Key;
    }

    public struct AirportExit
    {
        public int Node;
        public string Key;
    }

    /// <summary>
    /// Python baker'ın ürettiği şehir dosyasının (TXC1) harita bölümü. Görsel ağlar Runtime tarafından ayrıca okunur.
    /// Sabitler Tools/baker/citykit.py ile aynıdır (docs/ARCHITECTURE.md "Şehir ölçüleri").
    /// </summary>
    public sealed class CityMap
    {
        public const float LaneOffset = 1.75f;
        public const float RoadHalfWidth = 3.6f;
        public const float PedOffset = 5.1f;
        public const float SidewalkOuter = 6.6f;
        public const float JunctionTrim = 7.5f;
        public const float BendTrim = 3.0f;
        public const float CrosswalkDist = 5.4f;

        public string CityId;
        public float MinX, MinY, MaxX, MaxY;
        public MapDistrict[] Districts;
        public MapNode[] Nodes;
        public MapRoad[] Roads;
        public MapSpot[] Spots;
        public MapFacility[] Facilities;
        public MapLandmark[] Landmarks;
        public List<Vec2[]> FerryRoutes = new List<Vec2[]>();
        public AirportExit[] AirportExits;

        /// <summary>Düğüm → bağlı yollar (açıya göre saat yönünün tersine sıralı).</summary>
        public int[][] NodeRoads;

        public static CityMap Read(byte[] file)
        {
            using (var ms = new MemoryStream(file))
            using (var br = new BinaryReader(ms))
            {
                var magic = Encoding.ASCII.GetString(br.ReadBytes(4));
                if (magic != "TXC1") throw new InvalidDataException("Şehir dosyası değil: " + magic);
                int version = br.ReadInt32();
                if (version != 1) throw new InvalidDataException("Desteklenmeyen şehir dosyası sürümü " + version);
                int count = br.ReadInt32();
                int mapOff = -1, mapLen = 0;
                for (int i = 0; i < count; i++)
                {
                    string tag = Encoding.ASCII.GetString(br.ReadBytes(4));
                    int off = br.ReadInt32(), len = br.ReadInt32();
                    if (tag == "MAP0") { mapOff = off; mapLen = len; }
                }
                if (mapOff < 0) throw new InvalidDataException("MAP0 bölümü yok");
                ms.Position = mapOff;
                var map = new CityMap();
                map.ReadMap(br);
                map.Finish();
                return map;
            }
        }

        public static string ReadString(BinaryReader br)
        {
            int n = br.ReadUInt16();
            return Encoding.UTF8.GetString(br.ReadBytes(n));
        }

        private static Vec2 ReadVec(BinaryReader br) => new Vec2(br.ReadSingle(), br.ReadSingle());

        private void ReadMap(BinaryReader br)
        {
            CityId = ReadString(br);
            MinX = br.ReadSingle(); MinY = br.ReadSingle(); MaxX = br.ReadSingle(); MaxY = br.ReadSingle();
            int dc = br.ReadByte();
            Districts = new MapDistrict[dc];
            for (int i = 0; i < dc; i++)
            {
                var d = new MapDistrict { Index = i, Key = ReadString(br), Center = ReadVec(br) };
                int rc = br.ReadUInt16();
                d.Rects = new MapRect[rc];
                for (int k = 0; k < rc; k++) d.Rects[k] = new MapRect { X0 = br.ReadSingle(), Y0 = br.ReadSingle(), X1 = br.ReadSingle(), Y1 = br.ReadSingle() };
                Districts[i] = d;
            }
            int nc = br.ReadInt32();
            Nodes = new MapNode[nc];
            for (int i = 0; i < nc; i++) Nodes[i] = new MapNode { Pos = ReadVec(br), District = br.ReadByte(), Flags = (NodeFlags)br.ReadByte() };
            int rcount = br.ReadInt32();
            Roads = new MapRoad[rcount];
            for (int i = 0; i < rcount; i++)
            {
                var r = new MapRoad { Id = i, A = br.ReadInt32(), B = br.ReadInt32(), District = br.ReadByte(), Flags = (RoadFlags)br.ReadByte(), Speed = br.ReadSingle() };
                int pc = br.ReadUInt16();
                r.Points = new Vec2[pc];
                for (int k = 0; k < pc; k++) r.Points[k] = ReadVec(br);
                r.Prepare();
                Roads[i] = r;
            }
            int sc = br.ReadInt32();
            Spots = new MapSpot[sc];
            for (int i = 0; i < sc; i++)
                Spots[i] = new MapSpot { Kind = (SpotKind)br.ReadByte(), District = br.ReadByte(), Road = br.ReadInt32(), Side = br.ReadByte(), S = br.ReadSingle(), Door = ReadVec(br), Weight = br.ReadSingle() };
            int fc = br.ReadInt32();
            Facilities = new MapFacility[fc];
            for (int i = 0; i < fc; i++)
                Facilities[i] = new MapFacility { Kind = (FacilityKind)br.ReadByte(), District = br.ReadByte(), Road = br.ReadInt32(), Side = br.ReadByte(), S = br.ReadSingle(), Pos = ReadVec(br), Heading = br.ReadSingle() };
            int lc = br.ReadInt32();
            Landmarks = new MapLandmark[lc];
            for (int i = 0; i < lc; i++)
                Landmarks[i] = new MapLandmark { Kind = (LandmarkKind)br.ReadByte(), District = br.ReadByte(), Pos = ReadVec(br), Radius = br.ReadSingle(), Key = ReadString(br) };
            int frc = br.ReadInt32();
            for (int i = 0; i < frc; i++)
            {
                int pc = br.ReadUInt16();
                var pts = new Vec2[pc];
                for (int k = 0; k < pc; k++) pts[k] = ReadVec(br);
                FerryRoutes.Add(pts);
            }
            int ac = br.ReadInt32();
            AirportExits = new AirportExit[ac];
            for (int i = 0; i < ac; i++) AirportExits[i] = new AirportExit { Node = br.ReadInt32(), Key = ReadString(br) };
        }

        /// <summary>Koddan kurulan haritalar için (CityMapBuilder): düğüm-yol bağlantılarını hazırlar.</summary>
        public void FinishBuild() => Finish();

        private void Finish()
        {
            var lists = new List<int>[Nodes.Length];
            for (int i = 0; i < lists.Length; i++) lists[i] = new List<int>(4);
            foreach (var r in Roads)
            {
                lists[r.A].Add(r.Id);
                if (r.B != r.A) lists[r.B].Add(r.Id);
            }
            NodeRoads = new int[Nodes.Length][];
            for (int n = 0; n < Nodes.Length; n++)
            {
                var l = lists[n];
                int node = n;
                l.Sort((x, y) => OutAngle(x, node).CompareTo(OutAngle(y, node)));
                NodeRoads[n] = l.ToArray();
            }
        }

        /// <summary>Düğümden yola doğru çıkış yönü (birim).</summary>
        public Vec2 OutDir(int road, int node)
        {
            var r = Roads[road];
            if (node == r.A) return (r.Points[1] - r.Points[0]).Normalized;
            int n = r.Points.Length;
            return (r.Points[n - 2] - r.Points[n - 1]).Normalized;
        }

        /// <summary>Çıkış yönünün açısı (radyan, +X'ten saat yönünün tersine).</summary>
        public float OutAngle(int road, int node)
        {
            var d = OutDir(road, node);
            return (float)Math.Atan2(d.Y, d.X);
        }

        public int Degree(int node) => NodeRoads[node].Length;

        public int DistrictIndex(string key)
        {
            for (int i = 0; i < Districts.Length; i++) if (Districts[i].Key == key) return i;
            return -1;
        }

        public int DistrictAt(Vec2 p)
        {
            for (int i = 0; i < Districts.Length; i++) if (Districts[i].Contains(p)) return i;
            return -1;
        }
    }
}
