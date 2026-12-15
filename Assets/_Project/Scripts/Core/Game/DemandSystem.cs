using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>Bir taksi çağrısı (bekleyen ya da taşınan yolcu).</summary>
    public sealed class PassengerRequest
    {
        public int Id;
        public PassengerTypeDef Type;
        public int District;
        public int Spot;
        public int DestSpot = -1;
        public int DestAirport = -1;
        public float Age;
        public float Patience;
        public int Taxi = -1;
        public SimPed Ped;
        public bool Boarded;
        public bool Done;
        public int Group = 1;
        public int PickupLane;
        public float PickupS;
        public float WaitedSeconds;
        public float Surge;
        public Vec2 PickupPos => Ped != null ? Ped.Pos : default;
    }

    /// <summary>
    /// Talep: ilçe nüfusu, saat, iş yoğunluğu, turizm, gece hayatı, trafik, şehir olayları, reklam, itibar ve
    /// araştırmalara göre Poisson süreciyle yolcu üretir. Tamamen rastgele değil: her ilçenin günlük ritmi vardır.
    /// </summary>
    public sealed class DemandSystem
    {
        private readonly GameSession _g;
        public readonly List<PassengerRequest> Requests = new List<PassengerRequest>(64);
        private int _nextId = 1;
        private readonly double[] _typeWeights;
        private readonly List<int>[] _spotsByDistrict;
        private readonly HashSet<int> _busySpots = new HashSet<int>();
        public readonly double[] RatePerMinute;      // ilçe başına anlık talep (yolcu/dk)
        public readonly int[] Waiting;               // ilçe başına bekleyen yolcu
        public readonly float[] Surge;               // ilçe başına talep/arz baskısı 0..1

        public event Action<PassengerRequest> Spawned;
        public event Action<PassengerRequest> Lost;

        public DemandSystem(GameSession g)
        {
            _g = g;
            _typeWeights = new double[g.Db.PassengerTypes.Count];
            int dc = Math.Max(g.City.Districts.Count, g.Map.Districts.Length);
            _spotsByDistrict = new List<int>[dc];
            for (int i = 0; i < dc; i++) _spotsByDistrict[i] = new List<int>();
            for (int i = 0; i < g.Map.Spots.Length; i++)
            {
                int d = g.Map.Spots[i].District;
                if (d < dc) _spotsByDistrict[d].Add(i);
            }
            RatePerMinute = new double[dc];
            Waiting = new int[dc];
            Surge = new float[dc];
        }

        public double TotalRatePerMinute
        {
            get { double s = 0; for (int i = 0; i < RatePerMinute.Length; i++) if (_g.IsUnlocked(i)) s += RatePerMinute[i]; return s; }
        }

        public int TotalWaiting
        {
            get { int c = 0; foreach (var r in Requests) if (!r.Boarded && !r.Done) c++; return c; }
        }

        /// <summary>Saate göre talep eğrisi (ilçe karakterine göre şekillenir).</summary>
        public static double TimeCurve(double h, DistrictDef d)
        {
            double baseCurve;
            if (h < 5) baseCurve = 0.35 + 0.1 * (5 - h) / 5 * d.Nightlife;
            else if (h < 7) baseCurve = 0.35 + (h - 5) * 0.3;
            else if (h < 10) baseCurve = 0.95 + 0.4 * Math.Exp(-Math.Pow(h - 8.5, 2) / 1.2) * (0.6 + d.Business);
            else if (h < 16) baseCurve = 0.9 + 0.15 * d.Tourism;
            else if (h < 21) baseCurve = 0.95 + 0.5 * Math.Exp(-Math.Pow(h - 18.5, 2) / 1.8) * (0.6 + d.Business * 0.8);
            else baseCurve = 0.6 + 0.6 * d.Nightlife;
            return baseCurve;
        }

        private double EventMult(int district, string typeId)
        {
            var s = _g.State;
            if (string.IsNullOrEmpty(s.ActiveEvent) || s.EventEndsAt <= s.PlayClock) return 1.0;
            var ev = _g.Db.Events.Find(e => e.Id == s.ActiveEvent);
            if (ev == null) return 1.0;
            if (!string.IsNullOrEmpty(ev.District) && _g.City.Districts[district].Id != ev.District) return 1.0;
            if (!string.IsNullOrEmpty(ev.PassengerType) && typeId != null && typeId != ev.PassengerType) return 1.0;
            return ev.DemandMult;
        }

        public double DistrictRate(int i)
        {
            var d = _g.City.Districts[i];
            var b = _g.Db.Balance;
            double rate = b.DemandPerMinute * d.Demand * d.Population * TimeCurve(_g.State.DayHours, d);
            rate *= _g.Mods.Mult("demand");
            rate *= 1.0 + 0.08 * _g.State.Development(d.Id);
            rate *= 0.7 + 0.6 * _g.State.Reputation / 100.0;
            rate *= 1.0 - 0.15 * Math.Max(0, d.Traffic - 0.8);
            if (_g.MarketingActive) rate *= 1.0 + b.MarketingBoost;
            rate *= EventMult(i, null);
            return rate;
        }

        private string ActiveEventType()
        {
            var s = _g.State;
            if (string.IsNullOrEmpty(s.ActiveEvent)) return null;
            var ev = _g.Db.Events.Find(e => e.Id == s.ActiveEvent);
            return ev?.PassengerType;
        }

        private void UpdateTypeWeights(int district)
        {
            var d = _g.City.Districts[district];
            double h = _g.State.DayHours;
            int lvl = _g.State.CompanyLevel;
            var types = _g.Db.PassengerTypes;
            for (int i = 0; i < types.Count; i++)
            {
                var t = types[i];
                double w;
                switch (t.Id)
                {
                    case "regular": w = 1.0; break;
                    case "tourist": w = d.Tourism * (h >= 9 && h < 21 ? 0.75 : 0.25) * _g.Mods.Mult("tourist_demand"); break;
                    case "business": w = d.Business * ((h >= 7 && h < 10.5) || (h >= 17 && h < 20) ? 0.7 : 0.25); break;
                    case "vip": w = lvl >= 3 ? 0.035 * (d.Business + d.Tourism) * _g.Mods.Mult("vip_demand") : 0.0; break;
                    case "airport": w = (lvl >= 2 ? 0.14 : 0.05) * _g.Mods.Mult("airport_demand") * (_g.Map.AirportExits.Length > 0 ? 1 : 0); break;
                    case "emergency": w = 0.025; break;
                    case "corporate": w = lvl >= 3 ? d.Business * 0.18 * _g.Mods.Mult("corporate_demand") : 0.0; break;
                    default: w = 0.1; break;
                }
                if (h >= 21 || h < 3) { if (t.Id == "regular") w *= 1.0 + d.Nightlife * 0.5; }
                if (t.Id == ActiveEventType()) w *= EventMult(district, t.Id) * 2.0;
                if (_g.Progress.ActiveContractType == t.Id) w *= 2.5;
                _typeWeights[i] = Math.Max(0, w);
            }
        }

        private int PickType()
        {
            double total = 0;
            for (int i = 0; i < _typeWeights.Length; i++) total += _typeWeights[i];
            double x = _g.Rng.NextDouble() * total;
            for (int i = 0; i < _typeWeights.Length; i++)
            {
                x -= _typeWeights[i];
                if (x <= 0) return i;
            }
            return 0;
        }

        private static double SpotAffinity(SpotKind k, string typeId, bool night)
        {
            switch (typeId)
            {
                case "tourist": return k == SpotKind.Tourism ? 4 : (k == SpotKind.Hotel ? 3 : (k == SpotKind.Shopping ? 1.5 : 0.4));
                case "business":
                case "corporate": return k == SpotKind.Business ? 4 : (k == SpotKind.Hotel ? 1.2 : 0.5);
                case "vip": return k == SpotKind.Hotel ? 3 : (k == SpotKind.Business ? 2 : 0.6);
                case "airport": return k == SpotKind.Hotel ? 3 : (k == SpotKind.Residential ? 1.5 : 0.8);
                case "emergency": return k == SpotKind.Residential ? 2 : 1;
                default:
                    if (night && k == SpotKind.Nightlife) return 3;
                    return k == SpotKind.Residential ? 2.2 : (k == SpotKind.Shopping ? 1.4 : 1);
            }
        }

        private int PickSpot(int district, string typeId, bool asDestination, Vec2 avoid)
        {
            var list = _spotsByDistrict[district];
            if (list.Count == 0) return -1;
            bool night = _g.IsNight;
            double total = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                double x = pass == 1 ? _g.Rng.NextDouble() * total : 0;
                for (int i = 0; i < list.Count; i++)
                {
                    int si = list[i];
                    var sp = _g.Map.Spots[si];
                    if (!asDestination && _busySpots.Contains(si)) continue;
                    if (asDestination && Vec2.SqrDistance(sp.Door, avoid) < 70f * 70f) continue;
                    double w = sp.Weight * SpotAffinity(sp.Kind, typeId, night);
                    if (asDestination && typeId == "emergency" && sp.Kind == SpotKind.Hospital) w *= 20;
                    if (asDestination)
                    {
                        // kısa yolculuklar daha sık (idle temposu): uzaklıkla azalan ağırlık, uzun yolculuk yine mümkün
                        double dk = Vec2.Distance(sp.Door, avoid) / DestinationFalloff;
                        w /= 1.0 + dk * dk;
                    }
                    if (pass == 0) total += w;
                    else { x -= w; if (x <= 0) return si; }
                }
                if (total <= 0) return -1;
            }
            return list[list.Count - 1];
        }

        private int PickDestinationDistrict(int from)
        {
            int n = _g.City.Districts.Count;
            if (_g.Rng.Chance(0.6) || n == 1) return from;
            double total = 0;
            for (int i = 0; i < n; i++) if (_g.IsUnlocked(i) && i != from) total += 1.0;
            if (total <= 0) return from;
            double x = _g.Rng.NextDouble() * total;
            for (int i = 0; i < n; i++)
            {
                if (!_g.IsUnlocked(i) || i == from) continue;
                x -= 1.0;
                if (x <= 0) return i;
            }
            return from;
        }

        /// <summary>Varış noktası seçiminde uzaklık ölçeği (m).</summary>
        public const double DestinationFalloff = 260.0;

        public int MaxWaitingPerDistrict => 4 + _g.State.Vehicles.Count / 2;

        public void Tick(float dt)
        {
            var dist = _g.City.Districts;
            // talep/arz baskısı: bekleyen yolcu / boştaki taksi
            int freeTaxis = _g.Fleet.CountSearching();
            // ilk yolcu: oyunun ilk saniyelerinde boştaki taksinin yakınında hemen bir çağrı (oyuncu beklemesin)
            if (_g.State.Stat("trips") == 0 && Requests.Count == 0 && freeTaxis > 0)
            {
                _firstCallTimer += dt;
                if (_firstCallTimer > 2.5f) { _firstCallTimer = -20f; SpawnNearFreeTaxi(); }
            }
            for (int i = 0; i < dist.Count && i < RatePerMinute.Length; i++)
            {
                if (!_g.IsUnlocked(i)) { RatePerMinute[i] = 0; continue; }
                RatePerMinute[i] = DistrictRate(i);
                double expected = RatePerMinute[i] / 60.0 * dt;
                if (Waiting[i] >= MaxWaitingPerDistrict) continue;
                if (_g.Rng.NextDouble() < expected) SpawnRequest(i);
            }
            for (int i = 0; i < Waiting.Length; i++) Waiting[i] = 0;
            for (int k = Requests.Count - 1; k >= 0; k--)
            {
                var r = Requests[k];
                if (r.Done) { Requests.RemoveAt(k); continue; }
                if (!r.Boarded)
                {
                    r.Age += dt;
                    if (r.District < Waiting.Length) Waiting[r.District]++;
                    float patience = r.Patience * (r.Taxi >= 0 ? 2.2f : 1f);
                    if (r.Age > patience && r.Taxi < 0) Expire(r, k);
                    else if (r.Ped != null && r.Ped.Mode == PedMode.Hail)
                        r.Ped.Anim = r.Taxi >= 0 ? PedAnim.Hail : (r.Age % 7f < 1.6f ? PedAnim.Hail : PedAnim.Idle);
                }
            }
            for (int i = 0; i < Surge.Length; i++)
            {
                float target = Waiting[i] <= 0 ? 0f : (float)Mathx.Clamp((Waiting[i] - freeTaxis * 0.5) / 6.0, 0, 1);
                Surge[i] = Surge[i] + (target - Surge[i]) * Math.Min(1f, dt * 0.2f);
            }
        }

        private float _firstCallTimer;

        /// <summary>Boştaki ilk taksiye yakın (40–160 m) bir kapıdan çağrı üretir.</summary>
        private void SpawnNearFreeTaxi()
        {
            Vec2 p = default;
            bool found = false;
            foreach (var u in _g.Fleet.Units)
                if (u.State == TaxiState.SearchingPassenger && u.Sim != null) { p = u.Sim.Pos; found = true; break; }
            if (!found) return;
            int bestSpot = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < _g.Map.Spots.Length; i++)
            {
                var sp = _g.Map.Spots[i];
                if (!_g.IsUnlocked(sp.District) || _busySpots.Contains(i)) continue;
                float d = Vec2.Distance(sp.Door, p);
                float score = Math.Abs(d - 90f);
                if (score < bestScore) { bestScore = score; bestSpot = i; }
            }
            if (bestSpot >= 0) SpawnRequest(_g.Map.Spots[bestSpot].District, bestSpot);
        }

        public PassengerRequest SpawnRequest(int district) { return SpawnRequest(district, -1); }

        public PassengerRequest SpawnRequest(int district, int forcedSpot)
        {
            UpdateTypeWeights(district);
            int ti = forcedSpot >= 0 ? 0 : PickType();
            var type = _g.Db.PassengerTypes[ti];
            int spot = forcedSpot >= 0 ? forcedSpot : PickSpot(district, type.Id, false, default);
            if (spot < 0) return null;
            var sp = _g.Map.Spots[spot];
            var req = new PassengerRequest
            {
                Id = _nextId++,
                Type = type,
                District = district,
                Spot = spot,
                Patience = type.Patience * (float)_g.Mods.Mult("patience"),
                Group = type.Id == "tourist" || type.Id == "regular" ? (_g.Rng.Chance(0.25) ? 2 + _g.Rng.Range(0, 3) : 1) : 1,
            };
            if (type.Id == "airport" && _g.Map.AirportExits.Length > 0)
            {
                // en yakın havalimanı çıkışı
                int best = 0;
                float bd = float.MaxValue;
                for (int i = 0; i < _g.Map.AirportExits.Length; i++)
                {
                    float d = Vec2.SqrDistance(_g.Map.Nodes[_g.Map.AirportExits[i].Node].Pos, sp.Door);
                    if (d < bd) { bd = d; best = i; }
                }
                req.DestAirport = best;
            }
            else
            {
                int dd = PickDestinationDistrict(district);
                req.DestSpot = PickSpot(dd, type.Id, true, sp.Door);
                if (req.DestSpot < 0) req.DestSpot = PickSpot(district, type.Id, true, sp.Door);
                if (req.DestSpot < 0) return null;
            }
            _g.Net.CurbToLane(sp.Road, sp.Side, sp.S, out req.PickupLane, out req.PickupS);
            req.Ped = _g.Peds.SpawnAtDoor(sp, req.Id);
            req.Surge = Surge[Math.Min(district, Surge.Length - 1)];
            _busySpots.Add(spot);
            Requests.Add(req);
            Spawned?.Invoke(req);
            return req;
        }

        private void Expire(PassengerRequest r, int index)
        {
            r.Done = true;
            _busySpots.Remove(r.Spot);
            if (r.Ped != null) _g.Peds.Release(r.Ped);
            r.Ped = null;
            Requests.RemoveAt(index);
            _g.State.AddStat("lost_passengers", 1);
            _g.State.Reputation = Mathx.Clamp(_g.State.Reputation + _g.Db.Balance.ReputationPerLostPassenger * r.Type.ReputationWeight, 0, 100);
            Lost?.Invoke(r);
        }

        public void OnBoarded(PassengerRequest r)
        {
            r.Boarded = true;
            r.WaitedSeconds = r.Age;
            _busySpots.Remove(r.Spot);
        }

        public void Complete(PassengerRequest r)
        {
            r.Done = true;
            r.Ped = null;
        }

        /// <summary>Atanmış taksi işi bıraktıysa (arıza vb.) yolcu yeniden beklemeye döner.</summary>
        public void Unassign(PassengerRequest r)
        {
            r.Taxi = -1;
        }

        public PassengerRequest Find(int id)
        {
            for (int i = 0; i < Requests.Count; i++) if (Requests[i].Id == id) return Requests[i];
            return null;
        }
    }
}
