using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Şirket seviyesi, başarımlar, günlük/haftalık görevler, ilçe hedefleri, sözleşmeler, şehir olayları,
    /// araştırma ve küresel genişleme (prestij).
    /// </summary>
    public sealed class ProgressSystem
    {
        private readonly GameSession _g;
        public static readonly int[] DistrictGoalTiers = { 25, 100, 300, 800, 2000, 5000, 12000 };

        public ProgressSystem(GameSession g) { _g = g; }

        private GameState S => _g.State;
        private GameDatabase Db => _g.Db;

        // ------------------------------------------------------------------ seviye
        public CompanyLevelDef CurrentLevel => Db.LevelDef(S.CompanyLevel);
        public CompanyLevelDef NextLevel => S.CompanyLevel < Db.Levels.Count ? Db.LevelDef(S.CompanyLevel + 1) : null;

        public double LevelProgress
        {
            get
            {
                var next = NextLevel;
                if (next == null) return 1;
                double a = CurrentLevel.Threshold, b = next.Threshold;
                return Mathx.Clamp((S.RunEarnings - a) / Math.Max(1, b - a), 0, 1);
            }
        }

        private void CheckLevel()
        {
            while (NextLevel != null && S.RunEarnings >= NextLevel.Threshold)
            {
                S.CompanyLevel++;
                var lvl = CurrentLevel;
                S.Tokens += lvl.RewardTokens;
                _g.Drivers.RefreshPool(false);
                _g.Notify(NoticeKind.LevelUp, Localization.Format("level_up", lvl.Name), "level_up");
                _g.RaiseChanged();
            }
        }

        // ------------------------------------------------------------------ görevler
        public static int DayKey(DateTime local) => local.Year * 10000 + local.Month * 100 + local.Day;

        public static int WeekKey(DateTime local)
        {
            var monday = local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7));
            return DayKey(monday);
        }

        private double FleetScale(MissionDef m) => m.Target + m.TargetPerFleet * Math.Max(1, S.Vehicles.Count);

        public void EnsureMissions()
        {
            var now = _g.Time.LocalNow;
            int dk = DayKey(now), wk = WeekKey(now);
            if (S.DailyKey != dk)
            {
                S.Missions.RemoveAll(m => m.Kind == "daily");
                Generate("daily", 3, (ulong)dk);
                S.DailyKey = dk;
            }
            if (S.WeeklyKey != wk)
            {
                S.Missions.RemoveAll(m => m.Kind == "weekly");
                Generate("weekly", 2, (ulong)wk * 7919UL);
                S.WeeklyKey = wk;
            }
        }

        private void Generate(string kind, int count, ulong seed)
        {
            var pool = Db.Missions.FindAll(m => m.Kind == kind && m.MinLevel <= S.CompanyLevel);
            var r = new Rng(seed ^ (ulong)S.PrestigeCount);
            double perMin = Math.Max(150, _g.Finance.NetPerMinute);
            for (int i = 0; i < count && pool.Count > 0; i++)
            {
                int k = r.Range(0, pool.Count);
                var m = pool[k];
                pool.RemoveAt(k);
                double target = m.Condition == "earn" ? Math.Round(Math.Max(5000, perMin * 25) / 100) * 100 : Math.Ceiling(FleetScale(m));
                S.Missions.Add(new MissionProgress
                {
                    Id = m.Id, Kind = kind, Target = Math.Max(1, target),
                    RewardCash = Math.Round(m.RewardCash * Math.Max(perMin, 200) + m.RewardCashFlat),
                    RewardRp = m.RewardRp, RewardTokens = m.RewardTokens, RewardReputation = m.RewardReputation,
                });
            }
        }

        public MissionDef MissionDefFor(MissionProgress p) => Db.Missions.Find(m => m.Id == p.Id);

        private void Progress(string condition, string param, double amount)
        {
            foreach (var p in S.Missions)
            {
                if (p.Claimed || p.Done) continue;
                var def = MissionDefFor(p);
                if (def == null || def.Condition != condition) continue;
                if (!string.IsNullOrEmpty(def.Param) && def.Param != param) continue;
                bool was = p.Done;
                p.Progress = Math.Min(p.Target, p.Progress + amount);
                if (!was && p.Done) _g.Notify(NoticeKind.Good, Localization.Format("mission_complete", string.Format(def.Name.ToString(), NumberFormat.Short(p.Target))), "mission_complete");
            }
        }

        public CommandResult Claim(MissionProgress p)
        {
            if (p == null || !p.Done || p.Claimed) return CommandResult.Fail("locked");
            p.Claimed = true;
            _g.Earn(p.RewardCash);
            S.ResearchPoints += p.RewardRp;
            S.Tokens += p.RewardTokens;
            S.Reputation = Mathx.Clamp(S.Reputation + p.RewardReputation, 0, 100);
            S.AddStat("missions_claimed", 1);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        // ------------------------------------------------------------------ ilçe hedefleri (şehir gelişimi)
        public int DistrictGoalTarget(string districtId)
        {
            int dev = S.Development(districtId);
            return dev < DistrictGoalTiers.Length ? DistrictGoalTiers[dev] : -1;
        }

        public int DistrictTrips(string districtId) => S.DistrictTrips.TryGetValue(districtId, out int t) ? t : 0;

        public double DistrictGoalReward(string districtId)
        {
            int dev = S.Development(districtId);
            return Math.Round(Math.Max(300, _g.Finance.NetPerMinute) * (6 + dev * 4));
        }

        public CommandResult ClaimDistrictGoal(string districtId)
        {
            int target = DistrictGoalTarget(districtId);
            if (target < 0 || DistrictTrips(districtId) < target) return CommandResult.Fail("locked");
            double reward = DistrictGoalReward(districtId);
            S.DistrictDevelopment[districtId] = S.Development(districtId) + 1;
            _g.Earn(reward);
            S.Tokens += 1;
            S.AddStat("district_goals", 1);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        // ------------------------------------------------------------------ olay bildirimleri
        public void OnTrip(string type, int district, bool night, bool happy, double fare)
        {
            Progress("trips", null, 1);
            Progress("trips_type", type, 1);
            if (district >= 0 && district < _g.City.Districts.Count) Progress("trips_district", _g.City.Districts[district].Id, 1);
            if (night) Progress("night_trips", null, 1);
            if (happy) Progress("happy_trips", null, 1);
            Progress("earn", null, fare);
            // sözleşme
            foreach (var c in S.Contracts)
            {
                if (!c.Active) continue;
                var def = Db.Contracts.Find(x => x.Id == c.Id);
                if (def == null) continue;
                if (!string.IsNullOrEmpty(def.PassengerType) && def.PassengerType != type) continue;
                if (!string.IsNullOrEmpty(def.District) && (district < 0 || _g.City.Districts[district].Id != def.District)) continue;
                c.Progress++;
                if (c.Progress >= def.Trips) CompleteContract(c, def);
            }
            CheckLevel();
        }

        public void OnUpgrade() => Progress("upgrades", null, 1);
        public void OnHire() => Progress("hire", null, 1);
        public void OnVehicleBought(OwnedVehicle v) => Progress("buy_vehicle", v.ClassId, 1);

        public void OnDistrictUnlocked(DistrictDef d)
        {
            S.AddStat("districts_unlocked", 1);
            Progress("unlock_district", d.Id, 1);
        }

        // ------------------------------------------------------------------ sözleşmeler
        public string ActiveContractType
        {
            get
            {
                foreach (var c in S.Contracts)
                    if (c.Active)
                    {
                        var def = Db.Contracts.Find(x => x.Id == c.Id);
                        return def?.PassengerType;
                    }
                return null;
            }
        }

        public ContractProgress ActiveContract => S.Contracts.Find(c => c.Active);

        public bool ContractAvailable(ContractDef def, out string reason)
        {
            reason = null;
            if (S.CompanyLevel < def.MinLevel) { reason = "requires_level"; return false; }
            if (ActiveContract != null) { reason = "locked"; return false; }
            if (S.ContractCooldownUntil > S.PlayClock) { reason = "locked"; return false; }
            if (!string.IsNullOrEmpty(def.RequiresVehicleClass))
            {
                var need = Db.Vehicle(def.RequiresVehicleClass);
                bool has = S.Vehicles.Exists(v => Db.Vehicle(v.ClassId).Price >= need.Price && Db.Vehicle(v.ClassId).FareMult >= need.FareMult);
                if (!has) { reason = "requires"; return false; }
            }
            if (!string.IsNullOrEmpty(def.RequiresDriverSpec) && !S.Drivers.Exists(d => d.Spec == def.RequiresDriverSpec && d.Vehicle >= 0))
            {
                reason = "requires";
                return false;
            }
            return true;
        }

        public double ContractReward(ContractDef def) => Math.Round(Math.Max(400, _g.Finance.NetPerMinute) * def.RewardMinutes * _g.Mods.Mult("contract_reward"));

        public CommandResult AcceptContract(string id)
        {
            var def = Db.Contracts.Find(c => c.Id == id);
            if (def == null) return CommandResult.Fail("locked");
            if (!ContractAvailable(def, out string reason)) return CommandResult.Fail(reason);
            S.Contracts.RemoveAll(c => c.Id == id);
            S.Contracts.Add(new ContractProgress { Id = id, Active = true, Progress = 0, EndsAt = S.PlayClock + def.Minutes * 60.0, Reward = ContractReward(def) });
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        private void CompleteContract(ContractProgress c, ContractDef def)
        {
            c.Active = false;
            _g.Earn(c.Reward);
            if (!string.IsNullOrEmpty(def.BonusStat))
            {
                S.ContractBonuses[def.BonusStat] = (S.ContractBonuses.TryGetValue(def.BonusStat, out double v) ? v : 0) + def.BonusValue;
                _g.RebuildModifiers();
            }
            S.AddStat("contracts_done", 1);
            S.ContractCooldownUntil = S.PlayClock + 30;
            _g.Notify(NoticeKind.Money, Localization.Get("contract_done") + " " + def.Name, "contract_done");
            _g.RaiseChanged();
        }

        private void TickContracts()
        {
            foreach (var c in S.Contracts)
            {
                if (!c.Active || c.EndsAt > S.PlayClock) continue;
                c.Active = false;
                S.ContractCooldownUntil = S.PlayClock + 60;
                S.AddStat("contracts_failed", 1);
                _g.Notify(NoticeKind.Warning, Localization.Get("contract_failed"));
                _g.RaiseChanged();
            }
        }

        // ------------------------------------------------------------------ şehir olayları
        public CityEventDef ActiveEvent => !string.IsNullOrEmpty(S.ActiveEvent) && S.EventEndsAt > S.PlayClock ? Db.Events.Find(e => e.Id == S.ActiveEvent) : null;

        private void TickEvents()
        {
            if (!string.IsNullOrEmpty(S.ActiveEvent) && S.EventEndsAt <= S.PlayClock) S.ActiveEvent = null;
            if (S.ActiveEvent != null || S.PlayClock < S.NextEventAt) return;
            var b = Db.Balance;
            var candidates = Db.Events.FindAll(e => e.MinLevel <= S.CompanyLevel && (string.IsNullOrEmpty(e.District) || _g.IsUnlocked(e.District)));
            S.NextEventAt = S.PlayClock + _g.Rng.Range(b.EventMinGap, b.EventMaxGap);
            if (candidates.Count == 0) return;
            var ev = candidates[_g.Rng.Range(0, candidates.Count)];
            S.ActiveEvent = ev.Id;
            S.EventEndsAt = S.PlayClock + ev.Seconds;
            _g.Notify(NoticeKind.Event, Localization.Format("event_started", ev.Name), "event_started");
            _g.RaiseChanged();
        }

        // ------------------------------------------------------------------ araştırma
        public bool ResearchUnlocked(ResearchDef r)
        {
            if (S.CompanyLevel < r.RequiredLevel) return false;
            foreach (var req in r.Requires) if (!S.ResearchDone.Contains(req)) return false;
            return true;
        }

        public double ResearchSecondsLeft
        {
            get
            {
                if (string.IsNullOrEmpty(S.ResearchActive)) return 0;
                return Math.Max(0, (S.ResearchEndsUtc - _g.Time.UtcNow.Ticks) / (double)TimeSpan.TicksPerSecond);
            }
        }

        public double ResearchProgress => string.IsNullOrEmpty(S.ResearchActive) || S.ResearchDuration <= 0 ? 0 : Mathx.Clamp(1.0 - ResearchSecondsLeft / S.ResearchDuration, 0, 1);

        public CommandResult StartResearch(string id)
        {
            var r = Db.ResearchItem(id);
            if (r == null) return CommandResult.Fail("locked");
            if (S.ResearchDone.Contains(id)) return CommandResult.Fail("research_done");
            if (!string.IsNullOrEmpty(S.ResearchActive)) return CommandResult.Fail("research_in_progress");
            if (!ResearchUnlocked(r)) return CommandResult.Fail("research_locked");
            if (S.ResearchPoints < r.Cost) return CommandResult.Fail("not_enough_rp");
            if (r.CashCost > 0 && !_g.TryPay(r.CashCost)) return CommandResult.Fail("not_enough_cash");
            S.ResearchPoints -= r.Cost;
            double dur = r.Duration / _g.Mods.Mult("research_speed");
            S.ResearchActive = id;
            S.ResearchDuration = dur;
            S.ResearchEndsUtc = _g.Time.UtcNow.Ticks + (long)(dur * TimeSpan.TicksPerSecond);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        public double SpeedUpCost => Math.Max(1, Math.Ceiling(ResearchSecondsLeft / 120.0));

        public CommandResult SpeedUpResearch()
        {
            if (string.IsNullOrEmpty(S.ResearchActive)) return CommandResult.Fail("locked");
            double cost = SpeedUpCost;
            if (S.Tokens < cost) return CommandResult.Fail("tokens");
            S.Tokens -= cost;
            S.ResearchEndsUtc = _g.Time.UtcNow.Ticks;
            TickResearch();
            return CommandResult.Success;
        }

        private void TickResearch()
        {
            if (string.IsNullOrEmpty(S.ResearchActive)) return;
            if (_g.Time.UtcNow.Ticks < S.ResearchEndsUtc) return;
            var r = Db.ResearchItem(S.ResearchActive);
            S.ResearchDone.Add(S.ResearchActive);
            S.ResearchActive = null;
            S.AddStat("research", 1);
            Progress("research", null, 1);
            _g.RebuildModifiers();
            if (r != null) _g.Notify(NoticeKind.Good, Localization.Format("research_complete", r.Name), "research_complete");
            _g.RaiseChanged();
        }

        // ------------------------------------------------------------------ başarımlar
        private double AchievementValue(AchievementDef a)
        {
            switch (a.Condition)
            {
                case "trips": return S.Stat("trips");
                case "trips_type": return S.Stat("trips_" + a.Param);
                case "fleet": return S.Vehicles.Count;
                case "earned": return S.LifetimeEarnings;
                case "districts": return S.UnlockedDistricts.Count;
                case "electric": return S.Vehicles.FindAll(v => Db.Vehicle(v.ClassId).Electric).Count;
                case "night_trips": return S.Stat("night_trips");
                case "research": return S.Stat("research");
                case "prestige": return S.PrestigeCount;
                default: return 0;
            }
        }

        public double AchievementProgress(AchievementDef a) => Mathx.Clamp(AchievementValue(a) / Math.Max(1, a.Target), 0, 1);

        private void CheckAchievements()
        {
            foreach (var a in Db.Achievements)
            {
                if (S.Achievements.Contains(a.Id)) continue;
                if (AchievementValue(a) < a.Target) continue;
                S.Achievements.Add(a.Id);
                S.Tokens += a.RewardTokens;
                _g.Notify(NoticeKind.Achievement, Localization.Format("achievement_unlocked", a.Name), "achievement");
            }
        }

        // ------------------------------------------------------------------ küresel genişleme (prestij)
        public bool PrestigeAvailable => S.CompanyLevel >= Db.Balance.PrestigeMinLevel;

        public double PrestigePointsOnReset
        {
            get
            {
                var b = Db.Balance;
                return Math.Floor(Math.Pow(S.RunEarnings / b.PrestigeDivisor, b.PrestigeExponent) * _g.Mods.Mult("prestige_points"));
            }
        }

        public double PrestigeBonusCost(PrestigeBonusDef d) => Math.Ceiling(d.BaseCost * Math.Pow(d.CostGrowth, S.PrestigeLevel(d.Id)));

        public double PrestigePointsAvailable => S.PrestigePoints - S.PrestigePointsSpent;

        public CommandResult BuyPrestigeBonus(string id)
        {
            var d = Db.PrestigeBonuses.Find(x => x.Id == id);
            if (d == null) return CommandResult.Fail("locked");
            if (S.PrestigeLevel(id) >= d.MaxLevel) return CommandResult.Fail("max");
            double cost = PrestigeBonusCost(d);
            if (PrestigePointsAvailable < cost) return CommandResult.Fail("prestige_points");
            S.PrestigePointsSpent += cost;
            S.PrestigeLevels[id] = S.PrestigeLevel(id) + 1;
            _g.RebuildModifiers();
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        /// <summary>
        /// Geçici ilerlemeyi sıfırlar ve kalıcı puan verir. Başarımlar, jetonlar, istatistikler, ayarlar ve genişleme
        /// bonusları korunur. Oturum yeniden kurulmalıdır (Runtime yeni GameSession açar).
        /// </summary>
        public GameState BuildPrestigeState()
        {
            double pts = PrestigePointsOnReset;
            var n = new GameState
            {
                CityId = S.CityId,
                Tokens = S.Tokens,
                LifetimeEarnings = S.LifetimeEarnings,
                PrestigeCount = S.PrestigeCount + 1,
                PrestigePoints = S.PrestigePoints + pts,
                PrestigePointsSpent = S.PrestigePointsSpent,
                Language = S.Language, Theme = S.Theme, Quality = S.Quality,
                MusicVolume = S.MusicVolume, SfxVolume = S.SfxVolume, AmbienceVolume = S.AmbienceVolume, VoiceVolume = S.VoiceVolume,
                TutorialDone = true,
                DailyKey = S.DailyKey, WeeklyKey = S.WeeklyKey,
                RngS0 = _g.Rng.S0, RngS1 = _g.Rng.S1,
                DayHours = 8.0,
            };
            foreach (var kv in S.PrestigeLevels) n.PrestigeLevels[kv.Key] = kv.Value;
            foreach (var a in S.Achievements) n.Achievements.Add(a);
            foreach (var kv in S.Stats) n.Stats[kv.Key] = kv.Value;
            foreach (var m in S.Missions) n.Missions.Add(m);
            n.Stats["prestige_last_points"] = pts;
            int startCashLvl = S.PrestigeLevel("p_tech");
            n.Cash = Db.Balance.StartCash * Math.Pow(10, startCashLvl);
            return n;
        }

        // ------------------------------------------------------------------ periyodik
        public void TickSecond(float dt)
        {
            EnsureMissions();
            TickResearch();
            TickContracts();
            TickEvents();
            CheckLevel();
            CheckAchievements();
        }
    }
}
