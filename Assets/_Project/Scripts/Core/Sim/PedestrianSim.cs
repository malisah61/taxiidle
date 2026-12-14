using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    public enum PedMode : byte { Walk = 0, Corner = 1, WaitCross = 2, Cross = 3, Idle = 4, Hail = 5, Board = 6, Alight = 7, ToDoor = 8, Gone = 9 }
    public enum PedAnim : byte { Walk = 0, Idle = 1, Hail = 2, Talk = 3 }

    /// <summary>Kaldırımda yürüyen bir insan (ortam yayası ya da yolcu).</summary>
    public sealed class SimPed
    {
        public int Id;
        public bool Active;
        public PedMode Mode;
        public int Road, Side, Dir;   // Dir: +1 B'ye doğru, -1 A'ya doğru
        public float S, Lateral, Speed;
        public Vec2 Pos, PrevPos;
        public float Heading, PrevHeading;    // derece (kuzeyden saat yönü)
        public Vec2 From, Mid, To;
        public float T, Dur;
        public int Node = -1;                 // köşe/karşıya geçiş kavşağı
        public int NextRoad = -1, NextSide, NextDir;
        public float NextS;
        public int CrossRoad = -1;
        public float Wait;
        public float Life;                    // yürüyecek kalan mesafe (ortam yayası)
        public byte Female;
        public uint Look;                     // görünüm tohumu (renkler)
        public PedAnim Anim;
        public float AnimPhase;
        public int Passenger = -1;            // yolcu talebi no (yoksa -1)
        public float IdleTimer;
        public bool Despawn;
        public float Fade;                    // 0..1 görünme
    }

    /// <summary>
    /// Yaya simülasyonu: kaldırım boyunca yürüme, köşe dönme, yaya geçidinden ışığa uyarak karşıya geçme,
    /// bina kapısına girip kaybolma. Yolcular aynı sistemle durur, el sallar, taksiye biner/iner.
    /// </summary>
    public sealed class PedestrianSim
    {
        public readonly RoadNetwork Net;
        public readonly List<SimPed> Peds = new List<SimPed>(1024);
        private readonly Stack<SimPed> _pool = new Stack<SimPed>();
        private Rng _rng;
        private int _nextId;

        public Vec2 AvoidMin, AvoidMax;
        public bool HasAvoidRect;

        public PedestrianSim(RoadNetwork net, ulong seed)
        {
            Net = net;
            _rng = new Rng(seed);
        }

        private CityMap Map => Net.Map;

        private bool RoadWalkable(int road) => (Map.Roads[road].Flags & RoadFlags.NoPedestrians) == 0 && Map.Roads[road].Length > 2 * CornerTrim + 1f;

        public const float CornerTrim = CityMap.RoadHalfWidth + 2.6f;

        public bool InAvoidRect(Vec2 p) => HasAvoidRect && p.X >= AvoidMin.X && p.X <= AvoidMax.X && p.Y >= AvoidMin.Y && p.Y <= AvoidMax.Y;

        private SimPed Alloc()
        {
            var p = _pool.Count > 0 ? _pool.Pop() : new SimPed();
            p.Id = _nextId++;
            p.Active = true;
            p.Despawn = false;
            p.Passenger = -1;
            p.Node = -1;
            p.NextRoad = -1;
            p.CrossRoad = -1;
            p.Wait = 0f;
            p.IdleTimer = 0f;
            p.Female = (byte)(_rng.Chance(0.5) ? 1 : 0);
            p.Look = (uint)_rng.NextULong();
            p.Speed = _rng.Range(1.05f, 1.55f);
            p.Lateral = _rng.Range(-0.55f, 0.55f);
            p.AnimPhase = _rng.NextFloat();
            p.Anim = PedAnim.Walk;
            p.Fade = 0f;
            Peds.Add(p);
            return p;
        }

        public void Remove(SimPed p)
        {
            if (!p.Active) return;
            p.Active = false;
            Peds.Remove(p);
            _pool.Push(p);
        }

        /// <summary>Kaldırımda rastgele bir yere yaya koyar (filtreye uyan yolda).</summary>
        public SimPed SpawnRandom(Func<int, bool> roadFilter, bool allowInView)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                int road = _rng.Range(0, Map.Roads.Length);
                if (!RoadWalkable(road)) continue;
                if (roadFilter != null && !roadFilter(road)) continue;
                var r = Map.Roads[road];
                float s = _rng.Range(CornerTrim + 0.5f, r.Length - CornerTrim - 0.5f);
                int side = _rng.Range(0, 2);
                Vec2 pos = r.SidePoint(s, side, CityMap.PedOffset);
                if (!allowInView && InAvoidRect(pos)) continue;
                var p = Alloc();
                p.Mode = PedMode.Walk;
                p.Road = road; p.Side = side; p.S = s; p.Dir = _rng.Chance(0.5) ? 1 : -1;
                p.Life = _rng.Range(80f, 420f);
                UpdateWalkPose(p);
                p.PrevPos = p.Pos; p.PrevHeading = p.Heading;
                p.Fade = allowInView ? 1f : 0f;
                return p;
            }
            return null;
        }

        /// <summary>Bir bina kapısından çıkan yaya (spot konumundan kaldırıma yürür, sonra dolaşır).</summary>
        public SimPed SpawnAtDoor(MapSpot spot, int passenger)
        {
            var p = Alloc();
            var r = Map.Roads[spot.Road];
            p.Road = spot.Road; p.Side = spot.Side;
            p.S = Mathx.Clamp(spot.S, CornerTrim + 0.2f, r.Length - CornerTrim - 0.2f);
            p.Dir = _rng.Chance(0.5) ? 1 : -1;
            p.Passenger = passenger;
            p.Life = _rng.Range(60f, 300f);
            p.Pos = spot.Door;
            p.PrevPos = p.Pos;
            p.From = spot.Door;
            p.To = r.SidePoint(p.S, p.Side, passenger >= 0 ? CityMap.RoadHalfWidth + 0.75f : CityMap.PedOffset + p.Lateral);
            p.Mid = Vec2.Lerp(p.From, p.To, 0.5f);
            p.T = 0f;
            p.Dur = Math.Max(0.4f, Vec2.Distance(p.From, p.To) / p.Speed);
            p.Mode = PedMode.Corner;     // kısa geçiş (kapı → kaldırım)
            p.NextRoad = -2;             // geçiş bitince: yolcuysa bekle, değilse yürü
            p.Heading = (p.To - p.From).HeadingDeg;
            p.PrevHeading = p.Heading;
            return p;
        }

        /// <summary>Taksiden inen yolcu: araç kapısından kaldırıma, oradan binaya yürür ve kaybolur.</summary>
        public SimPed SpawnAlight(Vec2 carDoor, MapSpot spot)
        {
            var p = Alloc();
            p.Mode = PedMode.Alight;
            p.Road = spot.Road; p.Side = spot.Side;
            var r = Map.Roads[spot.Road];
            p.S = Mathx.Clamp(spot.S, CornerTrim + 0.2f, r.Length - CornerTrim - 0.2f);
            p.From = carDoor;
            p.Mid = r.SidePoint(p.S, p.Side, CityMap.RoadHalfWidth + 0.9f);
            p.To = spot.Door;
            p.T = 0f;
            p.Dur = (Vec2.Distance(p.From, p.Mid) + Vec2.Distance(p.Mid, p.To)) / Math.Max(0.9f, p.Speed);
            p.Pos = carDoor;
            p.PrevPos = carDoor;
            p.Heading = (p.Mid - p.From).HeadingDeg;
            p.PrevHeading = p.Heading;
            p.Fade = 1f;
            return p;
        }

        /// <summary>Bekleyen yolcu taksiye yürüsün (biniş).</summary>
        public void Board(SimPed p, Vec2 carDoor)
        {
            p.Mode = PedMode.Board;
            p.From = p.Pos;
            p.To = carDoor;
            p.Mid = Vec2.Lerp(p.From, p.To, 0.5f);
            p.T = 0f;
            p.Dur = Math.Max(0.6f, Vec2.Distance(p.From, p.To) / Math.Max(1f, p.Speed));
            p.Anim = PedAnim.Walk;
        }

        /// <summary>Yolcu vazgeçti: kaldırımda yürüyüp gitsin.</summary>
        public void Release(SimPed p)
        {
            p.Passenger = -1;
            p.Mode = PedMode.Walk;
            p.Anim = PedAnim.Walk;
            p.Life = _rng.Range(40f, 120f);
        }

        // ------------------------------------------------------------------ adım
        public void Step(float dt)
        {
            for (int i = 0; i < Peds.Count; i++)
            {
                var p = Peds[i];
                p.PrevPos = p.Pos;
                p.PrevHeading = p.Heading;
                if (p.Fade < 1f) p.Fade = Math.Min(1f, p.Fade + dt * 1.2f);
                switch (p.Mode)
                {
                    case PedMode.Walk: StepWalk(p, dt); break;
                    case PedMode.Corner:
                    case PedMode.Cross: StepTransition(p, dt); break;
                    case PedMode.WaitCross: StepWaitCross(p, dt); break;
                    case PedMode.Idle:
                        p.IdleTimer -= dt;
                        if (p.IdleTimer <= 0f) { p.Mode = PedMode.Walk; p.Anim = PedAnim.Walk; }
                        break;
                    case PedMode.Hail:
                        break;   // yolcu sistemi yönetir
                    case PedMode.Board:
                        StepTransition(p, dt);
                        if (p.T >= 1f) p.Despawn = true;
                        break;
                    case PedMode.Alight:
                    case PedMode.ToDoor:
                        StepTransition(p, dt);
                        if (p.T >= 1f) p.Despawn = true;
                        break;
                }
                if (p.Anim == PedAnim.Walk) p.AnimPhase += dt * p.Speed * 0.93f;
                else p.AnimPhase += dt * 0.5f;
                if (p.AnimPhase > 1000f) p.AnimPhase -= 1000f;
                if (p.Despawn) { Remove(p); i--; }
            }
        }

        private void UpdateWalkPose(SimPed p)
        {
            var r = Map.Roads[p.Road];
            var c = r.Eval(p.S, out Vec2 d);
            Vec2 rp = d.RightPerp;
            float off = CityMap.PedOffset + p.Lateral;
            p.Pos = p.Side == 0 ? c + rp * off : c - rp * off;
            Vec2 fwd = p.Dir > 0 ? d : -d;
            p.Heading = Mathx.LerpAngleDeg(p.Heading, fwd.HeadingDeg, 0.35f);
        }

        private void StepWalk(SimPed p, float dt)
        {
            var r = Map.Roads[p.Road];
            float ds = p.Speed * dt;
            p.S += p.Dir * ds;
            p.Life -= ds;
            // ara sıra vitrine bakmak için dur
            if (_rng.Chance(dt * 0.012)) { p.Mode = PedMode.Idle; p.Anim = PedAnim.Idle; p.IdleTimer = _rng.Range(1.5f, 5f); }
            if (p.Life <= 0f && p.Passenger < 0)
            {
                // en yakın kapıya girip kaybol (kapı yoksa olduğu yerde soluklaş)
                p.Mode = PedMode.ToDoor;
                p.From = p.Pos;
                p.To = r.SidePoint(Mathx.Clamp(p.S, 0, r.Length), p.Side, CityMap.SidewalkOuter + 0.8f);
                p.Mid = Vec2.Lerp(p.From, p.To, 0.5f);
                p.T = 0f;
                p.Dur = Vec2.Distance(p.From, p.To) / p.Speed + 0.3f;
                return;
            }
            float end = p.Dir > 0 ? r.Length - CornerTrim : CornerTrim;
            if ((p.Dir > 0 && p.S >= end) || (p.Dir < 0 && p.S <= end))
            {
                p.S = end;
                UpdateWalkPose(p);
                ChooseAtCorner(p);
                return;
            }
            UpdateWalkPose(p);
        }

        /// <summary>
        /// Köşede: aynı köşeden komşu yola dön, ya da önündeki yolu (komşu yolu) veya geldiği yolu karşıya geç.
        /// </summary>
        private void ChooseAtCorner(SimPed p)
        {
            var r = Map.Roads[p.Road];
            int node = p.Dir > 0 ? r.B : r.A;
            var roads = Map.NodeRoads[node];
            int k = roads.Length;
            int idx = Array.IndexOf(roads, p.Road);
            if (k <= 1 || idx < 0)
            {
                // çıkmaz: geri dön
                p.Dir = -p.Dir;
                return;
            }
            // yayanın bulunduğu köşe: çıkış yönüne göre sol taraf = c_idx, sağ taraf = c_idx-1
            bool atA = node == r.A;
            bool leftOfOut = atA ? p.Side == 1 : p.Side == 0;
            int ccwNeighbor = leftOfOut ? roads[(idx + 1) % k] : roads[(idx - 1 + k) % k];
            // seçenekler: 0 köşeden dön, 1 komşu yolu geç (düz devam), 2 kendi yolunu geç
            float roll = _rng.NextFloat();
            int choice = roll < 0.45f ? 0 : (roll < 0.8f ? 1 : 2);
            if (k == 2) choice = 0;   // virajda sadece devam
            if (choice == 0)
            {
                if (!RoadWalkable(ccwNeighbor)) { p.Dir = -p.Dir; return; }
                StartCorner(p, node, ccwNeighbor, leftOfOut);
            }
            else
            {
                int crossRoad = choice == 1 ? ccwNeighbor : p.Road;
                if (!RoadWalkable(crossRoad)) { p.Dir = -p.Dir; return; }
                p.Mode = PedMode.WaitCross;
                p.Node = node;
                p.CrossRoad = crossRoad;
                p.Anim = PedAnim.Idle;
                p.Wait = 0f;
                // geçince hangi yola çıkacak: geçilen yolun karşı köşesindeki komşu yol
                int ci = Array.IndexOf(roads, crossRoad);
                if (choice == 1)
                {
                    int beyond = leftOfOut ? roads[(ci + 1) % k] : roads[(ci - 1 + k) % k];
                    if (beyond == crossRoad || beyond == p.Road || !RoadWalkable(beyond)) { beyond = crossRoad; PrepareAfterCross(p, node, crossRoad, beyond, leftOfOut); }
                    else PrepareAfterCross(p, node, crossRoad, beyond, !leftOfOut);
                }
                else
                {
                    // kendi yolunu geç: karşı kaldırımda aynı yoldan geri yürü
                    PrepareAfterCross(p, node, crossRoad, crossRoad, !leftOfOut);
                }
            }
        }

        private void SetupWalkOnRoad(SimPed p, int node, int road, bool sideIsLeftOfOut)
        {
            var nr = Map.Roads[road];
            bool atA = node == nr.A;
            p.NextRoad = road;
            p.NextSide = atA ? (sideIsLeftOfOut ? 1 : 0) : (sideIsLeftOfOut ? 0 : 1);
            p.NextDir = atA ? 1 : -1;
            p.NextS = atA ? CornerTrim : nr.Length - CornerTrim;
        }

        private void StartCorner(SimPed p, int node, int road, bool fromLeftOfOut)
        {
            // köşeden dönünce yeni yolda, çıkış yönünün sağ tarafında (aynı blok) kalır
            SetupWalkOnRoad(p, node, road, !fromLeftOfOut);
            var nr = Map.Roads[p.NextRoad];
            p.Mode = PedMode.Corner;
            p.From = p.Pos;
            p.To = nr.SidePoint(p.NextS, p.NextSide, CityMap.PedOffset + p.Lateral);
            Vec2 n = Map.Nodes[node].Pos;
            Vec2 corner = n + ((p.From - n) + (p.To - n)) * 0.62f;
            p.Mid = corner;
            p.T = 0f;
            p.Dur = (Vec2.Distance(p.From, p.Mid) + Vec2.Distance(p.Mid, p.To)) / p.Speed;
            p.Node = node;
        }

        private void PrepareAfterCross(SimPed p, int node, int crossRoad, int afterRoad, bool afterLeftOfOut)
        {
            Net.Crosswalk(crossRoad, node, out Vec2 rightSide, out Vec2 leftSide);
            // yayanın tarafındaki uç başlangıç, diğeri bitiş
            Vec2 a = Vec2.SqrDistance(rightSide, p.Pos) < Vec2.SqrDistance(leftSide, p.Pos) ? rightSide : leftSide;
            Vec2 b = a.Equals(rightSide) ? leftSide : rightSide;
            p.From = p.Pos;
            p.Mid = a;
            p.To = b;
            SetupWalkOnRoad(p, node, afterRoad, afterLeftOfOut);
        }

        private void StepWaitCross(SimPed p, float dt)
        {
            p.Wait += dt;
            bool ok = Net.PedestrianMayCross(p.CrossRoad, p.Node);
            if (ok && !Net.Junctions[p.Node].Signal)
            {
                // ışıksız: kavşakta rezervasyon varsa bekle
                ok = Net.Junctions[p.Node].ResVeh.Count == 0 || p.Wait > 9f;
            }
            if (ok || p.Wait > 45f)
            {
                p.Mode = PedMode.Cross;
                p.T = 0f;
                p.Dur = (Vec2.Distance(p.From, p.Mid) + Vec2.Distance(p.Mid, p.To)) / (p.Speed * 1.1f);
                p.Anim = PedAnim.Walk;
            }
        }

        private void StepTransition(SimPed p, float dt)
        {
            p.T += dt / Math.Max(0.05f, p.Dur);
            float t = Math.Min(1f, p.T);
            // iki parçalı yol: From→Mid→To, uzunluğa göre oranlı
            float l1 = Vec2.Distance(p.From, p.Mid), l2 = Vec2.Distance(p.Mid, p.To);
            float tot = Math.Max(1e-3f, l1 + l2);
            float d = t * tot;
            Vec2 pos, dir;
            if (d <= l1 || l2 < 1e-3f) { float u = l1 > 1e-3f ? d / l1 : 1f; pos = Vec2.Lerp(p.From, p.Mid, Math.Min(1f, u)); dir = p.Mid - p.From; }
            else { float u = (d - l1) / l2; pos = Vec2.Lerp(p.Mid, p.To, u); dir = p.To - p.Mid; }
            p.Pos = pos;
            if (dir.SqrLength > 1e-4f) p.Heading = Mathx.LerpAngleDeg(p.Heading, dir.HeadingDeg, 0.3f);
            if (p.T < 1f) return;
            if (p.Mode == PedMode.Cross && p.NextRoad >= 0)
            {
                // karşıya geçti: yaya geçidi ucundan yeni kaldırım çizgisine kısa bir geçiş
                var nr = Map.Roads[p.NextRoad];
                Vec2 target = nr.SidePoint(p.NextS, p.NextSide, CityMap.PedOffset + p.Lateral);
                if (Vec2.Distance(p.Pos, target) > 0.4f)
                {
                    p.Mode = PedMode.Corner;
                    p.From = p.Pos;
                    p.To = target;
                    p.Mid = Vec2.Lerp(p.From, p.To, 0.5f);
                    p.T = 0f;
                    p.Dur = Vec2.Distance(p.From, p.To) / p.Speed;
                    return;
                }
            }
            if (p.Mode == PedMode.Corner || p.Mode == PedMode.Cross)
            {
                if (p.NextRoad == -2)
                {
                    // kapıdan kaldırıma çıktı
                    p.NextRoad = -1;
                    if (p.Passenger >= 0) { p.Mode = PedMode.Hail; p.Anim = PedAnim.Idle; return; }
                    p.Mode = PedMode.Walk;
                    p.Anim = PedAnim.Walk;
                    return;
                }
                if (p.NextRoad >= 0)
                {
                    p.Road = p.NextRoad;
                    p.Side = p.NextSide;
                    p.Dir = p.NextDir;
                    p.S = p.NextS;
                    p.NextRoad = -1;
                }
                p.Mode = PedMode.Walk;
                p.Anim = PedAnim.Walk;
            }
        }

        public int CountActive => Peds.Count;
    }
}
