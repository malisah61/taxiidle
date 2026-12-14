using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Kayıt biçimi: ilk satır "TXSAVE &lt;sürüm&gt; &lt;fnv64&gt; &lt;uzunluk&gt;", ardından JSON. Sağlama toplamı ve uzunluk
    /// bozuk/yarım yazılmış dosyayı yakalar; sürüm farkı adım adım göç ile kapatılır. Dosya işlemleri Runtime'da
    /// (geçici dosya + atomik değiştirme + yedek); bu sınıf saf ve test edilebilir.
    /// </summary>
    public static class SaveSystem
    {
        public const int CurrentVersion = 2;
        public const string Magic = "TXSAVE";

        public enum LoadResult { Ok, Empty, Corrupt, TooNew }

        public static ulong Fnv64(string s)
        {
            ulong h = 14695981039346656037UL;
            foreach (char c in s)
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            return h;
        }

        public static string Serialize(GameState s)
        {
            string body = MiniJson.Serialize(ToJson(s));
            return Magic + " " + CurrentVersion.ToString(CultureInfo.InvariantCulture) + " " + Fnv64(body).ToString("x16") + " " + body.Length.ToString(CultureInfo.InvariantCulture) + "\n" + body;
        }

        public static LoadResult TryDeserialize(string text, out GameState state, out string error)
        {
            state = null;
            error = null;
            if (string.IsNullOrWhiteSpace(text)) { error = "boş"; return LoadResult.Empty; }
            int nl = text.IndexOf('\n');
            if (nl < 0) { error = "başlık yok"; return LoadResult.Corrupt; }
            var head = text.Substring(0, nl).Trim().Split(' ');
            if (head.Length != 4 || head[0] != Magic) { error = "başlık bozuk"; return LoadResult.Corrupt; }
            if (!int.TryParse(head[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int version)) { error = "sürüm okunamadı"; return LoadResult.Corrupt; }
            string body = text.Substring(nl + 1);
            if (!int.TryParse(head[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int len) || len != body.Length) { error = "uzunluk uyuşmuyor (yarım yazılmış)"; return LoadResult.Corrupt; }
            if (!string.Equals(Fnv64(body).ToString("x16"), head[2], StringComparison.OrdinalIgnoreCase)) { error = "sağlama toplamı uyuşmuyor"; return LoadResult.Corrupt; }
            if (version > CurrentVersion) { error = "daha yeni bir oyun sürümünün kaydı"; return LoadResult.TooNew; }
            if (!MiniJson.TryParse(body, out object root) || !(root is Dictionary<string, object> d)) { error = "JSON çözülemedi"; return LoadResult.Corrupt; }
            try
            {
                Migrate(d, version);
                state = FromJson(d);
                return LoadResult.Ok;
            }
            catch (Exception e)
            {
                error = "alanlar okunamadı: " + e.Message;
                return LoadResult.Corrupt;
            }
        }

        /// <summary>Eski şemaları güncel şemaya taşır (her adım bir sürüm).</summary>
        public static void Migrate(Dictionary<string, object> d, int fromVersion)
        {
            int v = fromVersion;
            if (v < 2)
            {
                // v1 → v2: ilçe gelişimi ve sözleşme bonusları eklendi; yakıt alanı yüzdeye çevrildi (0..1 → 0..100)
                if (!d.ContainsKey("districtDevelopment")) d["districtDevelopment"] = new Dictionary<string, object>();
                if (!d.ContainsKey("contractBonuses")) d["contractBonuses"] = new Dictionary<string, object>();
                foreach (var o in J.Arr(d, "vehicles"))
                {
                    var vd = J.Obj(o);
                    if (vd != null && J.Num(vd, "fuel", 100) <= 1.0001) vd["fuel"] = J.Num(vd, "fuel", 1) * 100.0;
                }
                v = 2;
            }
            d["version"] = (double)v;
        }

        // ------------------------------------------------------------------ yazma
        private static Dictionary<string, object> Map(Dictionary<string, int> src)
        {
            var o = new Dictionary<string, object>();
            foreach (var kv in src) o[kv.Key] = (double)kv.Value;
            return o;
        }

        private static Dictionary<string, object> Map(Dictionary<string, double> src)
        {
            var o = new Dictionary<string, object>();
            foreach (var kv in src) o[kv.Key] = kv.Value;
            return o;
        }

        private static List<object> List(IEnumerable<string> src)
        {
            var l = new List<object>();
            foreach (var s in src) l.Add(s);
            return l;
        }

        private static Dictionary<string, object> DriverJson(Driver dr)
        {
            return new Dictionary<string, object>
            {
                ["id"] = (double)dr.Id, ["name"] = dr.Name, ["female"] = dr.Female, ["class"] = (double)dr.ClassIndex, ["level"] = (double)dr.Level,
                ["xp"] = dr.Xp, ["skill"] = (double)dr.Skill, ["service"] = (double)dr.Service, ["efficiency"] = (double)dr.Efficiency,
                ["speed"] = (double)dr.Speed, ["reliability"] = (double)dr.Reliability, ["spec"] = dr.Spec, ["shift"] = (double)(int)dr.Shift,
                ["vehicle"] = (double)dr.Vehicle, ["trips"] = (double)dr.Trips, ["earned"] = dr.Earned, ["rating"] = (double)dr.Rating,
                ["look"] = ((ulong)dr.Look).ToString(CultureInfo.InvariantCulture),
            };
        }

        public static Dictionary<string, object> ToJson(GameState s)
        {
            var vehicles = new List<object>();
            foreach (var v in s.Vehicles)
            {
                vehicles.Add(new Dictionary<string, object>
                {
                    ["id"] = (double)v.Id, ["class"] = v.ClassId, ["name"] = v.Name, ["upgrades"] = Map(v.Upgrades),
                    ["condition"] = v.Condition, ["fuel"] = v.Fuel, ["odometer"] = v.Odometer, ["trips"] = (double)v.Trips,
                    ["earnings"] = v.Earnings, ["focus"] = v.Focus, ["dayDriver"] = (double)v.DayDriver, ["nightDriver"] = (double)v.NightDriver,
                    ["home"] = (double)v.HomeDistrict, ["avgCycle"] = v.AvgCycle, ["avgNet"] = v.AvgNet, ["paused"] = v.Paused,
                });
            }
            var drivers = new List<object>();
            foreach (var dr in s.Drivers) drivers.Add(DriverJson(dr));
            var pool = new List<object>();
            foreach (var dr in s.HirePool) pool.Add(DriverJson(dr));
            var missions = new List<object>();
            foreach (var m in s.Missions)
                missions.Add(new Dictionary<string, object>
                {
                    ["id"] = m.Id, ["kind"] = m.Kind, ["target"] = m.Target, ["progress"] = m.Progress, ["claimed"] = m.Claimed,
                    ["cash"] = m.RewardCash, ["rp"] = m.RewardRp, ["tokens"] = m.RewardTokens, ["rep"] = m.RewardReputation,
                });
            var contracts = new List<object>();
            foreach (var c in s.Contracts)
                contracts.Add(new Dictionary<string, object> { ["id"] = c.Id, ["progress"] = (double)c.Progress, ["endsAt"] = c.EndsAt, ["active"] = c.Active, ["reward"] = c.Reward });

            return new Dictionary<string, object>
            {
                ["version"] = (double)CurrentVersion,
                ["city"] = s.CityId,
                ["cash"] = s.Cash, ["reputation"] = s.Reputation, ["tokens"] = s.Tokens, ["rp"] = s.ResearchPoints,
                ["runEarnings"] = s.RunEarnings, ["lifetimeEarnings"] = s.LifetimeEarnings, ["level"] = (double)s.CompanyLevel,
                ["districts"] = List(s.UnlockedDistricts), ["garages"] = Map(s.GarageLevels), ["districtDevelopment"] = Map(s.DistrictDevelopment),
                ["districtTrips"] = Map(s.DistrictTrips),
                ["vehicles"] = vehicles, ["drivers"] = drivers, ["hirePool"] = pool, ["hirePoolRefreshAt"] = s.HirePoolRefreshAt,
                ["research"] = List(s.ResearchDone), ["researchActive"] = s.ResearchActive ?? "", ["researchEnds"] = s.ResearchEndsUtc.ToString(CultureInfo.InvariantCulture),
                ["researchDuration"] = s.ResearchDuration,
                ["missions"] = missions, ["dailyKey"] = (double)s.DailyKey, ["weeklyKey"] = (double)s.WeeklyKey,
                ["contracts"] = contracts, ["contractBonuses"] = Map(s.ContractBonuses), ["contractCooldown"] = s.ContractCooldownUntil,
                ["prestigeCount"] = (double)s.PrestigeCount, ["prestigePoints"] = s.PrestigePoints, ["prestigeSpent"] = s.PrestigePointsSpent,
                ["prestigeLevels"] = Map(s.PrestigeLevels), ["achievements"] = List(s.Achievements), ["stats"] = Map(s.Stats),
                ["playClock"] = s.PlayClock, ["dayHours"] = s.DayHours, ["gameDay"] = (double)s.GameDay,
                ["lastSave"] = s.LastSaveUtc.ToString(CultureInfo.InvariantCulture), ["lastActive"] = s.LastActiveUtc.ToString(CultureInfo.InvariantCulture),
                ["marketingEnds"] = s.MarketingEndsAt, ["event"] = s.ActiveEvent ?? "", ["eventEnds"] = s.EventEndsAt, ["nextEvent"] = s.NextEventAt,
                ["nextVehicleId"] = (double)s.NextVehicleId, ["nextDriverId"] = (double)s.NextDriverId,
                ["rng0"] = s.RngS0.ToString(CultureInfo.InvariantCulture), ["rng1"] = s.RngS1.ToString(CultureInfo.InvariantCulture),
                ["language"] = s.Language, ["theme"] = s.Theme, ["quality"] = (double)s.Quality,
                ["music"] = (double)s.MusicVolume, ["sfx"] = (double)s.SfxVolume, ["ambience"] = (double)s.AmbienceVolume, ["voice"] = (double)s.VoiceVolume,
                ["tutorialDone"] = s.TutorialDone, ["tutorialStep"] = (double)s.TutorialStep, ["pendingTrip"] = s.PendingTripValue,
            };
        }

        // ------------------------------------------------------------------ okuma
        private static void ReadMap(Dictionary<string, object> d, string key, Dictionary<string, int> dst)
        {
            dst.Clear();
            var o = J.Obj(d, key);
            if (o == null) return;
            foreach (var kv in o) if (kv.Value is double x) dst[kv.Key] = (int)Math.Round(x);
        }

        private static void ReadMap(Dictionary<string, object> d, string key, Dictionary<string, double> dst)
        {
            dst.Clear();
            var o = J.Obj(d, key);
            if (o == null) return;
            foreach (var kv in o) if (kv.Value is double x && !double.IsNaN(x) && !double.IsInfinity(x)) dst[kv.Key] = x;
        }

        private static double Safe(double v, double def = 0) => double.IsNaN(v) || double.IsInfinity(v) ? def : v;

        private static Driver ReadDriver(Dictionary<string, object> dd)
        {
            return new Driver
            {
                Id = J.I(dd, "id"), Name = J.Str(dd, "name", "?"), Female = J.B(dd, "female"), ClassIndex = J.I(dd, "class"), Level = Math.Max(1, J.I(dd, "level", 1)),
                Xp = Safe(J.Num(dd, "xp")), Skill = J.F(dd, "skill", 0.3f), Service = J.F(dd, "service", 0.3f), Efficiency = J.F(dd, "efficiency", 0.3f),
                Speed = J.F(dd, "speed", 0.3f), Reliability = J.F(dd, "reliability", 0.3f), Spec = J.Str(dd, "spec", "none"),
                Shift = (ShiftKind)Mathx.Clamp(J.I(dd, "shift"), 0, 2), Vehicle = J.I(dd, "vehicle", -1), Trips = J.I(dd, "trips"),
                Earned = Safe(J.Num(dd, "earned")), Rating = J.F(dd, "rating", 4.5f), Look = (uint)J.U(dd, "look", 1),
            };
        }

        public static GameState FromJson(Dictionary<string, object> d)
        {
            var s = new GameState
            {
                Version = CurrentVersion,
                CityId = J.Str(d, "city", "istanbul"),
                Cash = Math.Max(0, Safe(J.Num(d, "cash"))),
                Reputation = Mathx.Clamp(Safe(J.Num(d, "reputation", 50), 50), 0, 100),
                Tokens = Math.Max(0, Safe(J.Num(d, "tokens"))),
                ResearchPoints = Math.Max(0, Safe(J.Num(d, "rp"))),
                RunEarnings = Math.Max(0, Safe(J.Num(d, "runEarnings"))),
                LifetimeEarnings = Math.Max(0, Safe(J.Num(d, "lifetimeEarnings"))),
                CompanyLevel = Math.Max(1, J.I(d, "level", 1)),
                HirePoolRefreshAt = Safe(J.Num(d, "hirePoolRefreshAt")),
                ResearchActive = J.Str(d, "researchActive", ""),
                ResearchEndsUtc = J.L(d, "researchEnds"),
                ResearchDuration = Safe(J.Num(d, "researchDuration")),
                DailyKey = J.I(d, "dailyKey"),
                WeeklyKey = J.I(d, "weeklyKey"),
                ContractCooldownUntil = Safe(J.Num(d, "contractCooldown")),
                PrestigeCount = J.I(d, "prestigeCount"),
                PrestigePoints = Math.Max(0, Safe(J.Num(d, "prestigePoints"))),
                PrestigePointsSpent = Math.Max(0, Safe(J.Num(d, "prestigeSpent"))),
                PlayClock = Math.Max(0, Safe(J.Num(d, "playClock"))),
                DayHours = Mathx.Clamp(Safe(J.Num(d, "dayHours", 8), 8), 0, 24),
                GameDay = Math.Max(1, J.I(d, "gameDay", 1)),
                LastSaveUtc = J.L(d, "lastSave"),
                LastActiveUtc = J.L(d, "lastActive"),
                MarketingEndsAt = Safe(J.Num(d, "marketingEnds")),
                ActiveEvent = J.Str(d, "event", ""),
                EventEndsAt = Safe(J.Num(d, "eventEnds")),
                NextEventAt = Safe(J.Num(d, "nextEvent", 150), 150),
                NextVehicleId = Math.Max(1, J.I(d, "nextVehicleId", 1)),
                NextDriverId = Math.Max(1, J.I(d, "nextDriverId", 1)),
                RngS0 = J.U(d, "rng0", 0x1234567UL),
                RngS1 = J.U(d, "rng1", 0x89ABCDEFUL),
                Language = J.Str(d, "language", "auto"),
                Theme = J.Str(d, "theme", "dark"),
                Quality = J.I(d, "quality", -1),
                MusicVolume = J.F(d, "music", 0.5f),
                SfxVolume = J.F(d, "sfx", 0.8f),
                AmbienceVolume = J.F(d, "ambience", 0.8f),
                VoiceVolume = J.F(d, "voice", 0.9f),
                TutorialDone = J.B(d, "tutorialDone"),
                TutorialStep = J.I(d, "tutorialStep"),
                PendingTripValue = Math.Max(0, Safe(J.Num(d, "pendingTrip"))),
            };
            if (string.IsNullOrEmpty(s.ResearchActive)) s.ResearchActive = null;
            if (string.IsNullOrEmpty(s.ActiveEvent)) s.ActiveEvent = null;
            foreach (var x in J.Strs(d, "districts")) s.UnlockedDistricts.Add(x);
            ReadMap(d, "garages", s.GarageLevels);
            ReadMap(d, "districtDevelopment", s.DistrictDevelopment);
            ReadMap(d, "districtTrips", s.DistrictTrips);
            foreach (var o in J.Arr(d, "vehicles"))
            {
                var vd = J.Obj(o);
                if (vd == null) continue;
                var v = new OwnedVehicle
                {
                    Id = J.I(vd, "id"), ClassId = J.Str(vd, "class", "economy"), Name = J.Str(vd, "name", ""),
                    Condition = Mathx.Clamp(Safe(J.Num(vd, "condition", 100), 100), 0, 100), Fuel = Mathx.Clamp(Safe(J.Num(vd, "fuel", 100), 100), 0, 100),
                    Odometer = Safe(J.Num(vd, "odometer")), Trips = J.I(vd, "trips"), Earnings = Safe(J.Num(vd, "earnings")),
                    Focus = J.Str(vd, "focus", "general"), DayDriver = J.I(vd, "dayDriver", -1), NightDriver = J.I(vd, "nightDriver", -1),
                    HomeDistrict = J.I(vd, "home"), AvgCycle = Safe(J.Num(vd, "avgCycle")), AvgNet = Safe(J.Num(vd, "avgNet")), Paused = J.B(vd, "paused"),
                };
                ReadMap(vd, "upgrades", v.Upgrades);
                s.Vehicles.Add(v);
            }
            foreach (var o in J.Arr(d, "drivers")) { var dd = J.Obj(o); if (dd != null) s.Drivers.Add(ReadDriver(dd)); }
            foreach (var o in J.Arr(d, "hirePool")) { var dd = J.Obj(o); if (dd != null) s.HirePool.Add(ReadDriver(dd)); }
            foreach (var x in J.Strs(d, "research")) s.ResearchDone.Add(x);
            foreach (var o in J.Arr(d, "missions"))
            {
                var md = J.Obj(o);
                if (md == null) continue;
                s.Missions.Add(new MissionProgress
                {
                    Id = J.Str(md, "id"), Kind = J.Str(md, "kind", "daily"), Target = Math.Max(1, J.Num(md, "target", 1)), Progress = Safe(J.Num(md, "progress")),
                    Claimed = J.B(md, "claimed"), RewardCash = Safe(J.Num(md, "cash")), RewardRp = Safe(J.Num(md, "rp")), RewardTokens = Safe(J.Num(md, "tokens")),
                    RewardReputation = Safe(J.Num(md, "rep")),
                });
            }
            foreach (var o in J.Arr(d, "contracts"))
            {
                var cd = J.Obj(o);
                if (cd == null) continue;
                s.Contracts.Add(new ContractProgress { Id = J.Str(cd, "id"), Progress = J.I(cd, "progress"), EndsAt = Safe(J.Num(cd, "endsAt")), Active = J.B(cd, "active"), Reward = Safe(J.Num(cd, "reward")) });
            }
            ReadMap(d, "contractBonuses", s.ContractBonuses);
            ReadMap(d, "prestigeLevels", s.PrestigeLevels);
            foreach (var x in J.Strs(d, "achievements")) s.Achievements.Add(x);
            ReadMap(d, "stats", s.Stats);
            // tutarlılık: var olmayan araca bağlı şoför kalmasın
            foreach (var dr in s.Drivers)
                if (dr.Vehicle >= 0 && s.Vehicle(dr.Vehicle) == null) dr.Vehicle = -1;
            foreach (var v in s.Vehicles)
            {
                if (v.DayDriver >= 0 && s.Driver(v.DayDriver) == null) v.DayDriver = -1;
                if (v.NightDriver >= 0 && s.Driver(v.NightDriver) == null) v.NightDriver = -1;
            }
            return s;
        }

        /// <summary>UTF-8 bayt dizisine çevirir (dosyaya yazılacak).</summary>
        public static byte[] ToBytes(string text) => Encoding.UTF8.GetBytes(text);
        public static string FromBytes(byte[] data) => data == null ? null : Encoding.UTF8.GetString(data);
    }
}
