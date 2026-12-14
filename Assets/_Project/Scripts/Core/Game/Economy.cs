using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Araştırma, genişleme bonusları ve sözleşme bonuslarından gelen değiştiricilerin toplamı (stat → toplam değer).
    /// Değişiklik olunca yeniden hesaplanır.
    /// </summary>
    public sealed class Modifiers
    {
        private readonly Dictionary<string, double> _sum = new Dictionary<string, double>();

        public double this[string stat] => _sum.TryGetValue(stat, out double v) ? v : 0;

        public void Rebuild(GameDatabase db, GameState s)
        {
            _sum.Clear();
            foreach (var id in s.ResearchDone)
            {
                var r = db.ResearchItem(id);
                if (r == null) continue;
                foreach (var e in r.Effects) Add(e.Stat, e.Value);
            }
            foreach (var b in db.PrestigeBonuses)
            {
                int lvl = s.PrestigeLevel(b.Id);
                if (lvl > 0) Add(b.Stat, b.PerLevel * lvl);
            }
            foreach (var kv in s.ContractBonuses) Add(kv.Key, kv.Value);
        }

        public void Add(string stat, double v)
        {
            if (string.IsNullOrEmpty(stat)) return;
            _sum[stat] = this[stat] + v;
        }

        /// <summary>1 + değer, en az 0.05.</summary>
        public double Mult(string stat) => Math.Max(0.05, 1.0 + this[stat]);
    }

    /// <summary>Bir yolculuğun ücret dökümü (arayüz ve istatistik için).</summary>
    public struct FareBreakdown
    {
        public double BaseFare, DistanceFare, ComfortBonus, ReputationBonus, DemandBonus, Tip;
        public double Total => BaseFare + DistanceFare + ComfortBonus + ReputationBonus + DemandBonus + Tip;
        public double OperatingCost;
        public double Profit => Total - OperatingCost;
        public double Satisfaction;
        public double Km;
    }

    /// <summary>Yolculuk girdileri.</summary>
    public struct TripInput
    {
        public PassengerTypeDef Passenger;
        public VehicleDef Vehicle;
        public OwnedVehicle Owned;
        public Driver Driver;
        public DistrictDef District;
        public double Meters;
        public double WaitSeconds;
        public double Surge;          // 0..1 (talep/arz)
        public bool Night;
        public int GroupSize;
        public bool Airport;
    }

    /// <summary>
    /// Ekonomi formülleri. Tüm sabitler BalanceConfig'ten; çarpanlar Modifiers'tan.
    /// TripIncome = Base + Distance + Comfort + Reputation + Demand + Tip; TripProfit = TripIncome - OperatingCost.
    /// </summary>
    public sealed class Economy
    {
        private readonly GameDatabase _db;
        private readonly BalanceConfig _b;
        public readonly Modifiers Mods;
        public CityDef City;

        public Economy(GameDatabase db, Modifiers mods)
        {
            _db = db;
            _b = db.Balance;
            Mods = mods;
        }

        public BalanceConfig Balance => _b;

        // --------------------------------------------------------------- araç ve sürücü etkileri
        public float VehicleComfort(VehicleDef v, OwnedVehicle o)
        {
            double c = v.Comfort;
            if (o != null)
            {
                c += o.UpgradeLevel("suspension") * Up("suspension");
                c += o.UpgradeLevel("comfort") * Up("comfort");
            }
            return (float)Mathx.Clamp(c, 0, 1.2);
        }

        private double Up(string id)
        {
            var u = _db.Upgrade(id);
            return u != null ? u.PerLevel : 0;
        }

        public double SpeedFactor(VehicleDef v, OwnedVehicle o, Driver d)
        {
            double f = Mods.Mult("speed");
            if (o != null) f *= 1.0 + o.UpgradeLevel("engine") * Up("engine") + o.UpgradeLevel("navigation") * Up("navigation") * 0.5 + o.UpgradeLevel("tires") * Up("tires") * 0.5;
            if (d != null)
            {
                f *= 1.0 + 0.24 * d.Speed;   // İstanbul taksicisi: yavaş şoför bile trafiğin hızında gider
                f *= 1.0 + AbilityValue(d, "speed");
            }
            else if (v.Autonomous) f *= 0.95 + Mods["autonomy"] * 0.5 + (o != null ? o.UpgradeLevel("autopilot") * Up("autopilot") * 0.5 : 0);
            return f;
        }

        public double AbilityValue(Driver d, string stat)
        {
            double sum = 0;
            foreach (var a in _db.Abilities)
                if (a.Stat == stat && d.Level >= a.Level) sum += a.Value;
            return sum;
        }

        public bool HasAbility(Driver d, string id)
        {
            foreach (var a in _db.Abilities) if (a.Id == id) return d.Level >= a.Level;
            return false;
        }

        // --------------------------------------------------------------- ücret
        public FareBreakdown ComputeFare(TripInput t)
        {
            var fb = new FareBreakdown();
            double km = Math.Max(0.2, t.Meters * _b.KmPerMeter);
            fb.Km = km;
            double cityMult = City != null ? City.FareMult : 1.0;
            double districtMult = t.District != null ? t.District.RevenueMult : 1.0;
            double typeMult = t.Passenger.FareMult;
            double classMult = t.Vehicle.FareMult;
            if (t.Vehicle.Electric) classMult *= 1.0 + Mods["ev_fare"];
            double global = Mods.Mult("fare") * cityMult * districtMult;
            if (t.Driver != null)
            {
                global *= 1.0 + AbilityValue(t.Driver, "fare");
                switch (t.Driver.Spec)
                {
                    case "airport": if (t.Airport || t.Passenger.Id == "airport") global *= 1.20; break;
                    case "vip": if (t.Passenger.Id == "vip" || t.Passenger.Id == "business") global *= 1.25; break;
                    case "business": if (t.Passenger.Id == "business" || t.Passenger.Id == "corporate") global *= 1.15; break;
                    case "night": if (t.Night) global *= 1.20; break;
                }
            }
            if (t.GroupSize > 1 && t.Owned != null) global *= 1.0 + t.Owned.UpgradeLevel("capacity") * Up("capacity");
            fb.BaseFare = _b.BaseFare * typeMult * classMult * global;
            fb.DistanceFare = _b.PerKm * km * typeMult * classMult * global;
            double sub = fb.BaseFare + fb.DistanceFare;
            float comfort = VehicleComfort(t.Vehicle, t.Owned);
            fb.ComfortBonus = sub * comfort * _b.ComfortBonusMax * Math.Min(2.0, t.Passenger.ComfortWeight);
            fb.ReputationBonus = sub * (StateReputation / 100.0) * _b.ReputationBonusMax;
            fb.DemandBonus = sub * Mathx.Clamp(t.Surge, 0, 1) * _b.SurgeMax;
            fb.Satisfaction = Satisfaction(t, comfort);
            double tipRate = t.Passenger.TipRate * Mods.Mult("tips");
            if (t.Driver != null)
            {
                tipRate *= 1.0 + AbilityValue(t.Driver, "tips");
                if (t.Driver.Spec == "tourist" && t.Passenger.Id == "tourist") tipRate *= 1.3;
            }
            if (t.Owned != null) tipRate *= 1.0 + t.Owned.UpgradeLevel("comfort") * Up("comfort");
            fb.Tip = (sub + fb.ComfortBonus) * tipRate * fb.Satisfaction * fb.Satisfaction * 2.0;
            fb.OperatingCost = TripCost(t.Vehicle, t.Owned, t.Driver, t.Meters);
            return fb;
        }

        /// <summary>İtibar ücret hesabında kullanılır (oturum atar).</summary>
        public double StateReputation = 50;

        public double Satisfaction(TripInput t, float comfort)
        {
            double s = 0.55 + comfort * 0.25;
            if (t.Driver != null) s += (t.Driver.Service - 0.4) * 0.3;
            else if (t.Vehicle.Autonomous) s += 0.05;
            double patience = t.Passenger.Patience * Mods.Mult("patience");
            s -= Mathx.Clamp(t.WaitSeconds / Math.Max(10, patience), 0, 1) * 0.3;
            if (t.Passenger.Preferred.Contains(t.Vehicle.Id)) s += 0.12;
            if (t.Passenger.Required.Count > 0 && !t.Passenger.Required.Contains(t.Vehicle.Id)) s -= 0.25;
            if (t.Owned != null && t.Owned.Condition < 40) s -= (40 - t.Owned.Condition) / 200.0;
            return Mathx.Clamp(s, 0.05, 1.0);
        }

        // --------------------------------------------------------------- giderler
        public double EnergyCostPerKm(VehicleDef v, OwnedVehicle o, Driver d)
        {
            double price = v.Electric ? _b.ElectricPricePerKm * Mods.Mult("electric_cost") : _b.FuelPricePerKm;
            double use = v.FuelUse * Mods.Mult("fuel");
            if (o != null) use *= Math.Max(0.25, 1.0 - o.UpgradeLevel("efficiency") * Up("efficiency"));
            if (d != null) use *= Math.Max(0.5, 1.0 - (d.Efficiency - 0.4) * 0.25 - AbilityValue(d, "fuel"));
            return price * use * Mods.Mult("costs");
        }

        public double MaintenanceCostPerKm(VehicleDef v, OwnedVehicle o)
        {
            return _b.MaintenancePerKm * v.MaintenanceCost * Mods.Mult("maintenance_cost") * Mods.Mult("costs");
        }

        public double TripCost(VehicleDef v, OwnedVehicle o, Driver d, double meters)
        {
            double km = meters * _b.KmPerMeter;
            return km * (EnergyCostPerKm(v, o, d) + MaintenanceCostPerKm(v, o));
        }

        /// <summary>Yakıt/şarj yüzdesi tüketimi (km başına).</summary>
        public double FuelDrainPerKm(VehicleDef v, OwnedVehicle o)
        {
            double r = _b.FuelPerKm * (v.Electric ? 1.25 : 1.0);
            if (o != null) r /= 1.0 + o.UpgradeLevel("battery") * Up("battery");
            return r;
        }

        public double WearPerKm(VehicleDef v, OwnedVehicle o, Driver d)
        {
            double r = _b.WearPerKm * Mods.Mult("wear") * (1.6 - v.Reliability);
            if (o != null) r *= Math.Max(0.4, 1.0 - o.UpgradeLevel("tires") * Up("tires") * 0.5);
            if (d != null) r *= Math.Max(0.5, 1.15 - d.Skill * 0.3);
            return r;
        }

        /// <summary>Km başına arıza olasılığı.</summary>
        public double BreakdownChancePerKm(VehicleDef v, OwnedVehicle o, Driver d)
        {
            double p = 0.004 * (1.05 - v.Reliability) * Mods.Mult("breakdown");
            if (o != null)
            {
                if (o.Condition < 50) p *= 1.0 + (50 - o.Condition) / 15.0;
                p *= Math.Max(0.3, 1.0 - o.UpgradeLevel("tires") * Up("tires") * 0.75 - o.UpgradeLevel("autopilot") * Up("autopilot") * 0.6);
            }
            if (d != null)
            {
                p *= Math.Max(0.3, 1.2 - d.Reliability * 0.6 - d.Skill * 0.2);
                p *= 1.0 - Math.Min(0.8, AbilityValue(d, "reliability"));
            }
            return p;
        }

        public double SalaryPerHour(Driver d)
        {
            var cls = _db.DriverClasses[Mathx.Clamp(d.ClassIndex, 0, _db.DriverClasses.Count - 1)];
            double s = _b.SalaryPerHourBase * cls.SalaryMult * (1.0 + 0.03 * (d.Level - 1));
            if (d.Shift == ShiftKind.Full) s *= 1.4;
            return s * Mods.Mult("salary") * Mods.Mult("costs");
        }

        public double GarageUpkeepPerHour(int level) => level <= 0 ? 0 : _b.GarageUpkeepPerHour * level * Mods.Mult("costs");

        // --------------------------------------------------------------- fiyatlar
        public double VehiclePrice(VehicleDef v, int fleetSize)
        {
            return Math.Round(v.Price * Math.Pow(_b.VehiclePriceGrowth, Math.Max(0, fleetSize - 1)));
        }

        public double UpgradeCost(VehicleDef v, UpgradeDef u, int currentLevel)
        {
            double basePrice = Math.Max(v.Price, 1500);
            return Math.Round(basePrice * u.CostFactor * Math.Pow(_b.UpgradeCostGrowth, currentLevel));
        }

        public double GarageUpgradeCost(int currentLevel)
        {
            return Math.Round(_b.GarageUpgradeBase * Math.Pow(_b.GarageUpgradeGrowth, Math.Max(0, currentLevel - 1)));
        }

        public double HireCost(Driver d) => Math.Round(SalaryPerHour(d) * _b.HireCostHours);
        public double TrainCost(Driver d) => Math.Round(SalaryPerHour(d) * _b.TrainCostHours);

        public double PromoteCost(Driver d)
        {
            int next = Math.Min(d.ClassIndex + 1, _db.DriverClasses.Count - 1);
            var cls = _db.DriverClasses[next];
            return Math.Round(_b.SalaryPerHourBase * cls.SalaryMult * _b.HireCostHours * _b.PromoteCostFactor);
        }

        public double DistrictUnlockCost(DistrictDef d) => Math.Round(d.UnlockCost * Mods.Mult("unlock_cost"));
    }
}
