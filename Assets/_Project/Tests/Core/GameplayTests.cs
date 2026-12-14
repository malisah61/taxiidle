using System;
using NUnit.Framework;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    public class GameplayTests
    {
        [Test]
        public void Database_LoadsAndValidates()
        {
            var db = TestUtil.Db();
            Assert.AreEqual(9, db.Vehicles.Count, "9 araç sınıfı");
            Assert.AreEqual(9, db.Upgrades.Count, "9 yükseltme");
            Assert.AreEqual(5, db.DriverClasses.Count);
            Assert.AreEqual(7, db.PassengerTypes.Count);
            Assert.AreEqual(7, db.Levels.Count);
            var ist = db.City("istanbul");
            Assert.IsNotNull(ist);
            Assert.AreEqual(5, ist.Districts.Count);
            Assert.GreaterOrEqual(db.ResearchCategories.Count, 8);
            foreach (var key in Localization.Keys) Assert.IsFalse(string.IsNullOrEmpty(Localization.Get(key)));
        }

        [Test]
        public void NewGame_HasOneTaxiWithDriver()
        {
            var g = TestUtil.NewSession();
            Assert.AreEqual(1, g.State.Vehicles.Count);
            Assert.AreEqual(1, g.State.Drivers.Count);
            Assert.AreEqual(ShiftKind.Full, g.State.Drivers[0].Shift);
            Assert.AreEqual(g.State.Vehicles[0].Id, g.State.Drivers[0].Vehicle);
            Assert.AreEqual(g.Db.Balance.StartCash, g.State.Cash, 1e-6);
            Assert.IsTrue(g.IsUnlocked("kadikoy"));
            Assert.IsFalse(g.IsUnlocked("uskudar"));
            Assert.Greater(g.Traffic.Vehicles.Count, 20, "ortam trafiği yok");
            Assert.Greater(g.Peds.Peds.Count, 100, "yaya yok");
        }

        [Test]
        public void FirstTaxi_CompletesTrips_AndEarns()
        {
            var g = TestUtil.NewSession();
            int trips = 0;
            double fares = 0;
            g.TripCompleted += r => { trips++; fares += r.Fare.Total; };
            TestUtil.Run(g, 300f);
            Assert.Greater(trips, 0, "5 dakikada hiç yolculuk tamamlanmadı");
            Assert.Greater(fares, 0);
            Assert.Greater(g.State.Stat("trips"), 0);
            Assert.Greater(g.State.ResearchPoints, 0, "yolculuk Ar-Ge puanı vermeli");
            Assert.Greater(g.State.Drivers[0].Xp + (g.State.Drivers[0].Level - 1) * 100, 0, "şoför tecrübe kazanmalı");
        }

        [Test]
        public void BuyVehicle_InsufficientFunds_Fails()
        {
            var g = TestUtil.NewSession();
            g.State.Cash = 10;
            var r = g.BuyVehicle("economy");
            Assert.IsFalse(r.Ok);
            Assert.AreEqual("not_enough_cash", r.Error);
            Assert.AreEqual(1, g.State.Vehicles.Count);
        }

        [Test]
        public void BuyVehicle_UntilGarageFull()
        {
            var g = TestUtil.NewSession();
            g.State.Cash = 1e9;
            int cap = g.GarageCapacity;
            for (int i = g.State.Vehicles.Count; i < cap; i++) Assert.IsTrue(g.BuyVehicle("economy").Ok);
            Assert.AreEqual(cap, g.State.Vehicles.Count);
            var full = g.BuyVehicle("economy");
            Assert.IsFalse(full.Ok);
            Assert.IsTrue(full.Error == "garage_full" || full.Error == "fleet_cap");
            Assert.IsTrue(g.UpgradeGarage("kadikoy").Ok);
            Assert.IsTrue(g.BuyVehicle("economy").Ok, "garaj büyüyünce araç alınabilmeli");
        }

        [Test]
        public void VehicleWithoutDriver_DoesNotWork_UntilAssigned()
        {
            var g = TestUtil.NewSession();
            g.State.Cash = 1e7;
            Assert.IsTrue(g.BuyVehicle("economy").Ok);
            var v = g.State.Vehicles[1];
            var unit = g.Fleet.Find(v.Id);
            TestUtil.Run(g, 5f);
            Assert.AreEqual(TaxiState.Idle, unit.State);
            Assert.AreEqual("st_NoDriver", g.Fleet.StatusKey(unit));
            // tam gün şoför işe al ve ata
            int idx = g.State.HirePool.FindIndex(d => d.Shift == ShiftKind.Full);
            if (idx < 0) { g.State.HirePool[0].Shift = ShiftKind.Full; idx = 0; }
            Assert.IsTrue(g.Drivers.Hire(idx).Ok);
            var hired = g.State.Drivers[g.State.Drivers.Count - 1];
            Assert.IsTrue(g.Drivers.Assign(hired.Id, v.Id).Ok);
            TestUtil.Run(g, 10f);
            Assert.AreNotEqual(TaxiState.Idle, unit.State, "şoför atanınca taksi çalışmalı");
        }

        [Test]
        public void NightShift_SendsDayOnlyTaxiHome()
        {
            var g = TestUtil.NewSession();
            var d = g.State.Drivers[0];
            Assert.IsTrue(g.Drivers.SetShift(d.Id, ShiftKind.Day).Ok);
            g.State.DayHours = 17.95;
            TestUtil.Run(g, 60f);
            var u = g.Fleet.Units[0];
            Assert.IsFalse(g.Fleet.HasDriverNow(u));
            TestUtil.Run(g, 120f);
            Assert.IsTrue(u.State == TaxiState.Idle || u.State == TaxiState.ReturningToGarage || u.Busy, "gece şoförsüz taksi garaja dönmeli: " + u.State);
        }

        [Test]
        public void DistrictUnlock_RequiresLevelAndCash()
        {
            var g = TestUtil.NewSession();
            g.State.Cash = 1e9;
            var r = g.UnlockDistrict("uskudar");
            Assert.IsFalse(r.Ok);
            Assert.AreEqual("requires_level", r.Error);
            g.State.CompanyLevel = 2;
            g.State.Cash = 10;
            Assert.AreEqual("not_enough_cash", g.UnlockDistrict("uskudar").Error);
            g.State.Cash = 1e9;
            Assert.IsTrue(g.UnlockDistrict("uskudar").Ok);
            Assert.IsTrue(g.IsUnlocked("uskudar"));
            Assert.AreEqual(1, g.State.GarageLevel("uskudar"));
        }

        [Test]
        public void Fare_ComponentsSum_AndTypesDiffer()
        {
            var g = TestUtil.NewSession();
            var eco = g.Eco;
            var city = g.City.Districts[0];
            TripInput T(string type, string cls) => new TripInput
            {
                Passenger = g.Db.PassengerType(type), Vehicle = g.Db.Vehicle(cls), District = city, Meters = 300, WaitSeconds = 10, Surge = 0.2,
            };
            var reg = eco.ComputeFare(T("regular", "economy"));
            Assert.AreEqual(reg.BaseFare + reg.DistanceFare + reg.ComfortBonus + reg.ReputationBonus + reg.DemandBonus + reg.Tip, reg.Total, 1e-6);
            Assert.Greater(reg.Total, 0);
            Assert.Greater(reg.OperatingCost, 0);
            Assert.That(reg.Satisfaction, Is.InRange(0.0, 1.0));
            var vip = eco.ComputeFare(T("vip", "luxury"));
            Assert.Greater(vip.Total, reg.Total * 2, "VIP + lüks çok daha pahalı olmalı");
            var prem = eco.ComputeFare(T("regular", "premium"));
            Assert.Greater(prem.Total, reg.Total);
            Assert.Greater(eco.VehiclePrice(g.Db.Vehicle("economy"), 5), eco.VehiclePrice(g.Db.Vehicle("economy"), 1));
            var up = g.Db.Upgrade("engine");
            Assert.Greater(eco.UpgradeCost(g.Db.Vehicle("economy"), up, 3), eco.UpgradeCost(g.Db.Vehicle("economy"), up, 2));
        }

        [Test]
        public void Upgrade_IncreasesSpeedFactor_AndCapsAtMax()
        {
            var g = TestUtil.NewSession();
            g.State.Cash = 1e12;
            var v = g.State.Vehicles[0];
            var def = g.Db.Vehicle(v.ClassId);
            double before = g.Eco.SpeedFactor(def, v, null);
            for (int i = 0; i < 10; i++) Assert.IsTrue(g.UpgradeVehicle(v.Id, "engine").Ok);
            Assert.AreEqual("max", g.UpgradeVehicle(v.Id, "engine").Error);
            Assert.Greater(g.Eco.SpeedFactor(def, v, null), before * 1.3);
        }

        [Test]
        public void Research_StartsAndCompletesWithTime()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            Assert.AreEqual("not_enough_rp", g.Progress.StartResearch("veh_1").Error);
            g.State.ResearchPoints = 1000;
            Assert.AreEqual("research_locked", g.Progress.StartResearch("veh_2").Error);
            Assert.IsTrue(g.Progress.StartResearch("veh_1").Ok);
            Assert.AreEqual("research_in_progress", g.Progress.StartResearch("cx_1").Error);
            double speedBefore = g.Mods["speed"];
            time.Advance(3600);
            g.Progress.TickSecond(1f);
            Assert.IsTrue(g.State.ResearchDone.Contains("veh_1"));
            Assert.Greater(g.Mods["speed"], speedBefore);
        }

        [Test]
        public void Missions_ProgressAndClaim()
        {
            var g = TestUtil.NewSession();
            Assert.GreaterOrEqual(g.State.Missions.FindAll(m => m.Kind == "daily").Count, 3);
            var m0 = g.State.Missions[0];
            m0.Progress = m0.Target;
            double cash = g.State.Cash;
            Assert.IsTrue(g.Progress.Claim(m0).Ok);
            Assert.IsTrue(m0.Claimed);
            Assert.Greater(g.State.Cash, cash);
            Assert.IsFalse(g.Progress.Claim(m0).Ok, "iki kez alınmamalı");
        }

        [Test]
        public void Prestige_KeepsPermanentProgress()
        {
            var g = TestUtil.NewSession();
            Assert.IsFalse(g.TryBuildPrestigeState(out _).Ok);
            g.State.CompanyLevel = 5;
            g.State.RunEarnings = 4e8;
            g.State.Achievements.Add("a_first_trip");
            g.State.Tokens = 42;
            g.State.Cash = 5e7;
            Assert.IsTrue(g.TryBuildPrestigeState(out var next).Ok);
            Assert.AreEqual(1, next.PrestigeCount);
            Assert.Greater(next.PrestigePoints, 0);
            Assert.AreEqual(42, next.Tokens, 1e-9);
            Assert.IsTrue(next.Achievements.Contains("a_first_trip"));
            Assert.AreEqual(0, next.Vehicles.Count);
            Assert.Less(next.Cash, 1e6);
            var g2 = new GameSession(g.Db, TestUtil.GridMap(), next, new FakeTime());
            Assert.AreEqual(1, g2.State.Vehicles.Count, "yeni başlangıçta bir taksi verilmeli");
            Assert.AreEqual(1, g2.State.CompanyLevel);
        }
    }
}
