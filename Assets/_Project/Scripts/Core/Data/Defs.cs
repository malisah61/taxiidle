using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>İki dilli metin (veri dosyalarındaki {"tr": "...", "en": "..."}).</summary>
    [Serializable]
    public sealed class LocText
    {
        public string Tr = "", En = "";
        public string Get(bool turkish) => turkish ? (string.IsNullOrEmpty(Tr) ? En : Tr) : (string.IsNullOrEmpty(En) ? Tr : En);
        public override string ToString() => Get(Localization.Turkish);

        public static LocText From(object o)
        {
            var t = new LocText();
            if (o is string s) { t.Tr = s; t.En = s; }
            else if (o is Dictionary<string, object> d) { t.Tr = J.Str(d, "tr"); t.En = J.Str(d, "en"); }
            return t;
        }
    }

    /// <summary>Tüm ekonomi sabitleri tek yerde (balance.json). Kod içinde sabit ekonomi değeri yok.</summary>
    public sealed class BalanceConfig
    {
        public double StartCash = 500;
        public double BaseFare = 50;
        public double PerKm = 35;
        public double KmPerMeter = 0.01;
        public double ComfortBonusMax = 0.25;
        public double ReputationBonusMax = 0.2;
        public double SurgeMax = 0.6;
        public double FuelPricePerKm = 4.0;
        public double ElectricPricePerKm = 1.2;
        public double MaintenancePerKm = 2.0;
        public double SalaryPerHourBase = 1500;
        public double GarageUpkeepPerHour = 300;
        public double GarageUpgradeBase = 5000;
        public double GarageUpgradeGrowth = 2.2;
        public int GarageBaseCapacity = 4;
        public int GarageCapacityPerLevel = 3;
        public int GarageMaxLevel = 8;
        public double VehiclePriceGrowth = 1.12;
        public double UpgradeCostGrowth = 1.55;
        public double HireCostHours = 2.0;
        public double TrainCostHours = 3.0;
        public double PromoteCostFactor = 2.0;
        public float GameHourSeconds = 60f;
        public double MaxOfflineHours = 4;
        public double OfflineEfficiency = 0.6;
        public double RpPerTrip = 1;
        public double RpPerKm = 0.2;
        public double XpPerTrip = 10;
        public double XpPerKm = 2;
        public double ReputationPerGoodTrip = 0.05;
        public double ReputationPerBadTrip = -0.12;
        public double ReputationPerLostPassenger = -0.04;
        public double FuelPerKm = 2.2;              // % yakıt / km (tüketim katsayısı 1)
        public double WearPerKm = 0.9;              // % aşınma / km (bakım katsayısı 1)
        public double RefuelThreshold = 18;
        public double MaintenanceThreshold = 25;
        public double RefuelCostPerPercent = 6;
        public double ServiceCostPerPercent = 12;
        public float PickupBoardSeconds = 2.6f;
        public float DropoffSeconds = 2.0f;
        public float RefuelSeconds = 6f;
        public float ServiceSeconds = 10f;
        public double DemandPerMinute = 4.5;
        public double MarketingCostMinutes = 4;     // kampanya maliyeti = dakikalık gelir × bu
        public double MarketingBoost = 0.5;
        public float MarketingSeconds = 180f;
        public double PrestigeDivisor = 1e6;
        public double PrestigeExponent = 0.5;
        public int PrestigeMinLevel = 5;
        public float EventMinGap = 240f;
        public float EventMaxGap = 480f;
        public double TipBase = 0.06;

        public static BalanceConfig From(Dictionary<string, object> d)
        {
            var b = new BalanceConfig();
            if (d == null) return b;
            foreach (var f in typeof(BalanceConfig).GetFields())
            {
                if (!d.ContainsKey(CamelKey(f.Name))) continue;
                string key = CamelKey(f.Name);
                if (f.FieldType == typeof(double)) f.SetValue(b, J.Num(d, key));
                else if (f.FieldType == typeof(float)) f.SetValue(b, J.F(d, key));
                else if (f.FieldType == typeof(int)) f.SetValue(b, J.I(d, key));
            }
            return b;
        }

        public static string CamelKey(string name) => char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    public sealed class VehicleDef
    {
        public string Id;
        public LocText Name, Desc;
        public int Index;
        public double Price;
        public float MaxSpeed;
        public float Accel;
        public float Comfort;
        public int Capacity;
        public double FuelUse;
        public double MaintenanceCost;
        public float Reliability;
        public double FareMult;
        public string Rarity;
        public int UnlockLevel;
        public string RequiresResearch;
        public bool Electric;
        public bool Autonomous;
        public string Model;
        public float Length;
        public uint Paint;
    }

    public sealed class UpgradeDef
    {
        public string Id;
        public LocText Name, Desc;
        public int MaxLevel = 10;
        public double CostFactor = 0.25;
        public string Stat;
        public double PerLevel;
        public bool ElectricOnly, FuelOnly, AutonomousOnly;
    }

    public sealed class DriverClassDef
    {
        public string Id;
        public LocText Name;
        public int Index;
        public float StatMin, StatMax;
        public double SalaryMult;
        public int MaxLevel;
        public int UnlockLevel;
    }

    public sealed class SpecializationDef
    {
        public string Id;
        public LocText Name, Desc;
    }

    public sealed class AbilityDef
    {
        public string Id;
        public LocText Name, Desc;
        public int Level;
        public string Stat;
        public double Value;
    }

    public sealed class PassengerTypeDef
    {
        public string Id;
        public LocText Name;
        public int Index;
        public double FareMult;
        public double TipRate;
        public float Patience;
        public double ComfortWeight;
        public List<string> Preferred = new List<string>();
        public List<string> Required = new List<string>();
        public uint Color;
        public double ReputationWeight = 1;
    }

    public sealed class DistrictDef
    {
        public string Id;
        public LocText Name, Desc;
        public int Index;
        public double Population;
        public double Demand;
        public double Traffic;
        public double Business;
        public double Tourism;
        public double Nightlife;
        public double UnlockCost;
        public double RevenueMult;
        public int RequiredLevel;
        public int AmbientCars;
        public int Pedestrians;
    }

    public sealed class CityDef
    {
        public string Id;
        public LocText Name, Desc;
        public bool Available;
        public int RequiredPrestige;
        public string MapFile;
        public double FareMult = 1;
        public string Currency = "₺";
        public List<DistrictDef> Districts = new List<DistrictDef>();
        public List<string> Highlights = new List<string>();
    }

    public sealed class EffectDef
    {
        public string Stat;
        public double Value;
    }

    public sealed class ResearchDef
    {
        public string Id;
        public LocText Name, Desc;
        public string Category;
        public int Tier;
        public double Cost;
        public double CashCost;
        public float Duration;
        public List<string> Requires = new List<string>();
        public List<EffectDef> Effects = new List<EffectDef>();
        public int RequiredLevel;
    }

    public sealed class CompanyLevelDef
    {
        public int Level;
        public LocText Name;
        public double Threshold;
        public int FleetCap;
        public int DriverCap;
        public double RewardTokens;
    }

    public sealed class MissionDef
    {
        public string Id;
        public string Kind;        // daily, weekly, district, milestone
        public LocText Name;
        public string Condition;   // trips, trips_type, trips_district, earn, buy_vehicle, ...
        public string Param;
        public double Target;
        public double TargetPerFleet;
        public double RewardCash;      // dakikalık gelir katı (0 ise sabit RewardCashFlat)
        public double RewardCashFlat;
        public double RewardRp;
        public double RewardTokens;
        public double RewardReputation;
        public int MinLevel;
    }

    public sealed class ContractDef
    {
        public string Id;
        public LocText Name, Desc;
        public string PassengerType;
        public string District;
        public int Trips;
        public float Minutes;
        public double RewardMinutes;   // dakikalık gelir katı
        public string BonusStat;
        public double BonusValue;
        public int MinLevel;
        public string RequiresVehicleClass;
        public string RequiresDriverSpec;
    }

    public sealed class AchievementDef
    {
        public string Id;
        public LocText Name, Desc;
        public string Condition;
        public string Param;
        public double Target;
        public double RewardTokens;
    }

    public sealed class PrestigeBonusDef
    {
        public string Id;
        public LocText Name, Desc;
        public string Stat;
        public double PerLevel;
        public int MaxLevel;
        public double BaseCost;
        public double CostGrowth;
    }

    public sealed class CityEventDef
    {
        public string Id;
        public LocText Name, Desc;
        public string District;     // boş = tüm şehir
        public string PassengerType;    // boş = tüm tipler
        public double DemandMult;
        public float Seconds;
        public int MinLevel;
        public bool Rain;
    }
}
