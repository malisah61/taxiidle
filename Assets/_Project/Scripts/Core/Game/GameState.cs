using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    public enum ShiftKind { Day = 0, Night = 1, Full = 2 }

    /// <summary>Şirketin sahip olduğu araç (kalıcı veri).</summary>
    public sealed class OwnedVehicle
    {
        public int Id;
        public string ClassId;
        public string Name;
        public readonly Dictionary<string, int> Upgrades = new Dictionary<string, int>();
        public double Condition = 100;
        public double Fuel = 100;
        public double Odometer;
        public int Trips;
        public double Earnings;
        public string Focus = "general";
        public int DayDriver = -1, NightDriver = -1;
        public int HomeDistrict;
        public double AvgCycle;       // saniye / yolculuk (hareketli ortalama)
        public double AvgNet;         // net kazanç / yolculuk (hareketli ortalama)
        public bool Paused;           // oyuncu servisten çekti

        public int UpgradeLevel(string id) => Upgrades.TryGetValue(id, out int l) ? l : 0;
    }

    /// <summary>Şoför (kalıcı veri).</summary>
    public sealed class Driver
    {
        public int Id;
        public string Name;
        public bool Female;
        public int ClassIndex;
        public int Level = 1;
        public double Xp;
        public float Skill, Service, Efficiency, Speed, Reliability;
        public string Spec = "none";
        public ShiftKind Shift = ShiftKind.Day;
        public int Vehicle = -1;
        public int Trips;
        public double Earned;
        public float Rating = 4.5f;
        public uint Look;

        public float Overall => (Skill + Service + Efficiency + Speed + Reliability) / 5f;
    }

    public sealed class MissionProgress
    {
        public string Id;
        public string Kind;
        public double Target;
        public double Progress;
        public bool Claimed;
        public double RewardCash;
        public double RewardRp;
        public double RewardTokens;
        public double RewardReputation;
        public bool Done => Progress >= Target;
    }

    public sealed class ContractProgress
    {
        public string Id;
        public int Progress;
        public double EndsAt;       // oyun saati (PlayClock saniye)
        public bool Active;
        public double Reward;
    }

    /// <summary>
    /// Kaydedilen tüm oyun durumu. Şema sürümü SaveSystem.CurrentVersion; yeni alan eklenince göç adımı yazılır.
    /// </summary>
    public sealed class GameState
    {
        public int Version = SaveSystem.CurrentVersion;
        public string CityId = "istanbul";
        public double Cash;
        public double Reputation = 50;
        public double Tokens;
        public double ResearchPoints;
        public double RunEarnings;
        public double LifetimeEarnings;
        public int CompanyLevel = 1;

        public readonly HashSet<string> UnlockedDistricts = new HashSet<string>();
        public readonly Dictionary<string, int> GarageLevels = new Dictionary<string, int>();
        public readonly Dictionary<string, int> DistrictDevelopment = new Dictionary<string, int>();
        public readonly Dictionary<string, int> DistrictTrips = new Dictionary<string, int>();

        public readonly List<OwnedVehicle> Vehicles = new List<OwnedVehicle>();
        public readonly List<Driver> Drivers = new List<Driver>();
        public readonly List<Driver> HirePool = new List<Driver>();
        public double HirePoolRefreshAt;

        public readonly HashSet<string> ResearchDone = new HashSet<string>();
        public string ResearchActive;
        public long ResearchEndsUtc;
        public double ResearchDuration;

        public readonly List<MissionProgress> Missions = new List<MissionProgress>();
        public int DailyKey, WeeklyKey;
        public readonly List<ContractProgress> Contracts = new List<ContractProgress>();
        public readonly Dictionary<string, double> ContractBonuses = new Dictionary<string, double>();
        public double ContractCooldownUntil;

        public int PrestigeCount;
        public double PrestigePoints;
        public double PrestigePointsSpent;
        public readonly Dictionary<string, int> PrestigeLevels = new Dictionary<string, int>();

        public readonly HashSet<string> Achievements = new HashSet<string>();
        public readonly Dictionary<string, double> Stats = new Dictionary<string, double>();

        public double PlayClock;            // oyunda geçen toplam saniye (çevrimdışı hariç)
        public double DayHours = 8.0;        // günün saati (0..24)
        public int GameDay = 1;
        public long LastSaveUtc;
        public long LastActiveUtc;

        public double MarketingEndsAt;
        public string ActiveEvent;
        public double EventEndsAt;
        public double NextEventAt = 150;

        public int NextVehicleId = 1, NextDriverId = 1;
        public ulong RngS0 = 0x1234567UL, RngS1 = 0x89ABCDEFUL;

        // ayarlar
        public string Language = "auto";
        public string Theme = "dark";
        public int Quality = -1;            // -1 otomatik
        public float MusicVolume = 0.5f, SfxVolume = 0.8f, AmbienceVolume = 0.8f, VoiceVolume = 0.9f;
        public bool TutorialDone;
        public int TutorialStep;
        public bool InterruptedTripsSettled = true;
        public double PendingTripValue;      // uygulama yolculuk ortasında kapandıysa ödenecek ücret

        public double Stat(string key) => Stats.TryGetValue(key, out double v) ? v : 0;
        public void AddStat(string key, double v) { Stats[key] = Stat(key) + v; }

        public OwnedVehicle Vehicle(int id) => Vehicles.Find(v => v.Id == id);
        public Driver Driver(int id) => Drivers.Find(d => d.Id == id);
        public int GarageLevel(string district) => GarageLevels.TryGetValue(district, out int l) ? l : 0;
        public int Development(string district) => DistrictDevelopment.TryGetValue(district, out int l) ? l : 0;
        public int PrestigeLevel(string id) => PrestigeLevels.TryGetValue(id, out int l) ? l : 0;
    }
}
