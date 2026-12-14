using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>Şoförler: aday havuzu, işe alma/çıkarma, araç ve vardiya ataması, tecrübe, eğitim, terfi.</summary>
    public sealed class DriverSystem
    {
        private readonly GameSession _g;
        public const int PoolSize = 4;
        public const float PoolRefreshSeconds = 300f;

        public DriverSystem(GameSession g) { _g = g; }

        private GameState S => _g.State;
        private GameDatabase Db => _g.Db;

        public static double XpForLevel(int level) => Math.Round(100 * Math.Pow(level, 1.5));

        public Driver Generate(int classIndex, ShiftKind? shift, ulong seed)
        {
            var r = new Rng(seed);
            var cls = Db.DriverClasses[Mathx.Clamp(classIndex, 0, Db.DriverClasses.Count - 1)];
            bool female = r.Chance(0.38);
            var first = female ? Db.FemaleNames : Db.MaleNames;
            string name = (first.Count > 0 ? first[r.Range(0, first.Count)] : "Sürücü") + " " + (Db.LastNames.Count > 0 ? Db.LastNames[r.Range(0, Db.LastNames.Count)] : "");
            float Stat() => r.Range(cls.StatMin, cls.StatMax);
            var d = new Driver
            {
                Id = S.NextDriverId++,
                Name = name.Trim(),
                Female = female,
                ClassIndex = cls.Index,
                Level = 1 + (cls.Index > 0 ? r.Range(0, 3) : 0),
                Skill = Stat(), Service = Stat(), Efficiency = Stat(), Speed = Stat(), Reliability = Stat(),
                Shift = shift ?? (ShiftKind)PickShift(ref r),
                Look = (uint)r.NextULong(),
                Rating = 4.2f + r.NextFloat() * 0.6f,
            };
            if (cls.Id == "vip") d.Spec = "vip";
            else if (r.Chance(0.45) && Db.Specializations.Count > 1) d.Spec = Db.Specializations[r.Range(1, Db.Specializations.Count)].Id;
            return d;
        }

        private static int PickShift(ref Rng r)
        {
            double x = r.NextDouble();
            return x < 0.48 ? 0 : (x < 0.86 ? 1 : 2);
        }

        /// <summary>Aday havuzunu yeniler; şirket seviyesine uygun sınıflardan karışık adaylar.</summary>
        public void RefreshPool(bool notify)
        {
            S.HirePool.Clear();
            int maxClass = 0;
            for (int i = 0; i < Db.DriverClasses.Count; i++) if (Db.DriverClasses[i].UnlockLevel <= S.CompanyLevel) maxClass = i;
            for (int i = 0; i < PoolSize; i++)
            {
                int cls = Math.Max(0, maxClass - _g.Rng.Range(0, Math.Min(3, maxClass + 1)));
                if (i == 0) cls = 0;
                ShiftKind? shift = i == 1 ? ShiftKind.Night : (ShiftKind?)null;
                var d = Generate(cls, shift, _g.Rng.NextULong());
                S.NextDriverId--;     // havuz kimliği geçici; işe alınınca kalıcı kimlik verilir
                d.Id = -(i + 1);
                S.HirePool.Add(d);
            }
            S.HirePoolRefreshAt = S.PlayClock + PoolRefreshSeconds;
            if (notify) _g.RaiseChanged();
        }

        public double RefreshPoolCost => Math.Max(200, Math.Round(_g.Finance.NetPerMinute * 1.5));

        public CommandResult BuyPoolRefresh()
        {
            if (!_g.TryPay(RefreshPoolCost)) return CommandResult.Fail("not_enough_cash");
            RefreshPool(true);
            return CommandResult.Success;
        }

        public CommandResult Hire(int poolIndex)
        {
            if (poolIndex < 0 || poolIndex >= S.HirePool.Count) return CommandResult.Fail("locked");
            if (S.Drivers.Count >= _g.DriverCap) return CommandResult.Fail("driver_cap");
            var cand = S.HirePool[poolIndex];
            double cost = _g.Eco.HireCost(cand);
            if (!_g.TryPay(cost)) return CommandResult.Fail("not_enough_cash");
            S.HirePool.RemoveAt(poolIndex);
            cand.Id = S.NextDriverId++;
            S.Drivers.Add(cand);
            S.AddStat("drivers_hired", 1);
            // boş bir yuvaya otomatik yerleştir (oyuncu sonra değiştirebilir)
            AutoPlace(cand);
            // havuza yeni aday
            int maxClass = 0;
            for (int i = 0; i < Db.DriverClasses.Count; i++) if (Db.DriverClasses[i].UnlockLevel <= S.CompanyLevel) maxClass = i;
            var nd = Generate(_g.Rng.Range(0, maxClass + 1), null, _g.Rng.NextULong());
            S.NextDriverId--;
            nd.Id = -(S.HirePool.Count + 10);
            S.HirePool.Add(nd);
            _g.Progress.OnHire();
            _g.Notify(NoticeKind.Good, Localization.Format("driver_hired", cand.Name), "driver_hired");
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        public CommandResult Fire(int driverId)
        {
            var d = S.Driver(driverId);
            if (d == null) return CommandResult.Fail("locked");
            Unassign(driverId);
            S.Drivers.Remove(d);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        /// <summary>Şoförün vardiyasına göre aracın gündüz/gece yuvasına atar. Tam gün şoför iki yuvayı birden doldurur.</summary>
        public CommandResult Assign(int driverId, int vehicleId)
        {
            var d = S.Driver(driverId);
            var v = S.Vehicle(vehicleId);
            if (d == null || v == null) return CommandResult.Fail("locked");
            var def = Db.Vehicle(v.ClassId);
            if (def != null && def.Autonomous) return CommandResult.Fail("autonomous_no_driver");
            Unassign(driverId);
            if (d.Shift == ShiftKind.Day || d.Shift == ShiftKind.Full) { ClearSlot(v, true); v.DayDriver = d.Id; }
            if (d.Shift == ShiftKind.Night || d.Shift == ShiftKind.Full) { ClearSlot(v, false); v.NightDriver = d.Id; }
            d.Vehicle = v.Id;
            _g.Fleet.OnAssignmentChanged(v.Id);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        private void ClearSlot(OwnedVehicle v, bool day)
        {
            int cur = day ? v.DayDriver : v.NightDriver;
            if (cur < 0) return;
            var other = S.Driver(cur);
            if (day) v.DayDriver = -1; else v.NightDriver = -1;
            if (other != null && other.Shift == ShiftKind.Full)
            {
                // tam gün şoför yuvasını kaybedince aracın diğer yuvasından da çıkar
                if (v.DayDriver == other.Id) v.DayDriver = -1;
                if (v.NightDriver == other.Id) v.NightDriver = -1;
            }
            if (other != null) other.Vehicle = -1;
        }

        public void Unassign(int driverId)
        {
            var d = S.Driver(driverId);
            if (d == null) return;
            foreach (var v in S.Vehicles)
            {
                bool changed = false;
                if (v.DayDriver == driverId) { v.DayDriver = -1; changed = true; }
                if (v.NightDriver == driverId) { v.NightDriver = -1; changed = true; }
                if (changed) _g.Fleet.OnAssignmentChanged(v.Id);
            }
            d.Vehicle = -1;
        }

        public CommandResult UnassignCmd(int driverId)
        {
            Unassign(driverId);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        /// <summary>Boştaki şoförleri boş yuvalara yerleştirir (yüksek değerli araçlar önce).</summary>
        public CommandResult AutoAssign()
        {
            var free = S.Drivers.FindAll(d => d.Vehicle < 0);
            free.Sort((a, b) => b.Overall.CompareTo(a.Overall));
            foreach (var d in free) AutoPlace(d);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        private void AutoPlace(Driver d)
        {
            var vehicles = new List<OwnedVehicle>(S.Vehicles);
            vehicles.Sort((a, b) => Db.Vehicle(b.ClassId).Price.CompareTo(Db.Vehicle(a.ClassId).Price));
            foreach (var v in vehicles)
            {
                var def = Db.Vehicle(v.ClassId);
                if (def.Autonomous) continue;
                bool dayFree = v.DayDriver < 0, nightFree = v.NightDriver < 0;
                if ((d.Shift == ShiftKind.Day && dayFree) || (d.Shift == ShiftKind.Night && nightFree) || (d.Shift == ShiftKind.Full && dayFree && nightFree))
                {
                    Assign(d.Id, v.Id);
                    return;
                }
            }
        }

        /// <summary>Şu anki vardiyada aracı süren şoför (yoksa null).</summary>
        public Driver OnShift(OwnedVehicle v)
        {
            int id = _g.IsDayShift ? v.DayDriver : v.NightDriver;
            return id >= 0 ? S.Driver(id) : null;
        }

        public void AddXp(Driver d, double xp)
        {
            if (d == null) return;
            xp *= _g.Mods.Mult("driver");
            d.Xp += xp;
            var cls = Db.DriverClasses[Mathx.Clamp(d.ClassIndex, 0, Db.DriverClasses.Count - 1)];
            while (d.Level < cls.MaxLevel && d.Xp >= XpForLevel(d.Level))
            {
                d.Xp -= XpForLevel(d.Level);
                d.Level++;
                float cap = cls.StatMax + 0.08f;
                d.Skill = Math.Min(cap, d.Skill + 0.008f);
                d.Service = Math.Min(cap, d.Service + 0.008f);
                d.Efficiency = Math.Min(cap, d.Efficiency + 0.006f);
                d.Speed = Math.Min(cap, d.Speed + 0.006f);
                d.Reliability = Math.Min(cap, d.Reliability + 0.006f);
            }
            if (d.Level >= cls.MaxLevel) d.Xp = Math.Min(d.Xp, XpForLevel(d.Level));
        }

        public CommandResult Train(int driverId)
        {
            var d = S.Driver(driverId);
            if (d == null) return CommandResult.Fail("locked");
            var cls = Db.DriverClasses[d.ClassIndex];
            if (d.Level >= cls.MaxLevel) return CommandResult.Fail("max");
            if (!_g.TryPay(_g.Eco.TrainCost(d))) return CommandResult.Fail("not_enough_cash");
            AddXp(d, XpForLevel(d.Level) * 0.6 / _g.Mods.Mult("driver"));
            S.AddStat("trainings", 1);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        public bool CanPromote(Driver d)
        {
            if (d.ClassIndex >= Db.DriverClasses.Count - 1) return false;
            var cls = Db.DriverClasses[d.ClassIndex];
            var next = Db.DriverClasses[d.ClassIndex + 1];
            return d.Level >= cls.MaxLevel && next.UnlockLevel <= S.CompanyLevel;
        }

        public CommandResult Promote(int driverId)
        {
            var d = S.Driver(driverId);
            if (d == null) return CommandResult.Fail("locked");
            if (!CanPromote(d)) return CommandResult.Fail("max");
            if (!_g.TryPay(_g.Eco.PromoteCost(d))) return CommandResult.Fail("not_enough_cash");
            d.ClassIndex++;
            var cls = Db.DriverClasses[d.ClassIndex];
            d.Skill = Math.Max(d.Skill, cls.StatMin); d.Service = Math.Max(d.Service, cls.StatMin);
            d.Efficiency = Math.Max(d.Efficiency, cls.StatMin); d.Speed = Math.Max(d.Speed, cls.StatMin);
            d.Reliability = Math.Max(d.Reliability, cls.StatMin);
            if (cls.Id == "vip") d.Spec = "vip";
            S.AddStat("promotions", 1);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        public CommandResult SetShift(int driverId, ShiftKind shift)
        {
            var d = S.Driver(driverId);
            if (d == null) return CommandResult.Fail("locked");
            int veh = d.Vehicle;
            Unassign(driverId);
            d.Shift = shift;
            if (veh >= 0) Assign(driverId, veh);
            _g.RaiseChanged();
            return CommandResult.Success;
        }

        public void TickSecond(float dt)
        {
            if (S.PlayClock >= S.HirePoolRefreshAt) RefreshPool(true);
        }
    }
}
