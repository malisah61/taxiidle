using System;
using System.Collections.Generic;
using System.Globalization;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Veri tabanlı oyun tanımları (Resources/TaxiEmpire/Data/*.json). Yeni şehir/araç/araştırma eklemek için
    /// kod değil veri dosyası değişir. Runtime TextAsset'lerden, testler diskteki aynı dosyalardan yükler.
    /// </summary>
    public sealed class GameDatabase
    {
        public static readonly string[] Files = { "balance", "vehicles", "upgrades", "drivers", "passengers", "cities", "research", "progression", "missions" };

        public BalanceConfig Balance = new BalanceConfig();
        public readonly List<VehicleDef> Vehicles = new List<VehicleDef>();
        public readonly List<UpgradeDef> Upgrades = new List<UpgradeDef>();
        public readonly List<DriverClassDef> DriverClasses = new List<DriverClassDef>();
        public readonly List<SpecializationDef> Specializations = new List<SpecializationDef>();
        public readonly List<AbilityDef> Abilities = new List<AbilityDef>();
        public readonly List<PassengerTypeDef> PassengerTypes = new List<PassengerTypeDef>();
        public readonly List<CityDef> Cities = new List<CityDef>();
        public readonly List<ResearchDef> Research = new List<ResearchDef>();
        public readonly Dictionary<string, LocText> ResearchCategories = new Dictionary<string, LocText>();
        public readonly List<string> ResearchCategoryOrder = new List<string>();
        public readonly List<CompanyLevelDef> Levels = new List<CompanyLevelDef>();
        public readonly List<PrestigeBonusDef> PrestigeBonuses = new List<PrestigeBonusDef>();
        public readonly List<AchievementDef> Achievements = new List<AchievementDef>();
        public readonly List<MissionDef> Missions = new List<MissionDef>();
        public readonly List<ContractDef> Contracts = new List<ContractDef>();
        public readonly List<CityEventDef> Events = new List<CityEventDef>();
        public readonly List<string> MaleNames = new List<string>(), FemaleNames = new List<string>(), LastNames = new List<string>();
        public readonly List<TrafficModelDef> TrafficModels = new List<TrafficModelDef>();
        public readonly List<uint> TrafficPaints = new List<uint>();
        public TrafficModelDef Bus = new TrafficModelDef { Model = "bus", Length = 11.5f, MaxSpeed = 9.5f, Weight = 1, Paint = 0x2F7BC4FF };
        public int BusPerDistrict = 2;

        private readonly Dictionary<string, VehicleDef> _vehicles = new Dictionary<string, VehicleDef>();
        private readonly Dictionary<string, PassengerTypeDef> _ptypes = new Dictionary<string, PassengerTypeDef>();
        private readonly Dictionary<string, ResearchDef> _research = new Dictionary<string, ResearchDef>();
        private readonly Dictionary<string, UpgradeDef> _upgrades = new Dictionary<string, UpgradeDef>();

        public sealed class TrafficModelDef
        {
            public string Model;
            public float Length, MaxSpeed, Weight;
            public uint Paint;
        }

        public VehicleDef Vehicle(string id) => id != null && _vehicles.TryGetValue(id, out var v) ? v : null;
        public PassengerTypeDef PassengerType(string id) => id != null && _ptypes.TryGetValue(id, out var v) ? v : null;
        public ResearchDef ResearchItem(string id) => id != null && _research.TryGetValue(id, out var v) ? v : null;
        public UpgradeDef Upgrade(string id) => id != null && _upgrades.TryGetValue(id, out var v) ? v : null;
        public CityDef City(string id) => Cities.Find(c => c.Id == id);
        public int PassengerTypeIndex(string id) { var p = PassengerType(id); return p != null ? p.Index : -1; }

        public CompanyLevelDef LevelDef(int level)
        {
            if (Levels.Count == 0) return null;
            int i = Mathx.Clamp(level - 1, 0, Levels.Count - 1);
            return Levels[i];
        }

        public static uint ParseColor(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return 0xFFFFFFFF;
            hex = hex.TrimStart('#');
            uint v = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return hex.Length <= 6 ? (v << 8) | 0xFF : v;
        }

        /// <summary>Dosya adı → JSON metni sözlüğünden yükler. Eksik dosya hata sayılır.</summary>
        public static GameDatabase Load(Func<string, string> readFile)
        {
            var db = new GameDatabase();
            db.Balance = BalanceConfig.From(J.Obj(MiniJson.Parse(readFile("balance"))));
            db.LoadVehicles(J.Obj(MiniJson.Parse(readFile("vehicles"))));
            db.LoadUpgrades(J.Obj(MiniJson.Parse(readFile("upgrades"))));
            db.LoadDrivers(J.Obj(MiniJson.Parse(readFile("drivers"))));
            db.LoadPassengers(J.Obj(MiniJson.Parse(readFile("passengers"))));
            db.LoadCities(J.Obj(MiniJson.Parse(readFile("cities"))));
            db.LoadResearch(J.Obj(MiniJson.Parse(readFile("research"))));
            db.LoadProgression(J.Obj(MiniJson.Parse(readFile("progression"))));
            db.LoadMissions(J.Obj(MiniJson.Parse(readFile("missions"))));
            db.Validate();
            return db;
        }

        private void LoadVehicles(Dictionary<string, object> root)
        {
            int idx = 0;
            foreach (var o in J.Arr(root, "items"))
            {
                var d = J.Obj(o);
                var v = new VehicleDef
                {
                    Id = J.Str(d, "id"),
                    Name = LocText.From(J.Get(d, "name")),
                    Desc = LocText.From(J.Get(d, "desc")),
                    Index = idx++,
                    Price = J.Num(d, "price"),
                    MaxSpeed = J.F(d, "maxSpeed", 11f),
                    Accel = J.F(d, "accel", 2.3f),
                    Comfort = J.F(d, "comfort", 0.3f),
                    Capacity = J.I(d, "capacity", 4),
                    FuelUse = J.Num(d, "fuelUse", 1),
                    MaintenanceCost = J.Num(d, "maintenanceCost", 1),
                    Reliability = J.F(d, "reliability", 0.85f),
                    FareMult = J.Num(d, "fareMult", 1),
                    Rarity = J.Str(d, "rarity", "common"),
                    UnlockLevel = J.I(d, "unlockLevel", 1),
                    RequiresResearch = J.Str(d, "requiresResearch", null),
                    Electric = J.B(d, "electric"),
                    Autonomous = J.B(d, "autonomous"),
                    Model = J.Str(d, "model", "sedan"),
                    Length = J.F(d, "length", 4.5f),
                    Paint = ParseColor(J.Str(d, "paint", "F6C21C")),
                };
                Vehicles.Add(v);
                _vehicles[v.Id] = v;
            }
            foreach (var o in J.Arr(root, "traffic"))
            {
                var d = J.Obj(o);
                TrafficModels.Add(new TrafficModelDef { Model = J.Str(d, "model"), Length = J.F(d, "length", 4.5f), Weight = J.F(d, "weight", 1f), MaxSpeed = J.F(d, "maxSpeed", 11f) });
            }
            foreach (var s in J.Strs(root, "trafficPaints")) TrafficPaints.Add(ParseColor(s));
            var bus = J.Obj(root, "bus");
            if (bus != null)
            {
                Bus = new TrafficModelDef { Model = J.Str(bus, "model", "bus"), Length = J.F(bus, "length", 11.5f), MaxSpeed = J.F(bus, "maxSpeed", 9.5f), Weight = 1, Paint = ParseColor(J.Str(bus, "paint", "2F7BC4")) };
                BusPerDistrict = J.I(bus, "perDistrict", 2);
            }
        }

        private void LoadUpgrades(Dictionary<string, object> root)
        {
            foreach (var o in J.Arr(root, "items"))
            {
                var d = J.Obj(o);
                var u = new UpgradeDef
                {
                    Id = J.Str(d, "id"),
                    Name = LocText.From(J.Get(d, "name")),
                    Desc = LocText.From(J.Get(d, "desc")),
                    Stat = J.Str(d, "stat"),
                    PerLevel = J.Num(d, "perLevel"),
                    CostFactor = J.Num(d, "costFactor", 0.2),
                    MaxLevel = J.I(d, "maxLevel", 10),
                };
                Upgrades.Add(u);
                _upgrades[u.Id] = u;
            }
        }

        private void LoadDrivers(Dictionary<string, object> root)
        {
            int idx = 0;
            foreach (var o in J.Arr(root, "classes"))
            {
                var d = J.Obj(o);
                DriverClasses.Add(new DriverClassDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Index = idx++,
                    StatMin = J.F(d, "statMin", 0.2f), StatMax = J.F(d, "statMax", 0.4f), SalaryMult = J.Num(d, "salaryMult", 1),
                    MaxLevel = J.I(d, "maxLevel", 10), UnlockLevel = J.I(d, "unlockLevel", 1),
                });
            }
            foreach (var o in J.Arr(root, "specializations"))
            {
                var d = J.Obj(o);
                Specializations.Add(new SpecializationDef { Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")) });
            }
            foreach (var o in J.Arr(root, "abilities"))
            {
                var d = J.Obj(o);
                Abilities.Add(new AbilityDef { Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")), Level = J.I(d, "level"), Stat = J.Str(d, "stat"), Value = J.Num(d, "value") });
            }
            var names = J.Obj(root, "names");
            MaleNames.AddRange(J.Strs(names, "male"));
            FemaleNames.AddRange(J.Strs(names, "female"));
            LastNames.AddRange(J.Strs(names, "last"));
        }

        private void LoadPassengers(Dictionary<string, object> root)
        {
            int idx = 0;
            foreach (var o in J.Arr(root, "items"))
            {
                var d = J.Obj(o);
                var p = new PassengerTypeDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Index = idx++,
                    FareMult = J.Num(d, "fareMult", 1), TipRate = J.Num(d, "tipRate", 0.05), Patience = J.F(d, "patience", 60f),
                    ComfortWeight = J.Num(d, "comfortWeight", 0.5), Color = ParseColor(J.Str(d, "color", "FFFFFF")),
                    ReputationWeight = J.Num(d, "reputationWeight", 1),
                };
                p.Preferred.AddRange(J.Strs(d, "preferred"));
                p.Required.AddRange(J.Strs(d, "required"));
                PassengerTypes.Add(p);
                _ptypes[p.Id] = p;
            }
        }

        private void LoadCities(Dictionary<string, object> root)
        {
            foreach (var o in J.Arr(root, "items"))
            {
                var d = J.Obj(o);
                var c = new CityDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")),
                    Available = J.B(d, "available"), RequiredPrestige = J.I(d, "requiredPrestige"), MapFile = J.Str(d, "mapFile", null),
                    FareMult = J.Num(d, "fareMult", 1), Currency = J.Str(d, "currency", "₺"),
                };
                c.Highlights.AddRange(J.Strs(d, "highlights"));
                int idx = 0;
                foreach (var od in J.Arr(d, "districts"))
                {
                    var dd = J.Obj(od);
                    c.Districts.Add(new DistrictDef
                    {
                        Id = J.Str(dd, "id"), Name = LocText.From(J.Get(dd, "name")), Desc = LocText.From(J.Get(dd, "desc")), Index = idx++,
                        Population = J.Num(dd, "population", 1), Demand = J.Num(dd, "demand", 1), Traffic = J.Num(dd, "traffic", 0.7),
                        Business = J.Num(dd, "business", 0.5), Tourism = J.Num(dd, "tourism", 0.5), Nightlife = J.Num(dd, "nightlife", 0.5),
                        UnlockCost = J.Num(dd, "unlockCost"), RevenueMult = J.Num(dd, "revenueMult", 1), RequiredLevel = J.I(dd, "requiredLevel", 1),
                        AmbientCars = J.I(dd, "ambientCars", 20), Pedestrians = J.I(dd, "pedestrians", 100),
                    });
                }
                Cities.Add(c);
            }
        }

        private void LoadResearch(Dictionary<string, object> root)
        {
            foreach (var o in J.Arr(root, "categories"))
            {
                var d = J.Obj(o);
                string id = J.Str(d, "id");
                ResearchCategories[id] = LocText.From(J.Get(d, "name"));
                ResearchCategoryOrder.Add(id);
            }
            foreach (var o in J.Arr(root, "items"))
            {
                var d = J.Obj(o);
                var r = new ResearchDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")),
                    Category = J.Str(d, "category"), Tier = J.I(d, "tier", 1), Cost = J.Num(d, "cost"), CashCost = J.Num(d, "cashCost"),
                    Duration = J.F(d, "duration", 60f), RequiredLevel = J.I(d, "requiredLevel", 1),
                };
                r.Requires.AddRange(J.Strs(d, "requires"));
                foreach (var e in J.Arr(d, "effects"))
                {
                    var ed = J.Obj(e);
                    r.Effects.Add(new EffectDef { Stat = J.Str(ed, "stat"), Value = J.Num(ed, "value") });
                }
                Research.Add(r);
                _research[r.Id] = r;
            }
        }

        private void LoadProgression(Dictionary<string, object> root)
        {
            foreach (var o in J.Arr(root, "levels"))
            {
                var d = J.Obj(o);
                Levels.Add(new CompanyLevelDef
                {
                    Level = J.I(d, "level"), Name = LocText.From(J.Get(d, "name")), Threshold = J.Num(d, "threshold"),
                    FleetCap = J.I(d, "fleetCap", 5), DriverCap = J.I(d, "driverCap", 8), RewardTokens = J.Num(d, "rewardTokens"),
                });
            }
            Levels.Sort((a, b) => a.Level.CompareTo(b.Level));
            foreach (var o in J.Arr(root, "prestige"))
            {
                var d = J.Obj(o);
                PrestigeBonuses.Add(new PrestigeBonusDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")), Stat = J.Str(d, "stat"),
                    PerLevel = J.Num(d, "perLevel"), MaxLevel = J.I(d, "maxLevel", 10), BaseCost = J.Num(d, "baseCost", 1), CostGrowth = J.Num(d, "costGrowth", 1.4),
                });
            }
            foreach (var o in J.Arr(root, "achievements"))
            {
                var d = J.Obj(o);
                Achievements.Add(new AchievementDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")),
                    Condition = J.Str(d, "condition"), Param = J.Str(d, "param", null), Target = J.Num(d, "target", 1), RewardTokens = J.Num(d, "rewardTokens"),
                });
            }
        }

        private void LoadMissions(Dictionary<string, object> root)
        {
            foreach (var o in J.Arr(root, "missions"))
            {
                var d = J.Obj(o);
                Missions.Add(new MissionDef
                {
                    Id = J.Str(d, "id"), Kind = J.Str(d, "kind", "daily"), Name = LocText.From(J.Get(d, "name")), Condition = J.Str(d, "condition"),
                    Param = J.Str(d, "param", null), Target = J.Num(d, "target"), TargetPerFleet = J.Num(d, "targetPerFleet"),
                    RewardCash = J.Num(d, "rewardCash"), RewardCashFlat = J.Num(d, "rewardCashFlat"), RewardRp = J.Num(d, "rewardRp"),
                    RewardTokens = J.Num(d, "rewardTokens"), RewardReputation = J.Num(d, "rewardReputation"), MinLevel = J.I(d, "minLevel", 1),
                });
            }
            foreach (var o in J.Arr(root, "contracts"))
            {
                var d = J.Obj(o);
                Contracts.Add(new ContractDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")),
                    PassengerType = J.Str(d, "passengerType", null), District = J.Str(d, "district", null), Trips = J.I(d, "trips", 5),
                    Minutes = J.F(d, "minutes", 10), RewardMinutes = J.Num(d, "rewardMinutes", 10), BonusStat = J.Str(d, "bonusStat", null),
                    BonusValue = J.Num(d, "bonusValue"), MinLevel = J.I(d, "minLevel", 1), RequiresVehicleClass = J.Str(d, "requiresVehicleClass", null),
                    RequiresDriverSpec = J.Str(d, "requiresDriverSpec", null),
                });
            }
            foreach (var o in J.Arr(root, "events"))
            {
                var d = J.Obj(o);
                Events.Add(new CityEventDef
                {
                    Id = J.Str(d, "id"), Name = LocText.From(J.Get(d, "name")), Desc = LocText.From(J.Get(d, "desc")),
                    District = J.Str(d, "district", null), PassengerType = J.Str(d, "passengerType", null), DemandMult = J.Num(d, "demandMult", 1.5),
                    Seconds = J.F(d, "seconds", 180), MinLevel = J.I(d, "minLevel", 1), Rain = J.B(d, "rain"),
                });
            }
        }

        /// <summary>Kimlik referanslarını doğrular; hatalı veri oyunu sessizce bozmasın.</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Vehicles.Count == 0) errors.Add("araç yok");
            if (Levels.Count == 0) errors.Add("şirket seviyesi yok");
            foreach (var r in Research)
                foreach (var req in r.Requires)
                    if (ResearchItem(req) == null) errors.Add("araştırma önkoşulu bilinmiyor: " + r.Id + " -> " + req);
            foreach (var v in Vehicles)
                if (!string.IsNullOrEmpty(v.RequiresResearch) && ResearchItem(v.RequiresResearch) == null) errors.Add("araç araştırması bilinmiyor: " + v.Id);
            foreach (var p in PassengerTypes)
                foreach (var c in p.Required)
                    if (Vehicle(c) == null) errors.Add("yolcu tipi zorunlu araç bilinmiyor: " + p.Id + " -> " + c);
            foreach (var c in Contracts)
                if (!string.IsNullOrEmpty(c.PassengerType) && PassengerType(c.PassengerType) == null) errors.Add("sözleşme yolcu tipi bilinmiyor: " + c.Id);
            if (errors.Count > 0) throw new FormatException("Oyun verisi hatalı: " + string.Join("; ", errors));
        }
    }
}
