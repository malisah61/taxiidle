using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    public enum NoticeKind { Info, Good, Warning, Money, LevelUp, Achievement, Event }

    public struct Notice
    {
        public NoticeKind Kind;
        public string Text;
        public string Voice;      // ses kaydı anahtarı (anons), boş olabilir
    }

    /// <summary>Bir komutun sonucu: başarısızsa arayüzde gösterilecek yerelleştirme anahtarı.</summary>
    public struct CommandResult
    {
        public bool Ok;
        public string Error;
        public static CommandResult Success => new CommandResult { Ok = true };
        public static CommandResult Fail(string key) => new CommandResult { Ok = false, Error = key };
    }

    public interface ITimeSource
    {
        DateTime UtcNow { get; }
        DateTime LocalNow { get; }
    }

    public sealed class SystemTimeSource : ITimeSource
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public DateTime LocalNow => DateTime.Now;
    }

    /// <summary>Son 5 dakikanın gelir/gideri (saatlik projeksiyon) ve oturum toplamları.</summary>
    public sealed class FinanceTracker
    {
        private const int Bins = 300;
        private readonly double[] _inc = new double[Bins];
        private readonly double[] _exp = new double[Bins];
        private int _head;
        private double _binTime;
        private double _filled;
        public double SessionIncome, SessionFuel, SessionSalaries, SessionGarage, SessionPurchases;
        public int SessionTrips;

        public void AddIncome(double v) { _inc[_head] += v; SessionIncome += v; }
        public void AddExpense(double v) { _exp[_head] += v; }

        public void Tick(float dt)
        {
            _binTime += dt;
            while (_binTime >= 1.0)
            {
                _binTime -= 1.0;
                _head = (_head + 1) % Bins;
                _inc[_head] = 0;
                _exp[_head] = 0;
                _filled = Math.Min(Bins, _filled + 1);
            }
        }

        public double WindowSeconds => Math.Max(20, _filled);

        public double IncomePerHour
        {
            get { double s = 0; for (int i = 0; i < Bins; i++) s += _inc[i]; return s / WindowSeconds * 3600.0; }
        }

        public double ExpensePerHour
        {
            get { double s = 0; for (int i = 0; i < Bins; i++) s += _exp[i]; return s / WindowSeconds * 3600.0; }
        }

        public double NetPerHour => IncomePerHour - ExpensePerHour;
        public double NetPerMinute => NetPerHour / 60.0;
    }

    /// <summary>
    /// Oyunun tek giriş noktası: veri, durum, harita, simülasyonlar ve sistemler. Unity'den bağımsızdır;
    /// Runtime her kare Update(dt) çağırır, arayüz komutları (BuyVehicle vb.) buradan verir.
    /// Sabit adımlı (20 Hz) ilerler; böylece sonuçlar kare hızından bağımsız ve test edilebilir.
    /// </summary>
    public sealed class GameSession
    {
        public const float Step = 0.05f;

        public readonly GameDatabase Db;
        public readonly GameState State;
        public readonly CityDef City;
        public readonly CityMap Map;
        public readonly RoadNetwork Net;
        public readonly RoutePlanner Planner;
        public readonly TrafficSim Traffic;
        public readonly PedestrianSim Peds;
        public readonly Modifiers Mods = new Modifiers();
        public readonly Economy Eco;
        public readonly FleetSystem Fleet;
        public readonly DemandSystem Demand;
        public readonly DriverSystem Drivers;
        public readonly ProgressSystem Progress;
        public readonly AmbientSystem Ambient;
        public readonly FinanceTracker Finance = new FinanceTracker();
        public ITimeSource Time;
        public Rng Rng;
        /// <summary>Araç model adları (görsel ağ dizini). Runtime aynı sırayla ağları yükler.</summary>
        public readonly List<string> ModelNames = new List<string>();
        private float _acc;
        private float _secondAcc;

        public event Action<Notice> Notified;
        public event Action<TripResult> TripCompleted;
        public event Action StateChanged;

        public bool IsNight => State.DayHours < 6.0 || State.DayHours >= 19.0;
        public bool IsDayShift => State.DayHours >= 6.0 && State.DayHours < 18.0;

        /// <summary>0 tam gündüz .. 1 tam gece (görsel geçiş için yumuşak).</summary>
        public float NightFactor
        {
            get
            {
                double h = State.DayHours;
                if (h >= 7.0 && h < 18.0) return 0f;
                if (h >= 20.0 || h < 5.0) return 1f;
                if (h >= 18.0) return (float)((h - 18.0) / 2.0);
                return (float)(1.0 - (h - 5.0) / 2.0);
            }
        }

        public GameSession(GameDatabase db, CityMap map, GameState state, ITimeSource time = null)
        {
            Db = db;
            Map = map;
            Time = time ?? new SystemTimeSource();
            State = state ?? NewGame(db);
            City = db.City(State.CityId) ?? db.Cities[0];
            // harita ilçeleri şehir verisiyle aynı sırada olmalı (dizinler her yerde ortak kullanılır)
            for (int i = 0; i < City.Districts.Count; i++)
                if (i >= map.Districts.Length || map.Districts[i].Key != City.Districts[i].Id)
                    throw new InvalidOperationException("Harita ilçeleri şehir verisiyle uyuşmuyor: " + City.Districts[i].Id);
            Rng = new Rng(0) { S0 = State.RngS0, S1 = State.RngS1 };
            if (Rng.S0 == 0 && Rng.S1 == 0) Rng = new Rng(12345);
            foreach (var v in db.Vehicles) if (!ModelNames.Contains(v.Model)) ModelNames.Add(v.Model);
            foreach (var t in db.TrafficModels) if (!ModelNames.Contains(t.Model)) ModelNames.Add(t.Model);
            if (!ModelNames.Contains(db.Bus.Model)) ModelNames.Add(db.Bus.Model);
            Net = new RoadNetwork(map);
            Planner = new RoutePlanner(Net);
            Traffic = new TrafficSim(Net, Rng.NextULong());
            Peds = new PedestrianSim(Net, Rng.NextULong());
            Mods.Rebuild(db, State);
            Eco = new Economy(db, Mods) { City = City, StateReputation = State.Reputation };
            Drivers = new DriverSystem(this);
            Demand = new DemandSystem(this);
            Fleet = new FleetSystem(this);
            Progress = new ProgressSystem(this);
            Ambient = new AmbientSystem(this);
            EnsureStartingState();
            Fleet.RebuildFromState();
            Ambient.Populate();
        }

        /// <summary>İlk oyun: başlangıç parası, ilk ilçe, bir taksi, bir tam gün şoför.</summary>
        public static GameState NewGame(GameDatabase db)
        {
            var s = new GameState { Cash = db.Balance.StartCash };
            return s;
        }

        private void EnsureStartingState()
        {
            if (State.UnlockedDistricts.Count == 0 && City.Districts.Count > 0)
            {
                var first = City.Districts[0];
                State.UnlockedDistricts.Add(first.Id);
                if (State.GarageLevel(first.Id) == 0) State.GarageLevels[first.Id] = 1;
            }
            if (State.Vehicles.Count == 0 && State.PlayClock <= 0.001)
            {
                int extra = (int)Math.Round(Mods["start_vehicles"]);
                for (int i = 0; i < 1 + extra; i++)
                {
                    var v = AddVehicle(Db.Vehicles[0].Id, 0);
                    var d = Drivers.Generate(0, ShiftKind.Full, Rng.NextULong());
                    State.Drivers.Add(d);
                    Drivers.Assign(d.Id, v.Id);
                }
            }
            if (State.HirePool.Count == 0) Drivers.RefreshPool(false);
            Progress.EnsureMissions();
        }

        public int ModelIndex(string model)
        {
            int i = ModelNames.IndexOf(model);
            return i < 0 ? 0 : i;
        }

        public OwnedVehicle AddVehicle(string classId, int homeDistrict)
        {
            var def = Db.Vehicle(classId);
            var v = new OwnedVehicle
            {
                Id = State.NextVehicleId++,
                ClassId = classId,
                Name = def.Name.Get(Localization.Turkish) + " #" + State.NextVehicleId.ToString("00"),
                HomeDistrict = homeDistrict,
            };
            State.Vehicles.Add(v);
            return v;
        }

        // ------------------------------------------------------------------ zaman
        public void Update(float dt)
        {
            if (dt > 0.5f) dt = 0.5f;
            _acc += dt;
            int guard = 0;
            while (_acc >= Step && guard++ < 12)
            {
                _acc -= Step;
                Tick(Step);
            }
            if (guard >= 12) _acc = 0f;
        }

        /// <summary>Kare çizim aralığı için (önceki ve şimdiki simülasyon durumu arasında) karışım oranı.</summary>
        public float Alpha => _acc / Step;

        public void Tick(float dt)
        {
            State.PlayClock += dt;
            double hours = dt / Db.Balance.GameHourSeconds;
            bool wasDay = IsDayShift;
            State.DayHours += hours;
            if (State.DayHours >= 24.0) { State.DayHours -= 24.0; State.GameDay++; }
            Traffic.Step(dt);
            Peds.Step(dt);
            Demand.Tick(dt);
            Fleet.Tick(dt);
            Ambient.Tick(dt);
            Finance.Tick(dt);
            _secondAcc += dt;
            if (_secondAcc >= 1f)
            {
                float sdt = _secondAcc;
                _secondAcc = 0f;
                PayRunningCosts(sdt);
                Drivers.TickSecond(sdt);
                Progress.TickSecond(sdt);
                Eco.StateReputation = State.Reputation;
            }
            if (wasDay != IsDayShift) Fleet.OnShiftChanged();
        }

        private void PayRunningCosts(float seconds)
        {
            double salaries = 0;
            foreach (var d in State.Drivers) salaries += Eco.SalaryPerHour(d);
            double garages = 0;
            foreach (var kv in State.GarageLevels) garages += Eco.GarageUpkeepPerHour(kv.Value);
            double sal = salaries * seconds / 3600.0;
            double gar = garages * seconds / 3600.0;
            Spend(sal + gar, false);
            Finance.SessionSalaries += sal;
            Finance.SessionGarage += gar;
        }

        // ------------------------------------------------------------------ para
        public void Earn(double amount)
        {
            if (amount <= 0 || double.IsNaN(amount)) return;
            State.Cash += amount;
            State.RunEarnings += amount;
            State.LifetimeEarnings += amount;
            Finance.AddIncome(amount);
            State.AddStat("earned", amount);
        }

        /// <summary>Gider öder; kasa eksiye düşmez (yetmezse kalan borç yazılmaz, sadece kasa sıfırlanır).</summary>
        public void Spend(double amount, bool purchase)
        {
            if (amount <= 0 || double.IsNaN(amount)) return;
            State.Cash = Math.Max(0, State.Cash - amount);
            if (!purchase) Finance.AddExpense(amount);
            else Finance.SessionPurchases += amount;
            State.AddStat(purchase ? "spent_purchases" : "spent_operating", amount);
        }

        public bool TryPay(double amount)
        {
            if (amount > State.Cash + 1e-6) return false;
            Spend(amount, true);
            return true;
        }

        public void Notify(NoticeKind kind, string text, string voice = null)
        {
            Notified?.Invoke(new Notice { Kind = kind, Text = text, Voice = voice });
        }

        public void RaiseTrip(TripResult r) => TripCompleted?.Invoke(r);
        public void RaiseChanged() => StateChanged?.Invoke();

        public void RebuildModifiers()
        {
            Mods.Rebuild(Db, State);
            Fleet.RefreshSpeeds();
        }

        // ------------------------------------------------------------------ ilçeler ve garajlar
        public bool IsUnlocked(string districtId) => State.UnlockedDistricts.Contains(districtId);
        public bool IsUnlocked(int districtIndex) => districtIndex >= 0 && districtIndex < City.Districts.Count && State.UnlockedDistricts.Contains(City.Districts[districtIndex].Id);

        public uint UnlockedMask
        {
            get
            {
                uint m = 0;
                for (int i = 0; i < City.Districts.Count; i++) if (IsUnlocked(i)) m |= 1u << i;
                return m;
            }
        }

        public int GarageCapacity
        {
            get
            {
                int cap = 0;
                foreach (var kv in State.GarageLevels)
                    if (kv.Value > 0) cap += Db.Balance.GarageBaseCapacity + Db.Balance.GarageCapacityPerLevel * (kv.Value - 1);
                return cap;
            }
        }

        public int FleetCap => Math.Min(GarageCapacity, Db.LevelDef(State.CompanyLevel).FleetCap);
        public int DriverCap => Db.LevelDef(State.CompanyLevel).DriverCap;

        public CommandResult UnlockDistrict(string id)
        {
            var d = City.Districts.Find(x => x.Id == id);
            if (d == null) return CommandResult.Fail("locked");
            if (IsUnlocked(id)) return CommandResult.Success;
            if (State.CompanyLevel < d.RequiredLevel) return CommandResult.Fail("requires_level");
            double cost = Eco.DistrictUnlockCost(d);
            if (!TryPay(cost)) return CommandResult.Fail("not_enough_cash");
            State.UnlockedDistricts.Add(id);
            if (State.GarageLevel(id) == 0) State.GarageLevels[id] = 1;
            Fleet.OnDistrictsChanged();
            Progress.OnDistrictUnlocked(d);
            Notify(NoticeKind.Good, Localization.Format("district_unlocked", d.Name), "district_unlocked");
            RaiseChanged();
            return CommandResult.Success;
        }

        public CommandResult UpgradeGarage(string districtId)
        {
            if (!IsUnlocked(districtId)) return CommandResult.Fail("locked");
            int lvl = State.GarageLevel(districtId);
            if (lvl >= Db.Balance.GarageMaxLevel) return CommandResult.Fail("max");
            double cost = Eco.GarageUpgradeCost(lvl);
            if (!TryPay(cost)) return CommandResult.Fail("not_enough_cash");
            State.GarageLevels[districtId] = lvl + 1;
            State.AddStat("garage_upgrades", 1);
            RaiseChanged();
            return CommandResult.Success;
        }

        // ------------------------------------------------------------------ araçlar
        public bool VehicleClassUnlocked(VehicleDef v)
        {
            if (State.CompanyLevel < v.UnlockLevel) return false;
            if (!string.IsNullOrEmpty(v.RequiresResearch) && !State.ResearchDone.Contains(v.RequiresResearch)) return false;
            return true;
        }

        public double VehiclePrice(VehicleDef v) => Eco.VehiclePrice(v, State.Vehicles.Count + 1);

        public CommandResult BuyVehicle(string classId, int homeDistrict = -1)
        {
            var def = Db.Vehicle(classId);
            if (def == null) return CommandResult.Fail("locked");
            if (!VehicleClassUnlocked(def)) return CommandResult.Fail("requires_level");
            if (State.Vehicles.Count >= Db.LevelDef(State.CompanyLevel).FleetCap) return CommandResult.Fail("fleet_cap");
            if (State.Vehicles.Count >= GarageCapacity) return CommandResult.Fail("garage_full");
            double price = VehiclePrice(def);
            if (!TryPay(price)) return CommandResult.Fail("not_enough_cash");
            if (homeDistrict < 0 || !IsUnlocked(homeDistrict)) homeDistrict = Fleet.BestHomeDistrict();
            var v = AddVehicle(classId, homeDistrict);
            State.AddStat("vehicles_bought", 1);
            Fleet.Add(v);
            Progress.OnVehicleBought(v);
            Notify(NoticeKind.Good, Localization.Format("vehicle_bought", def.Name), "vehicle_bought");
            RaiseChanged();
            return CommandResult.Success;
        }

        public double UpgradeCost(OwnedVehicle v, UpgradeDef u) => Eco.UpgradeCost(Db.Vehicle(v.ClassId), u, v.UpgradeLevel(u.Id));

        public CommandResult UpgradeVehicle(int vehicleId, string upgradeId)
        {
            var v = State.Vehicle(vehicleId);
            var u = Db.Upgrade(upgradeId);
            if (v == null || u == null) return CommandResult.Fail("locked");
            int lvl = v.UpgradeLevel(upgradeId);
            if (lvl >= u.MaxLevel) return CommandResult.Fail("max");
            double cost = UpgradeCost(v, u);
            if (!TryPay(cost)) return CommandResult.Fail("not_enough_cash");
            v.Upgrades[upgradeId] = lvl + 1;
            State.AddStat("upgrades", 1);
            Fleet.RefreshSpeeds();
            Progress.OnUpgrade();
            RaiseChanged();
            return CommandResult.Success;
        }

        public CommandResult SetFocus(int vehicleId, string focus)
        {
            var v = State.Vehicle(vehicleId);
            if (v == null) return CommandResult.Fail("locked");
            v.Focus = focus;
            RaiseChanged();
            return CommandResult.Success;
        }

        public CommandResult SetPaused(int vehicleId, bool paused)
        {
            var v = State.Vehicle(vehicleId);
            if (v == null) return CommandResult.Fail("locked");
            v.Paused = paused;
            Fleet.OnPauseChanged(vehicleId);
            RaiseChanged();
            return CommandResult.Success;
        }

        public CommandResult SendToService(int vehicleId) => Fleet.SendToService(vehicleId);

        // ------------------------------------------------------------------ pazarlama
        public double MarketingCost => Math.Max(500, Math.Round(Math.Max(0, Finance.NetPerMinute) * Db.Balance.MarketingCostMinutes));
        public bool MarketingActive => State.MarketingEndsAt > State.PlayClock;

        public CommandResult StartMarketing()
        {
            if (MarketingActive) return CommandResult.Fail("locked");
            if (!TryPay(MarketingCost)) return CommandResult.Fail("not_enough_cash");
            State.MarketingEndsAt = State.PlayClock + Db.Balance.MarketingSeconds;
            State.AddStat("marketing", 1);
            RaiseChanged();
            return CommandResult.Success;
        }

        /// <summary>Küresel genişleme: yeni oturum için sıfırlanmış durum (Runtime yeni GameSession kurar).</summary>
        public CommandResult TryBuildPrestigeState(out GameState next)
        {
            next = null;
            if (!Progress.PrestigeAvailable) return CommandResult.Fail("requires_level");
            next = Progress.BuildPrestigeState();
            return CommandResult.Success;
        }

        // ------------------------------------------------------------------ kayıt
        public string SaveToString()
        {
            State.RngS0 = Rng.S0;
            State.RngS1 = Rng.S1;
            State.PendingTripValue = Fleet.InProgressTripValue();
            State.LastSaveUtc = Time.UtcNow.Ticks;
            State.LastActiveUtc = Time.UtcNow.Ticks;
            return SaveSystem.Serialize(State);
        }

        /// <summary>Yüklemeden sonra: yarım kalan yolculukları öde, çevrimdışı kazancı hesapla.</summary>
        public OfflineReport ResumeAfterLoad()
        {
            if (State.PendingTripValue > 0)
            {
                double v = State.PendingTripValue;
                State.PendingTripValue = 0;
                Earn(v);
                State.AddStat("interrupted_trips_paid", v);
                Notify(NoticeKind.Money, Localization.Format("interrupted_trip", NumberFormat.Money(v, City.Currency)));
            }
            var report = OfflineCalculator.Compute(this, State.LastActiveUtc, Time.UtcNow.Ticks);
            OfflineCalculator.Apply(this, report);
            State.LastActiveUtc = Time.UtcNow.Ticks;
            Progress.TickSecond(0f);
            return report;
        }
    }

    public struct TripResult
    {
        public int Vehicle;
        public int Driver;
        public string PassengerType;
        public int District;
        public FareBreakdown Fare;
        public Vec2 Position;
        public bool Night;
    }
}
