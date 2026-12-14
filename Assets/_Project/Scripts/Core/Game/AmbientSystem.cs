using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Şehrin canlılığı: ilçe ve saate göre ortam trafiği (özel araçlar, dolmuş, otobüs) ve yaya kalabalığı.
    /// Hedef sayıya yavaşça yaklaşır; yeni gelenler mümkünse kamera dışında ya da harita kenarından girer.
    /// </summary>
    public sealed class AmbientSystem
    {
        private readonly GameSession _g;
        private float _carTimer, _pedTimer;
        private readonly int[] _carCount, _pedCount;
        private readonly int[] _busCount;
        public float Density = 1f;          // kalite ayarı (0.4 düşük .. 1 yüksek)
        public float PedDensity = 1f;

        public AmbientSystem(GameSession g)
        {
            _g = g;
            int n = g.City.Districts.Count;
            _carCount = new int[n];
            _pedCount = new int[n];
            _busCount = new int[n];
        }

        private double TimeFactor(bool peds)
        {
            double h = _g.State.DayHours;
            if (h < 5) return peds ? 0.25 : 0.4;
            if (h < 7) return peds ? 0.45 : 0.7;
            if (h < 10) return 1.15;
            if (h < 17) return 1.0;
            if (h < 20) return 1.2;
            if (h < 23) return peds ? 0.75 : 0.85;
            return peds ? 0.4 : 0.55;
        }

        public int TargetCars(int d)
        {
            var dd = _g.City.Districts[d];
            double locked = _g.IsUnlocked(d) ? 1.0 : 0.75;
            return (int)Math.Round(dd.AmbientCars * TimeFactor(false) * Density * locked);
        }

        public int TargetPeds(int d)
        {
            var dd = _g.City.Districts[d];
            double locked = _g.IsUnlocked(d) ? 1.0 : 0.7;
            return (int)Math.Round(dd.Pedestrians * TimeFactor(true) * PedDensity * locked);
        }

        private void Count()
        {
            Array.Clear(_carCount, 0, _carCount.Length);
            Array.Clear(_pedCount, 0, _pedCount.Length);
            Array.Clear(_busCount, 0, _busCount.Length);
            var segs = _g.Net.Segments;
            foreach (var v in _g.Traffic.Vehicles)
            {
                if (v.Owner >= 0) continue;
                int d = segs[v.Seg].District;
                if (d >= _carCount.Length) continue;
                if (v.Kind == VehicleKind.Bus) _busCount[d]++;
                else _carCount[d]++;
            }
            foreach (var p in _g.Peds.Peds)
            {
                if (p.Passenger >= 0) continue;
                int d = _g.Map.Roads[p.Road].District;
                if (d < _pedCount.Length) _pedCount[d]++;
            }
        }

        /// <summary>Açılışta şehri doldurur (görüş alanı kontrolü yok).</summary>
        public void Populate()
        {
            Count();
            for (int d = 0; d < _carCount.Length; d++)
            {
                int need = TargetCars(d) - _carCount[d];
                for (int i = 0; i < need; i++) SpawnCar(d, true);
                for (int i = _busCount[d]; i < _g.Db.BusPerDistrict; i++) SpawnBus(d);
                int pneed = TargetPeds(d) - _pedCount[d];
                for (int i = 0; i < pneed; i++) _g.Peds.SpawnRandom(r => _g.Map.Roads[r].District == d, true);
            }
        }

        private bool SpawnCar(int district, bool allowInView)
        {
            var models = _g.Db.TrafficModels;
            if (models.Count == 0) return false;
            double total = 0;
            foreach (var m in models) total += m.Weight;
            double x = _g.Rng.NextDouble() * total;
            var pick = models[0];
            foreach (var m in models) { x -= m.Weight; if (x <= 0) { pick = m; break; } }
            uint paint = _g.Db.TrafficPaints.Count > 0 ? _g.Db.TrafficPaints[_g.Rng.Range(0, _g.Db.TrafficPaints.Count)] : 0xDDDDDDFF;
            if (pick.Model == "dolmus") paint = 0xF2C230FF;
            // %25 ihtimalle şehir dışından gelsin
            int lane = -1;
            float s = 0f;
            if (!allowInView && _g.Rng.Chance(0.25))
            {
                lane = _g.Traffic.RandomEdgeEntry();
                if (lane >= 0 && _g.Net.Segments[lane].District == district && _g.Traffic.HasRoom(lane, 5f, pick.Length)) s = 5f;
                else lane = -1;
            }
            if (lane < 0 && !_g.Traffic.RandomFreeSpot(l => _g.Net.Segments[l].District == district, pick.Length, out lane, out s, allowInView)) return false;
            var v = _g.Traffic.Spawn(VehicleKind.Car, lane, s, _g.ModelIndex(pick.Model), paint, pick.Length, pick.MaxSpeed * _g.Rng.Range(0.85f, 1.05f));
            v.Speed = allowInView ? v.MaxSpeed * 0.5f : 0f;
            v.SpawnFade = allowInView ? 1f : 0f;
            v.DistrictMask = 0xFFFFFFFF;
            return true;
        }

        private void SpawnBus(int district)
        {
            var b = _g.Db.Bus;
            if (!_g.Traffic.RandomFreeSpot(l => _g.Net.Segments[l].District == district && (_g.Map.Roads[_g.Net.Segments[l].Road].Flags & RoadFlags.Avenue) != 0, b.Length, out int lane, out float s, true)
                && !_g.Traffic.RandomFreeSpot(l => _g.Net.Segments[l].District == district, b.Length, out lane, out s, true)) return;
            var v = _g.Traffic.Spawn(VehicleKind.Bus, lane, s, _g.ModelIndex(b.Model), b.Paint, b.Length, b.MaxSpeed);
            v.DistrictMask = 1u << district;
            v.SpawnFade = 1f;
        }

        public void Tick(float dt)
        {
            _carTimer -= dt;
            _pedTimer -= dt;
            if (_carTimer > 0f && _pedTimer > 0f) return;
            Count();
            if (_carTimer <= 0f)
            {
                _carTimer = 0.35f;
                for (int d = 0; d < _carCount.Length; d++)
                {
                    int target = TargetCars(d);
                    if (_carCount[d] < target) SpawnCar(d, false);
                    else if (_carCount[d] > target + 3) RemoveOneCar(d);
                    if (_busCount[d] < _g.Db.BusPerDistrict && _g.Rng.Chance(0.05)) SpawnBus(d);
                }
            }
            if (_pedTimer <= 0f)
            {
                _pedTimer = 0.2f;
                for (int d = 0; d < _pedCount.Length; d++)
                {
                    int target = TargetPeds(d);
                    if (_pedCount[d] < target) _g.Peds.SpawnRandom(r => _g.Map.Roads[r].District == d, false);
                }
            }
        }

        private void RemoveOneCar(int district)
        {
            // görüş alanı dışındaki bir ortam aracını kaldır
            foreach (var v in _g.Traffic.Vehicles)
            {
                if (v.Owner >= 0 || v.Kind != VehicleKind.Car) continue;
                if (_g.Net.Segments[v.Seg].District != district) continue;
                if (_g.Traffic.InAvoidRect(v.Pos)) continue;
                _g.Traffic.Remove(v);
                return;
            }
        }
    }
}
