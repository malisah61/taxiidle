using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    public enum TaxiState
    {
        Idle, SearchingPassenger, GoingToPickup, PickingUpPassenger, DrivingToDestination,
        DroppingOffPassenger, ReturningToGarage, Refueling, Maintenance, Disabled
    }

    /// <summary>Bir taksinin çalışma anı durumu (kalıcı veri OwnedVehicle'da).</summary>
    public sealed class TaxiUnit
    {
        public OwnedVehicle Data;
        public VehicleDef Def;
        public TaxiState State = TaxiState.Idle;
        public SimVehicle Sim;
        public PassengerRequest Request;
        public float Timer;
        public float StateTime;
        public double TripMeters;
        public double LastTripEnd;
        public bool OffMap;
        public int OffMapExit = -1;
        public bool ServiceRequested;
        public bool AtStation;
        public bool Parked = true;
        public Vec2 ParkPos;
        public int Facility = -1;
        public float RetryTimer;
        public float PickupDistance;

        public Vec2 Position => Sim != null ? Sim.Pos : ParkPos;
        public bool Busy => State == TaxiState.GoingToPickup || State == TaxiState.PickingUpPassenger || State == TaxiState.DrivingToDestination || State == TaxiState.DroppingOffPassenger;
    }

    /// <summary>
    /// Merkezi filo yöneticisi: her taksinin durum makinesi, çağrı dağıtımı (dispatch), yakıt/bakım/arıza,
    /// vardiya ve garaj dönüşleri. Taksiler kendi GameObject/Update'leri olmadan, tek döngüde güncellenir.
    /// </summary>
    public sealed class FleetSystem
    {
        private readonly GameSession _g;
        public readonly List<TaxiUnit> Units = new List<TaxiUnit>();
        private readonly List<int> _route = new List<int>(64);
        private float _dispatchTimer;
        public const float AirportExtraMeters = 2600f;
        public const float AirportTripSeconds = 26f;
        public float DispatchRange = 420f;

        public FleetSystem(GameSession g) { _g = g; }

        private GameState S => _g.State;

        public TaxiUnit Find(int vehicleId)
        {
            for (int i = 0; i < Units.Count; i++) if (Units[i].Data.Id == vehicleId) return Units[i];
            return null;
        }

        public TaxiUnit FindBySim(SimVehicle v)
        {
            for (int i = 0; i < Units.Count; i++) if (Units[i].Sim == v) return Units[i];
            return null;
        }

        public int CountSearching()
        {
            int c = 0;
            foreach (var u in Units) if (u.State == TaxiState.SearchingPassenger) c++;
            return c;
        }

        public int CountActiveTrips()
        {
            int c = 0;
            foreach (var u in Units) if (u.State == TaxiState.DrivingToDestination || u.State == TaxiState.PickingUpPassenger || u.State == TaxiState.DroppingOffPassenger) c++;
            return c;
        }

        // ------------------------------------------------------------------ kurulum
        public void RebuildFromState()
        {
            Units.Clear();
            foreach (var v in S.Vehicles) Add(v, true);
        }

        public void Add(OwnedVehicle v, bool scatter = false)
        {
            var u = new TaxiUnit { Data = v, Def = _g.Db.Vehicle(v.ClassId) ?? _g.Db.Vehicles[0], LastTripEnd = S.PlayClock };
            u.ParkPos = GaragePos(v.HomeDistrict);
            Units.Add(u);
            if (scatter && CanOperate(u))
            {
                // yükleme sonrası: taksiler zaten sokakta çalışıyormuş gibi açık ilçelere dağılır
                uint mask = _g.UnlockedMask;
                if (_g.Traffic.RandomFreeSpot(l => ((mask >> _g.Net.Segments[l].District) & 1u) != 0, u.Def.Length, out int lane, out float s, true))
                {
                    SpawnSim(u, lane, s);
                    SetState(u, TaxiState.SearchingPassenger);
                    _g.Traffic.StartCruise(u.Sim);
                }
            }
        }

        public int BestHomeDistrict()
        {
            int best = 0, bestFree = int.MinValue;
            for (int i = 0; i < _g.City.Districts.Count; i++)
            {
                if (!_g.IsUnlocked(i)) continue;
                string id = _g.City.Districts[i].Id;
                int lvl = S.GarageLevel(id);
                int cap = lvl <= 0 ? 0 : _g.Db.Balance.GarageBaseCapacity + _g.Db.Balance.GarageCapacityPerLevel * (lvl - 1);
                int used = 0;
                foreach (var v in S.Vehicles) if (v.HomeDistrict == i) used++;
                if (cap - used > bestFree) { bestFree = cap - used; best = i; }
            }
            return best;
        }

        private int FacilityFor(FacilityKind kind, int district, Vec2 near)
        {
            int best = -1;
            float bd = float.MaxValue;
            var fac = _g.Map.Facilities;
            for (int i = 0; i < fac.Length; i++)
            {
                if (fac[i].Kind != kind) continue;
                if (district >= 0 && fac[i].District != district) continue;
                if (!_g.IsUnlocked(fac[i].District) && kind != FacilityKind.Garage) continue;
                float d = Vec2.SqrDistance(fac[i].Pos, near);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        public Vec2 GaragePos(int district)
        {
            int f = FacilityFor(FacilityKind.Garage, district, default);
            if (f < 0) f = FacilityFor(FacilityKind.Garage, -1, default);
            return f >= 0 ? _g.Map.Facilities[f].Pos : default;
        }

        // ------------------------------------------------------------------ durum yardımcıları
        public Driver DriverOnShift(TaxiUnit u) => u.Def.Autonomous ? null : _g.Drivers.OnShift(u.Data);

        public bool HasDriverNow(TaxiUnit u) => u.Def.Autonomous || _g.Drivers.OnShift(u.Data) != null;

        public bool CanOperate(TaxiUnit u)
        {
            if (u.Data.Paused) return false;
            if (!HasDriverNow(u)) return false;
            if (u.Data.Condition <= 3) return false;
            return true;
        }

        /// <summary>Arayüz için durum anahtarı (Localization "st_...").</summary>
        public string StatusKey(TaxiUnit u)
        {
            if (u.State == TaxiState.Idle)
            {
                if (u.Data.Paused) return "st_Paused";
                if (!HasDriverNow(u)) return (u.Data.DayDriver < 0 && u.Data.NightDriver < 0) ? "st_NoDriver" : "st_OffShift";
            }
            return "st_" + u.State;
        }

        private void SetState(TaxiUnit u, TaxiState st)
        {
            u.State = st;
            u.StateTime = 0f;
            if (u.Sim != null)
            {
                u.Sim.Hazard = st == TaxiState.PickingUpPassenger || st == TaxiState.DroppingOffPassenger || st == TaxiState.Disabled || (st == TaxiState.Refueling && u.AtStation);
            }
        }

        private void SpawnSim(TaxiUnit u, int lane, float s)
        {
            u.Sim = _g.Traffic.Spawn(VehicleKind.Taxi, lane, s, _g.ModelIndex(u.Def.Model), u.Def.Paint, u.Def.Length, u.Def.MaxSpeed);
            u.Sim.Owner = u.Data.Id;
            u.Sim.Accel = u.Def.Accel;
            u.Sim.DistrictMask = _g.UnlockedMask;
            u.Sim.SpawnFade = 1f;
            u.Parked = false;
            RefreshSpeed(u);
        }

        private void Park(TaxiUnit u)
        {
            if (u.Sim != null)
            {
                u.ParkPos = u.Sim.Pos;
                _g.Traffic.Remove(u.Sim);
                u.Sim = null;
            }
            u.Parked = true;
            u.AtStation = false;
        }

        private bool TryUnpark(TaxiUnit u)
        {
            int f = FacilityFor(FacilityKind.Garage, u.Data.HomeDistrict, default);
            if (f < 0) f = FacilityFor(FacilityKind.Garage, -1, default);
            if (f < 0) return false;
            var fac = _g.Map.Facilities[f];
            _g.Net.CurbToLane(fac.Road, fac.Side, fac.S, out int lane, out float s);
            if (!_g.Traffic.HasRoom(lane, s, u.Def.Length, 2f)) return false;
            SpawnSim(u, lane, s);
            u.Sim.SpawnFade = 0f;
            return true;
        }

        public void RefreshSpeeds()
        {
            foreach (var u in Units) RefreshSpeed(u);
        }

        private void RefreshSpeed(TaxiUnit u)
        {
            if (u.Sim == null) return;
            var d = DriverOnShift(u);
            u.Sim.SpeedFactor = (float)Math.Min(1.6, _g.Eco.SpeedFactor(u.Def, u.Data, d));
            u.Sim.MaxSpeed = u.Def.MaxSpeed;
        }

        // ------------------------------------------------------------------ rota yardımcıları
        private bool RouteTo(TaxiUnit u, int lane, float s)
        {
            if (u.Sim == null) return false;
            if (_g.Net.Segments[u.Sim.Seg].Kind != SegKind.Lane) return false;   // kavşak içindeyken yeniden planlama yok
            if (!_g.Planner.Find(u.Sim.Seg, u.Sim.S, lane, s, _route)) return false;
            _g.Traffic.SetRoute(u.Sim, _route, s);
            return true;
        }

        private bool RouteToFacility(TaxiUnit u, int facility)
        {
            var fac = _g.Map.Facilities[facility];
            _g.Net.CurbToLane(fac.Road, fac.Side, fac.S, out int lane, out float s);
            return RouteTo(u, lane, s);
        }

        private bool RouteToAirport(TaxiUnit u, int exitIndex)
        {
            int node = _g.Map.AirportExits[exitIndex].Node;
            for (int l = 0; l < _g.Net.LaneCount; l++)
            {
                ref Segment sg = ref _g.Net.Segments[l];
                if (sg.Enabled && sg.EndNode == node) return RouteTo(u, l, Math.Max(1f, sg.Length - 2.5f));
            }
            return false;
        }

        private void GoHome(TaxiUnit u, TaxiState st)
        {
            int f = FacilityFor(FacilityKind.Garage, u.Data.HomeDistrict, u.Position);
            if (f < 0 || !RouteToFacility(u, f))
            {
                u.RetryTimer = 1f;
                return;
            }
            u.Facility = f;
            SetState(u, st);
        }

        private void GoRefuel(TaxiUnit u)
        {
            var kind = u.Def.Electric ? FacilityKind.Charger : FacilityKind.Fuel;
            int f = FacilityFor(kind, -1, u.Position);
            if (f < 0) f = FacilityFor(FacilityKind.Garage, u.Data.HomeDistrict, u.Position);
            if (f < 0 || !RouteToFacility(u, f)) { u.RetryTimer = 1f; return; }
            u.Facility = f;
            u.AtStation = false;
            SetState(u, TaxiState.Refueling);
        }

        // ------------------------------------------------------------------ olaylar
        public void OnShiftChanged()
        {
            bool notified = false;
            foreach (var u in Units)
            {
                RefreshSpeed(u);
                if (u.State == TaxiState.SearchingPassenger && !CanOperate(u))
                {
                    GoHome(u, TaxiState.ReturningToGarage);
                    if (!notified && !_g.IsDayShift) { _g.Notify(NoticeKind.Warning, Localization.Get("no_driver_night")); notified = true; }
                }
            }
        }

        public void OnDistrictsChanged()
        {
            uint m = _g.UnlockedMask;
            foreach (var u in Units) if (u.Sim != null) u.Sim.DistrictMask = m;
        }

        public void OnAssignmentChanged(int vehicleId)
        {
            var u = Find(vehicleId);
            if (u == null) return;
            RefreshSpeed(u);
            if (u.State == TaxiState.SearchingPassenger && !CanOperate(u)) GoHome(u, TaxiState.ReturningToGarage);
        }

        public void OnPauseChanged(int vehicleId) => OnAssignmentChanged(vehicleId);

        public CommandResult SendToService(int vehicleId)
        {
            var u = Find(vehicleId);
            if (u == null) return CommandResult.Fail("locked");
            u.ServiceRequested = true;
            if (u.State == TaxiState.SearchingPassenger) GoHome(u, TaxiState.Maintenance);
            else if (u.State == TaxiState.Idle) { SetState(u, TaxiState.Maintenance); u.Timer = ServiceTime(u); }
            return CommandResult.Success;
        }

        private float ServiceTime(TaxiUnit u) => _g.Db.Balance.ServiceSeconds * (float)(0.5 + (100 - u.Data.Condition) / 100.0);

        // ------------------------------------------------------------------ adım
        public void Tick(float dt)
        {
            for (int i = 0; i < Units.Count; i++) TickUnit(Units[i], dt);
            _dispatchTimer -= dt;
            if (_dispatchTimer <= 0f)
            {
                _dispatchTimer = 0.4f;
                Dispatch();
            }
        }

        private void TickUnit(TaxiUnit u, float dt)
        {
            u.StateTime += dt;
            if (u.RetryTimer > 0f) u.RetryTimer -= dt;
            if (u.Sim != null && !u.Sim.Active) u.Sim = null;   // simülasyondan düşmüşse
            if (u.Sim != null) Drive(u, dt);
            switch (u.State)
            {
                case TaxiState.Idle:
                    if (u.RetryTimer <= 0f && CanOperate(u))
                    {
                        if (u.Data.Condition < _g.Db.Balance.MaintenanceThreshold || u.ServiceRequested)
                        {
                            SetState(u, TaxiState.Maintenance);
                            u.Timer = ServiceTime(u);
                            break;
                        }
                        if (TryUnpark(u)) { SetState(u, TaxiState.SearchingPassenger); _g.Traffic.StartCruise(u.Sim); }
                        else u.RetryTimer = 0.7f;
                    }
                    break;

                case TaxiState.SearchingPassenger:
                    if (u.Sim == null) { SetState(u, TaxiState.Idle); break; }
                    if (u.RetryTimer > 0f) break;
                    if (!CanOperate(u)) { GoHome(u, TaxiState.ReturningToGarage); break; }
                    if (u.ServiceRequested || u.Data.Condition < _g.Db.Balance.MaintenanceThreshold) { GoHome(u, TaxiState.Maintenance); break; }
                    if (u.Data.Fuel < _g.Db.Balance.RefuelThreshold) { GoRefuel(u); break; }
                    break;

                case TaxiState.GoingToPickup:
                {
                    var r = u.Request;
                    if (r == null || r.Done || r.Ped == null)
                    {
                        u.Request = null;
                        if (u.Sim != null) _g.Traffic.StartCruise(u.Sim);
                        SetState(u, TaxiState.SearchingPassenger);
                        break;
                    }
                    if (u.Sim != null && u.Sim.Arrived)
                    {
                        Vec2 door = CarDoor(u);
                        _g.Peds.Board(r.Ped, door);
                        u.Timer = _g.Db.Balance.PickupBoardSeconds;
                        SetState(u, TaxiState.PickingUpPassenger);
                    }
                    else if (u.StateTime > 120f)
                    {
                        // takıldı: işi bırak, başka taksi alsın
                        r.Taxi = -1;
                        u.Request = null;
                        if (u.Sim != null) _g.Traffic.StartCruise(u.Sim);
                        SetState(u, TaxiState.SearchingPassenger);
                    }
                    break;
                }

                case TaxiState.PickingUpPassenger:
                    u.Timer -= dt;
                    if (u.Timer <= 0f)
                    {
                        var r = u.Request;
                        _g.Demand.OnBoarded(r);
                        if (r.Ped != null) r.Ped.Despawn = true;
                        r.Ped = null;
                        u.TripMeters = 0;
                        bool ok = r.DestAirport >= 0 ? RouteToAirport(u, r.DestAirport) : RouteToSpot(u, r.DestSpot);
                        if (!ok)
                        {
                            // hedefe rota yok: kısa mesafeli say ve indir
                            u.Timer = _g.Db.Balance.DropoffSeconds;
                            BeginDropoff(u);
                            break;
                        }
                        SetState(u, TaxiState.DrivingToDestination);
                    }
                    break;

                case TaxiState.DrivingToDestination:
                    if (u.OffMap)
                    {
                        u.Timer -= dt;
                        if (u.Timer <= 0f) ReturnFromAirport(u);
                        break;
                    }
                    if (u.Sim != null && u.Sim.Arrived)
                    {
                        if (u.Request != null && u.Request.DestAirport >= 0) GoOffMap(u);
                        else BeginDropoff(u);
                    }
                    else if (u.StateTime > 240f) BeginDropoff(u);
                    break;

                case TaxiState.DroppingOffPassenger:
                    u.Timer -= dt;
                    if (u.Timer <= 0f) AfterTrip(u);
                    break;

                case TaxiState.ReturningToGarage:
                    if (u.Sim == null || u.Sim.Arrived)
                    {
                        Park(u);
                        u.ParkPos = GaragePos(u.Data.HomeDistrict);
                        SetState(u, TaxiState.Idle);
                        u.RetryTimer = 2f;
                    }
                    else if (CanOperate(u) && u.StateTime > 3f && !u.ServiceRequested)
                    {
                        // vardiya geri geldiyse işe devam
                        _g.Traffic.StartCruise(u.Sim);
                        SetState(u, TaxiState.SearchingPassenger);
                    }
                    else if (u.StateTime > 150f) { Park(u); SetState(u, TaxiState.Idle); }
                    break;

                case TaxiState.Refueling:
                    if (!u.AtStation)
                    {
                        if (u.Sim == null || u.Sim.Arrived || u.StateTime > 150f)
                        {
                            u.AtStation = true;
                            u.Timer = _g.Db.Balance.RefuelSeconds * (float)_g.Mods.Mult("refuel_time");
                            if (u.Sim != null) u.Sim.Hazard = true;
                        }
                    }
                    else
                    {
                        u.Timer -= dt;
                        if (u.Timer <= 0f)
                        {
                            u.Data.Fuel = 100;
                            u.AtStation = false;
                            S.AddStat("refuels", 1);
                            if (u.Sim != null) { u.Sim.Hazard = false; _g.Traffic.StartCruise(u.Sim); }
                            SetState(u, TaxiState.SearchingPassenger);
                        }
                    }
                    break;

                case TaxiState.Maintenance:
                    if (u.Sim != null)
                    {
                        if (u.Sim.Arrived || u.StateTime > 150f)
                        {
                            Park(u);
                            u.ParkPos = GaragePos(u.Data.HomeDistrict);
                            u.Timer = ServiceTime(u);
                        }
                        break;
                    }
                    u.Timer -= dt;
                    if (u.Timer <= 0f)
                    {
                        u.Data.Condition = 100;
                        u.Data.Fuel = 100;
                        u.ServiceRequested = false;
                        S.AddStat("services", 1);
                        SetState(u, TaxiState.Idle);
                    }
                    break;

                case TaxiState.Disabled:
                    u.Timer -= dt;
                    if (u.Timer <= 0f)
                    {
                        // çekici garaja götürdü
                        Park(u);
                        u.ParkPos = GaragePos(u.Data.HomeDistrict);
                        SetState(u, TaxiState.Maintenance);
                        u.Timer = ServiceTime(u) + 4f;
                    }
                    break;
            }
            if (u.Sim != null) u.Sim.Hazard = u.State == TaxiState.PickingUpPassenger || u.State == TaxiState.DroppingOffPassenger || u.State == TaxiState.Disabled || (u.State == TaxiState.Refueling && u.AtStation);
        }

        private bool RouteToSpot(TaxiUnit u, int spot)
        {
            var sp = _g.Map.Spots[spot];
            _g.Net.CurbToLane(sp.Road, sp.Side, sp.S, out int lane, out float s);
            return RouteTo(u, lane, s);
        }

        public Vec2 CarDoor(TaxiUnit u)
        {
            if (u.Sim == null) return u.Position;
            return u.Sim.Pos + u.Sim.Dir.RightPerp * 1.0f - u.Sim.Dir * 0.3f;
        }

        /// <summary>Sürüş: kilometreye göre yakıt, aşınma, arıza ve yolculuk mesafesi.</summary>
        private void Drive(TaxiUnit u, float dt)
        {
            double meters = u.Sim.Speed * dt;
            if (meters <= 0) return;
            double km = meters * _g.Db.Balance.KmPerMeter;
            var d = DriverOnShift(u);
            u.Data.Odometer += meters;
            u.Data.Fuel = Math.Max(0, u.Data.Fuel - km * _g.Eco.FuelDrainPerKm(u.Def, u.Data));
            u.Data.Condition = Math.Max(0, u.Data.Condition - km * _g.Eco.WearPerKm(u.Def, u.Data, d));
            if (u.State == TaxiState.DrivingToDestination) u.TripMeters += meters;
            if (u.State == TaxiState.SearchingPassenger && _g.Rng.NextDouble() < km * _g.Eco.BreakdownChancePerKm(u.Def, u.Data, d))
                Breakdown(u);
        }

        private void Breakdown(TaxiUnit u)
        {
            _g.Traffic.StopHere(u.Sim);
            SetState(u, TaxiState.Disabled);
            u.Timer = 7f;
            S.AddStat("breakdowns", 1);
            _g.Notify(NoticeKind.Warning, Localization.Format("breakdown", u.Data.Name));
        }

        private void GoOffMap(TaxiUnit u)
        {
            u.OffMapExit = u.Request.DestAirport;
            u.TripMeters += AirportExtraMeters;
            Park(u);
            u.OffMap = true;
            u.Timer = AirportTripSeconds;
        }

        private void ReturnFromAirport(TaxiUnit u)
        {
            // önce ücreti öde, sonra aynı çıkıştan şehre geri gir
            Payout(u, true);
            u.OffMap = false;
            int node = _g.Map.AirportExits[Math.Max(0, u.OffMapExit)].Node;
            int laneIn = -1;
            for (int l = 0; l < _g.Net.LaneCount; l++)
            {
                ref Segment sg = ref _g.Net.Segments[l];
                if (sg.Enabled && sg.StartNode == node) { laneIn = l; break; }
            }
            if (laneIn >= 0 && _g.Traffic.HasRoom(laneIn, 6f, u.Def.Length))
            {
                SpawnSim(u, laneIn, 6f);
                u.Sim.SpawnFade = 0f;
                FinishTripState(u);
            }
            else
            {
                u.ParkPos = GaragePos(u.Data.HomeDistrict);
                u.Request = null;
                SetState(u, TaxiState.Idle);
                u.RetryTimer = 1f;
            }
        }

        private void BeginDropoff(TaxiUnit u)
        {
            var r = u.Request;
            if (r != null && r.DestSpot >= 0 && u.Sim != null)
            {
                var sp = _g.Map.Spots[r.DestSpot];
                _g.Peds.SpawnAlight(CarDoor(u), sp);
            }
            u.Timer = _g.Db.Balance.DropoffSeconds;
            SetState(u, TaxiState.DroppingOffPassenger);
            Payout(u, false);
        }

        /// <summary>Ücret hesaplama ve ödeme; istatistik, tecrübe, itibar, görev ilerlemesi.</summary>
        private void Payout(TaxiUnit u, bool airport)
        {
            var r = u.Request;
            if (r == null) return;
            var driver = DriverOnShift(u);
            var input = new TripInput
            {
                Passenger = r.Type,
                Vehicle = u.Def,
                Owned = u.Data,
                Driver = driver,
                District = r.District < _g.City.Districts.Count ? _g.City.Districts[r.District] : null,
                Meters = Math.Max(60, u.TripMeters),
                WaitSeconds = r.WaitedSeconds,
                Surge = r.Surge,
                Night = _g.IsNight,
                GroupSize = r.Group,
                Airport = airport || r.DestAirport >= 0,
            };
            var fare = _g.Eco.ComputeFare(input);
            _g.Earn(fare.Total);
            _g.Spend(fare.OperatingCost, false);
            _g.Finance.SessionFuel += fare.OperatingCost;
            _g.Finance.SessionTrips++;
            _g.Demand.Complete(r);

            var b = _g.Db.Balance;
            u.Data.Trips++;
            u.Data.Earnings += fare.Profit;
            double cycle = S.PlayClock - u.LastTripEnd;
            u.LastTripEnd = S.PlayClock;
            if (cycle > 5 && cycle < 600) u.Data.AvgCycle = u.Data.AvgCycle <= 0 ? cycle : u.Data.AvgCycle * 0.85 + cycle * 0.15;
            u.Data.AvgNet = u.Data.AvgNet <= 0 ? fare.Profit : u.Data.AvgNet * 0.85 + fare.Profit * 0.15;
            S.ResearchPoints += (b.RpPerTrip + b.RpPerKm * fare.Km) * _g.Mods.Mult("research_speed");
            double repGain = fare.Satisfaction >= 0.7 ? b.ReputationPerGoodTrip * _g.Mods.Mult("reputation_gain") : (fare.Satisfaction < 0.4 ? b.ReputationPerBadTrip : 0);
            S.Reputation = Mathx.Clamp(S.Reputation + repGain * r.Type.ReputationWeight, 0, 100);
            if (driver != null)
            {
                driver.Trips++;
                driver.Earned += fare.Total;
                driver.Rating = driver.Rating * 0.95f + (float)(1 + 4 * fare.Satisfaction) * 0.05f;
                _g.Drivers.AddXp(driver, b.XpPerTrip + b.XpPerKm * fare.Km);
            }
            string districtId = input.District != null ? input.District.Id : "";
            S.DistrictTrips[districtId] = (S.DistrictTrips.TryGetValue(districtId, out int dt) ? dt : 0) + 1;
            S.AddStat("trips", 1);
            S.AddStat("trips_" + r.Type.Id, 1);
            S.AddStat("km", fare.Km);
            if (_g.IsNight) S.AddStat("night_trips", 1);
            if (fare.Satisfaction >= 0.7) S.AddStat("happy_trips", 1);
            _g.Progress.OnTrip(r.Type.Id, r.District, _g.IsNight, fare.Satisfaction >= 0.7, fare.Total);
            _g.RaiseTrip(new TripResult
            {
                Vehicle = u.Data.Id,
                Driver = driver != null ? driver.Id : -1,
                PassengerType = r.Type.Id,
                District = r.District,
                Fare = fare,
                Position = u.Sim != null ? u.Sim.Pos : _g.Map.Nodes[_g.Map.AirportExits[Math.Max(0, u.OffMapExit)].Node].Pos,
                Night = _g.IsNight,
            });
        }

        private void AfterTrip(TaxiUnit u)
        {
            u.Request = null;
            FinishTripState(u);
        }

        private void FinishTripState(TaxiUnit u)
        {
            u.Request = null;
            if (u.Sim == null) { SetState(u, TaxiState.Idle); return; }
            var b = _g.Db.Balance;
            if (!CanOperate(u)) { GoHome(u, TaxiState.ReturningToGarage); if (u.State == TaxiState.ReturningToGarage) return; }
            else if (u.ServiceRequested || u.Data.Condition < b.MaintenanceThreshold) { GoHome(u, TaxiState.Maintenance); if (u.State == TaxiState.Maintenance) return; }
            else if (u.Data.Fuel < b.RefuelThreshold) { GoRefuel(u); if (u.State == TaxiState.Refueling) return; }
            _g.Traffic.StartCruise(u.Sim);
            SetState(u, TaxiState.SearchingPassenger);
        }

        // ------------------------------------------------------------------ dağıtım
        private bool Accepts(TaxiUnit u, PassengerRequest r)
        {
            var t = r.Type;
            if (t.Required.Count > 0 && !t.Required.Contains(u.Def.Id)) return false;
            switch (u.Data.Focus)
            {
                case "airport": return t.Id == "airport" || t.Id == "business" || t.Id == "corporate" || t.Id == "emergency";
                case "vip": return t.Id == "vip" || t.Id == "business" || t.Id == "corporate" || t.Id == "emergency";
                case "tourist": return t.Id == "tourist" || t.Id == "regular" || t.Id == "emergency";
                default: return true;
            }
        }

        private void Dispatch()
        {
            var reqs = _g.Demand.Requests;
            float range = DispatchRange * (float)_g.Mods.Mult("dispatch");
            for (int k = 0; k < reqs.Count; k++)
            {
                var r = reqs[k];
                if (r.Done || r.Boarded || r.Taxi >= 0 || r.Ped == null || r.Ped.Mode != PedMode.Hail) continue;
                TaxiUnit best = null;
                float bestScore = float.MaxValue;
                Vec2 p = r.Ped.Pos;
                foreach (var u in Units)
                {
                    if (u.State != TaxiState.SearchingPassenger || u.Sim == null || u.RetryTimer > 0f) continue;
                    if (_g.Net.Segments[u.Sim.Seg].Kind != SegKind.Lane) continue;
                    if (!Accepts(u, r)) continue;
                    float nav = 1f + u.Data.UpgradeLevel("navigation") * 0.08f;
                    float d = Vec2.Distance(u.Sim.Pos, p);
                    if (d > range * nav) continue;
                    float score = d;
                    if (r.Type.Preferred.Contains(u.Def.Id)) score *= 0.8f;
                    if (u.Data.Focus != "general") score *= 0.7f;
                    if (score < bestScore) { bestScore = score; best = u; }
                }
                if (best == null) continue;
                if (!RouteTo(best, r.PickupLane, r.PickupS)) { best.RetryTimer = 0.5f; continue; }
                r.Taxi = best.Data.Id;
                best.Request = r;
                best.PickupDistance = Vec2.Distance(best.Sim.Pos, p);
                SetState(best, TaxiState.GoingToPickup);
            }
        }

        /// <summary>Kayıt anında taşınmakta olan yolcuların tahmini ücreti (uygulama kapanırsa kaybolmasın).</summary>
        public double InProgressTripValue()
        {
            double sum = 0;
            foreach (var u in Units)
            {
                if (u.Request == null || !u.Request.Boarded || u.Request.Done) continue;
                var input = new TripInput
                {
                    Passenger = u.Request.Type, Vehicle = u.Def, Owned = u.Data, Driver = DriverOnShift(u),
                    District = u.Request.District < _g.City.Districts.Count ? _g.City.Districts[u.Request.District] : null,
                    Meters = Math.Max(150, u.TripMeters), WaitSeconds = u.Request.WaitedSeconds, Night = _g.IsNight, GroupSize = u.Request.Group,
                };
                var f = _g.Eco.ComputeFare(input);
                sum += Math.Max(0, f.BaseFare + f.DistanceFare - f.OperatingCost);
            }
            return sum;
        }
    }
}
