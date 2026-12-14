using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    public enum VehicleKind : byte { Car = 0, Bus = 1, Taxi = 2 }

    /// <summary>Trafikteki bir araç (ortam aracı, otobüs ya da şirket taksisi).</summary>
    public sealed class SimVehicle
    {
        public int Id;
        public bool Active;
        public VehicleKind Kind;
        public int Model;
        public uint Paint = 0xFFFFFFFF;
        public float Length = 4.4f;
        public float MaxSpeed = 12f;
        public float Accel = 2.2f;
        public float Decel = 3.6f;
        public float SpeedFactor = 1f;

        public int Seg = -1;
        public float S;
        public float Speed;
        public readonly List<int> Route = new List<int>(48);
        public int RouteIdx;
        public float StopS = -1f;
        public bool Cruise;
        public float Wait;
        public bool Reserved;
        public int ReservedJunction = -1;
        public bool Braking, Hazard;
        public byte Signal;
        public Vec2 Pos, Dir, PrevPos, PrevDir;
        public int Owner = -1;
        public bool Arrived;
        public float StopTimer;
        public uint DistrictMask = 0xFFFFFFFF;
        public bool Despawn;
        public float BusStopS = -1f;
        public float SpawnFade;     // 0..1 görünme (yeni doğan araç yumuşakça belirsin)

        public bool AtRouteEnd => RouteIdx >= Route.Count - 1;
    }

    /// <summary>
    /// Trafik simülasyonu: IDM araç takibi, ışıklı/ışıksız kavşaklarda çakışma rezervasyonu, kutuyu tıkamama kuralı,
    /// ortam trafiği (rastgele dönüşler), otobüs durakları, harita kenarından giriş/çıkış. Sabit zaman adımında çalışır.
    /// </summary>
    public sealed class TrafficSim
    {
        public readonly RoadNetwork Net;
        public readonly List<SimVehicle> Vehicles = new List<SimVehicle>(256);
        private readonly List<SimVehicle>[] _onSeg;
        private readonly Stack<SimVehicle> _pool = new Stack<SimVehicle>();
        private readonly float[] _laneBusStop;
        private readonly List<int> _edgeLanesIn = new List<int>();
        private Rng _rng;
        private int _nextId;

        public const float MinGap = 2.0f;
        public const float Headway = 1.1f;

        /// <summary>Kamera görüş alanı (bu alan içinde yeni araç doğmaz). Runtime günceller.</summary>
        public Vec2 AvoidMin, AvoidMax;
        public bool HasAvoidRect;

        public int ActiveCount { get; private set; }
        public event Action<SimVehicle> Despawned;

        public TrafficSim(RoadNetwork net, ulong seed)
        {
            Net = net;
            _rng = new Rng(seed);
            _onSeg = new List<SimVehicle>[net.Segments.Length];
            for (int i = 0; i < _onSeg.Length; i++) _onSeg[i] = new List<SimVehicle>(4);
            _laneBusStop = new float[net.LaneCount];
            for (int i = 0; i < _laneBusStop.Length; i++) _laneBusStop[i] = -1f;
            foreach (var f in net.Map.Facilities)
            {
                if (f.Kind != FacilityKind.BusStop) continue;
                net.CurbToLane(f.Road, f.Side, f.S, out int lane, out float ls);
                _laneBusStop[lane] = ls;
            }
            // harita kenarından şehre giren şeritler
            for (int lane = 0; lane < net.LaneCount; lane++)
            {
                ref Segment sg = ref net.Segments[lane];
                if (!sg.Enabled) continue;
                if ((net.Map.Nodes[sg.StartNode].Flags & NodeFlags.MapEdge) != 0) _edgeLanesIn.Add(lane);
            }
        }

        public List<SimVehicle> OnSegment(int seg) => _onSeg[seg];

        // ------------------------------------------------------------------ yaşam döngüsü
        public SimVehicle Spawn(VehicleKind kind, int lane, float s, int model, uint paint, float length, float maxSpeed)
        {
            var v = _pool.Count > 0 ? _pool.Pop() : new SimVehicle();
            v.Id = _nextId++;
            v.Active = true;
            v.Kind = kind;
            v.Model = model;
            v.Paint = paint;
            v.Length = length;
            v.MaxSpeed = maxSpeed;
            v.Accel = kind == VehicleKind.Bus ? 1.4f : 2.3f;
            v.Decel = kind == VehicleKind.Bus ? 3.0f : 3.8f;
            v.SpeedFactor = 1f;
            v.Speed = 0f;
            v.Route.Clear();
            v.Route.Add(lane);
            v.RouteIdx = 0;
            v.Seg = lane;
            v.S = s;
            v.StopS = -1f;
            v.Cruise = true;
            v.Wait = 0f;
            v.Reserved = false;
            v.ReservedJunction = -1;
            v.Braking = v.Hazard = false;
            v.Signal = 0;
            v.Owner = -1;
            v.Arrived = false;
            v.StopTimer = 0f;
            v.DistrictMask = 0xFFFFFFFF;
            v.Despawn = false;
            v.BusStopS = -1f;
            v.SpawnFade = 0f;
            Insert(v, lane);
            v.Pos = Net.Eval(lane, s, out v.Dir);
            v.PrevPos = v.Pos;
            v.PrevDir = v.Dir;
            Vehicles.Add(v);
            ActiveCount++;
            return v;
        }

        public void Remove(SimVehicle v)
        {
            if (!v.Active) return;
            ReleaseReservation(v);
            if (v.Seg >= 0) _onSeg[v.Seg].Remove(v);
            v.Active = false;
            v.Seg = -1;
            Vehicles.Remove(v);
            ActiveCount--;
            _pool.Push(v);
        }

        private void Insert(SimVehicle v, int seg)
        {
            var list = _onSeg[seg];
            int i = list.Count;
            while (i > 0 && list[i - 1].S > v.S) i--;
            list.Insert(i, v);
        }

        /// <summary>Şeritte s konumunda araç için yer var mı (önde/arkada boşluk).</summary>
        public bool HasRoom(int seg, float s, float length, float margin = 3f)
        {
            var list = _onSeg[seg];
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i];
                float front = o.S, back = o.S - o.Length;
                if (s + margin > back && s - length - margin < front) return false;
            }
            return true;
        }

        public bool InAvoidRect(Vec2 p) => HasAvoidRect && p.X >= AvoidMin.X && p.X <= AvoidMax.X && p.Y >= AvoidMin.Y && p.Y <= AvoidMax.Y;

        /// <summary>Rastgele boş bir şerit konumu (filtreye uyan, görüş alanı dışında tercihen).</summary>
        public bool RandomFreeSpot(Func<int, bool> laneFilter, float length, out int lane, out float s, bool allowInView = false)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                lane = _rng.Range(0, Net.LaneCount);
                ref Segment sg = ref Net.Segments[lane];
                if (!sg.Enabled || sg.Length < length + 6f) continue;
                if (laneFilter != null && !laneFilter(lane)) continue;
                s = _rng.Range(length + 1f, sg.Length - 2f);
                if (!allowInView && InAvoidRect(Net.Eval(lane, s))) continue;
                if (HasRoom(lane, s, length)) return true;
            }
            lane = -1; s = 0;
            return false;
        }

        /// <summary>Harita kenarından (şehir dışından) giren bir şerit; yoksa -1.</summary>
        public int RandomEdgeEntry()
        {
            if (_edgeLanesIn.Count == 0) return -1;
            return _edgeLanesIn[_rng.Range(0, _edgeLanesIn.Count)];
        }

        // ------------------------------------------------------------------ rota kontrolü
        public void SetRoute(SimVehicle v, List<int> route, float stopS)
        {
            if (route.Count == 0 || route[0] != v.Seg) throw new ArgumentException("Rota aracın bulunduğu şeritten başlamalı");
            // mevcut rezervasyonu koru: araç bağlantıdaysa rota zaten şeritten başlayamaz
            v.Route.Clear();
            v.Route.AddRange(route);
            v.RouteIdx = 0;
            v.StopS = stopS;
            v.Cruise = false;
            v.Arrived = false;
            if (v.Reserved) ReleaseReservation(v);
        }

        public void StartCruise(SimVehicle v)
        {
            // mevcut şeritten itibaren rastgele dolaş
            int cur = v.Seg;
            v.Route.Clear();
            v.Route.Add(cur);
            if (Net.Segments[cur].Kind == SegKind.Connector) v.Route.Add(Net.Segments[cur].ToLane);
            v.RouteIdx = 0;
            v.StopS = -1f;
            v.Cruise = true;
            v.Arrived = false;
            if (v.Reserved && Net.Segments[cur].Kind == SegKind.Lane) ReleaseReservation(v);
        }

        /// <summary>Aracı bulunduğu yerde durdur (StopS = mevcut konum + fren mesafesi).</summary>
        public void StopHere(SimVehicle v)
        {
            if (Net.Segments[v.Seg].Kind != SegKind.Lane) return;
            v.Route.Clear();
            v.Route.Add(v.Seg);
            v.RouteIdx = 0;
            v.Cruise = false;
            float brake = v.Speed * v.Speed / (2f * v.Decel);
            v.StopS = Math.Min(Net.Segments[v.Seg].Length - 0.5f, v.S + brake + 0.5f);
            if (v.Reserved) ReleaseReservation(v);
        }

        private void ReleaseReservation(SimVehicle v)
        {
            if (v.ReservedJunction >= 0) Net.Junctions[v.ReservedJunction].Release(v.Id);
            v.Reserved = false;
            v.ReservedJunction = -1;
        }

        private int ChooseRandomNext(SimVehicle v, int lane)
        {
            var outs = Net.SegOut[lane];
            if (outs.Length == 0) return -1;
            float total = 0f;
            int deg = Net.Map.Degree(Net.Segments[lane].EndNode);
            for (int pass = 0; pass < 2; pass++)
            {
                float pick = pass == 1 ? _rng.NextFloat() * total : 0f;
                for (int i = 0; i < outs.Length; i++)
                {
                    ref Segment c = ref Net.Segments[outs[i]];
                    float w;
                    switch (c.Turn)
                    {
                        case TurnKind.Straight: w = 5f; break;
                        case TurnKind.Right: w = 3f; break;
                        case TurnKind.Left: w = 2f; break;
                        default: w = deg <= 1 ? 1f : 0.02f; break;
                    }
                    ref Segment to = ref Net.Segments[c.ToLane];
                    if (((v.DistrictMask >> to.District) & 1u) == 0) w *= 0.01f;
                    if (v.Kind != VehicleKind.Car && (Net.Map.Nodes[to.EndNode].Flags & NodeFlags.MapEdge) != 0) w *= 0.001f;
                    if (pass == 0) total += w;
                    else
                    {
                        pick -= w;
                        if (pick <= 0f) return outs[i];
                    }
                }
            }
            return outs[outs.Length - 1];
        }

        private void ExtendCruise(SimVehicle v)
        {
            int last = v.Route[v.Route.Count - 1];
            if (Net.Segments[last].Kind != SegKind.Lane) return;
            // ortam aracı harita kenarına vardıysa şehirden çıkar (rota uzatılmaz, şerit sonunda yok olur)
            if (v.Kind == VehicleKind.Car && v.Owner < 0 && (Net.Map.Nodes[Net.Segments[last].EndNode].Flags & NodeFlags.MapEdge) != 0) return;
            int con = ChooseRandomNext(v, last);
            if (con < 0) return;
            v.Route.Add(con);
            v.Route.Add(Net.Segments[con].ToLane);
            // ilerideki kısımları temizle (liste büyümesin)
            if (v.RouteIdx > 6)
            {
                v.Route.RemoveRange(0, v.RouteIdx);
                v.RouteIdx = 0;
            }
        }

        // ------------------------------------------------------------------ adım
        public void Step(float dt)
        {
            Net.TickSignals(dt);
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                v.PrevPos = v.Pos;
                v.PrevDir = v.Dir;
                if (v.SpawnFade < 1f) v.SpawnFade = Math.Min(1f, v.SpawnFade + dt * 1.5f);
                if (v.Cruise)
                {
                    while (v.Route.Count - 1 - v.RouteIdx < 4) { int before = v.Route.Count; ExtendCruise(v); if (v.Route.Count == before) break; }
                }
                float acc = ComputeAccel(v, dt);
                float newSpeed = Math.Max(0f, v.Speed + acc * dt);
                v.Braking = acc < -1.0f || (newSpeed < 0.3f && v.Speed < 0.5f && !v.Arrived);
                float ds = (v.Speed + newSpeed) * 0.5f * dt;
                v.Speed = newSpeed;
                if (v.Speed < 0.3f) v.Wait += dt; else v.Wait = 0f;
                Advance(v, ds);
                v.Pos = Net.Eval(v.Seg, v.S, out v.Dir);
                if (v.Despawn) { Despawned?.Invoke(v); Remove(v); i--; }
            }
        }

        private float Idm(SimVehicle v, float v0, float gap, float leaderSpeed)
        {
            float speed = v.Speed;
            float free = 1f - (float)Math.Pow(speed / Math.Max(0.1f, v0), 4);
            if (gap > 200f || float.IsInfinity(gap)) return v.Accel * free;
            float dv = speed - leaderSpeed;
            float sStar = MinGap + Math.Max(0f, speed * Headway + speed * dv / (2f * (float)Math.Sqrt(v.Accel * v.Decel)));
            float g = Math.Max(0.05f, gap);
            float a = v.Accel * (free - (sStar / g) * (sStar / g));
            return Math.Max(-9f, a);
        }

        private float ComputeAccel(SimVehicle v, float dt)
        {
            ref Segment cur = ref Net.Segments[v.Seg];
            float v0 = Math.Min(cur.Speed, v.MaxSpeed) * v.SpeedFactor;
            float gap = float.PositiveInfinity;
            float leaderSpeed = 0f;

            // aynı parçadaki öndeki araç
            var list = _onSeg[v.Seg];
            int idx = list.IndexOf(v);
            if (idx >= 0 && idx < list.Count - 1)
            {
                var l = list[idx + 1];
                gap = l.S - l.Length - v.S;
                leaderSpeed = l.Speed;
            }

            // durak hedefi (rota sonu, son şerit)
            if (v.RouteIdx == v.Route.Count - 1 && v.StopS >= 0f && cur.Kind == SegKind.Lane)
            {
                float d = v.StopS - v.S;
                if (d < gap) { gap = Math.Max(0f, d + MinGap); leaderSpeed = 0f; }
                if (d < 0.6f && v.Speed < 0.6f) { v.Arrived = true; v.Speed = 0f; return 0f; }
            }
            // otobüs durağı
            if (v.Kind == VehicleKind.Bus && cur.Kind == SegKind.Lane)
            {
                float bs = _laneBusStop[v.Seg];
                if (bs >= 0f && v.S < bs - 0.3f && v.BusStopS != bs)
                {
                    float d = bs - v.S;
                    if (d < gap) { gap = Math.Max(0f, d + MinGap); leaderSpeed = 0f; }
                    if (d < 0.8f && v.Speed < 0.5f)
                    {
                        v.StopTimer += dt;
                        if (v.StopTimer > 4.5f) { v.BusStopS = bs; v.StopTimer = 0f; }
                        return -v.Decel;
                    }
                }
            }

            // ileri bakış: kavşak izni ve sonraki parçalardaki son araç
            if (float.IsPositiveInfinity(gap) || gap > 30f)
            {
                float dist = cur.Length - v.S;
                int k = v.RouteIdx;
                int seg = v.Seg;
                for (int step = 0; step < 4 && dist < 70f; step++)
                {
                    if (k + 1 >= v.Route.Count)
                    {
                        // rota bitiyor: şerit sonunda dur (ölü uç / harita kenarı yoksa)
                        if (!v.Cruise && v.StopS < 0f && Net.Segments[seg].Kind == SegKind.Lane)
                        {
                            if (dist < gap) { gap = dist; leaderSpeed = 0f; }
                        }
                        break;
                    }
                    int next = v.Route[k + 1];
                    ref Segment ns = ref Net.Segments[next];
                    if (ns.Kind == SegKind.Connector && Net.Segments[seg].Kind == SegKind.Lane && k == v.RouteIdx && !v.Reserved)
                    {
                        if (!RequestEntry(v, seg, next, dist))
                        {
                            float stopGap = Math.Max(0f, dist - 0.6f);
                            if (stopGap < gap) { gap = stopGap; leaderSpeed = 0f; }
                            break;
                        }
                    }
                    var nl = _onSeg[next];
                    if (nl.Count > 0)
                    {
                        var l = nl[0];
                        float g = dist + l.S - l.Length;
                        if (g < gap) { gap = g; leaderSpeed = l.Speed; }
                        break;
                    }
                    dist += ns.Length;
                    seg = next;
                    k++;
                }
            }
            return Idm(v, v0, gap, leaderSpeed);
        }

        /// <summary>Kavşağa giriş izni: ışık, çakışan rezervasyon, hedef şeritte yer. İzin verilirse rezerve eder.</summary>
        private bool RequestEntry(SimVehicle v, int lane, int connector, float distToEnd)
        {
            float stopDist = v.Speed * v.Speed / (2f * v.Decel);
            if (distToEnd > stopDist + 7f) return true;   // henüz karar mesafesinde değil
            ref Segment c = ref Net.Segments[connector];
            var j = Net.Junctions[c.StartNode];
            var sig = Net.SignalAtEnd(lane);
            if (sig == SignalState.Red) return false;
            if (sig == SignalState.Yellow && distToEnd > stopDist * 0.85f + 0.5f) return false;
            if (j.ConflictsWithReserved(connector)) return false;
            // kutuyu tıkama: hedef şeritte yer var mı
            var tl = _onSeg[c.ToLane];
            int pending = j.CountReservedInto(c.ToLane, Net);
            float need = (pending + 1) * (v.Length + MinGap + 0.5f);
            bool room = tl.Count == 0 || tl[0].S - tl[0].Length > need - 0.5f;
            if (!room && v.Wait < 14f) return false;
            j.Reserve(connector, v.Id);
            v.Reserved = true;
            v.ReservedJunction = c.StartNode;
            v.Signal = c.Turn == TurnKind.Left ? (byte)1 : (c.Turn == TurnKind.Right ? (byte)2 : (byte)0);
            return true;
        }

        private void Advance(SimVehicle v, float ds)
        {
            v.S += ds;
            int guard = 0;
            while (guard++ < 8)
            {
                ref Segment cur = ref Net.Segments[v.Seg];
                if (v.S <= cur.Length) break;
                if (v.RouteIdx + 1 >= v.Route.Count)
                {
                    // rota sonu: harita kenarındaysa çık, değilse şerit sonunda bekle
                    if ((Net.Map.Nodes[cur.EndNode].Flags & NodeFlags.MapEdge) != 0 && cur.Kind == SegKind.Lane && v.Owner < 0)
                    {
                        v.Despawn = true;
                    }
                    v.S = cur.Length;
                    v.Speed = 0f;
                    break;
                }
                int next = v.Route[v.RouteIdx + 1];
                if (Net.Segments[next].Kind == SegKind.Connector && !v.Reserved)
                {
                    // izin alınmadan kavşağa girilmez (yüksek hızda atlanmışsa zorla rezerve et)
                    var j = Net.Junctions[Net.Segments[next].StartNode];
                    if (j.ConflictsWithReserved(next) && v.Speed < 4f) { v.S = cur.Length; v.Speed = 0f; break; }
                    j.Reserve(next, v.Id);
                    v.Reserved = true;
                    v.ReservedJunction = Net.Segments[next].StartNode;
                }
                float rest = v.S - cur.Length;
                _onSeg[v.Seg].Remove(v);
                bool leavingConnector = cur.Kind == SegKind.Connector;
                v.RouteIdx++;
                v.Seg = next;
                v.S = rest;
                Insert(v, next);
                if (leavingConnector)
                {
                    ReleaseReservation(v);
                    v.Signal = 0;
                    if (v.Kind == VehicleKind.Bus) v.BusStopS = -1f;
                    // harita kenarına giden şeride girdiyse ve ortam aracıysa, çıkışta yok olsun
                }
            }
        }

        // ------------------------------------------------------------------ istatistik
        public int CountInDistrict(int district)
        {
            int c = 0;
            foreach (var v in Vehicles) if (Net.Segments[v.Seg].District == district) c++;
            return c;
        }
    }
}
