using System;
using NUnit.Framework;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    public class SaveAndOfflineTests
    {
        private static long T(FakeTime t) => t.UtcNow.Ticks;

        [Test]
        public void Offline_ZeroElapsed_GivesNothing()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            var r = OfflineCalculator.Compute(g, T(time), T(time));
            Assert.AreEqual(0, r.Trips);
            Assert.AreEqual(0, r.Revenue, 1e-9);
            Assert.IsFalse(r.Worth);
        }

        [Test]
        public void Offline_NegativeElapsed_ClockWentBack()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            long last = T(time);
            var r = OfflineCalculator.Compute(g, last, last - TimeSpan.TicksPerHour);
            Assert.IsTrue(r.ClockWentBack);
            Assert.AreEqual(0, r.Revenue, 1e-9);
            Assert.AreEqual(0, r.Expenses, 1e-9);
        }

        [Test]
        public void Offline_OneHour_Earns()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            long last = T(time);
            var r = OfflineCalculator.Compute(g, last, last + TimeSpan.TicksPerHour);
            Assert.Greater(r.Trips, 0);
            Assert.Greater(r.Revenue, 0);
            Assert.Greater(r.Expenses, 0);
            Assert.AreEqual(3600, r.CountedSeconds, 1e-6);
            Assert.IsFalse(r.Capped);
        }

        [Test]
        public void Offline_IsCapped()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            long last = T(time);
            var r = OfflineCalculator.Compute(g, last, last + TimeSpan.TicksPerHour * 100);
            Assert.IsTrue(r.Capped);
            Assert.AreEqual(OfflineCalculator.MaxOfflineHours(g) * 3600, r.CountedSeconds, 1e-6);
        }

        [Test]
        public void Offline_NoDrivers_OnlyExpenses()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            g.Drivers.Unassign(g.State.Drivers[0].Id);
            long last = T(time);
            var r = OfflineCalculator.Compute(g, last, last + TimeSpan.TicksPerHour);
            Assert.AreEqual(0, r.Trips);
            Assert.AreEqual(0, r.Revenue, 1e-9);
            Assert.Greater(r.Expenses, 0);
        }

        [Test]
        public void Save_RoundTrip()
        {
            var g = TestUtil.NewSession();
            TestUtil.Run(g, 60f);
            g.State.Cash = 123456.5;
            g.State.ResearchDone.Add("veh_1");
            g.State.Vehicles[0].Upgrades["engine"] = 3;
            string text = g.SaveToString();
            var res = SaveSystem.TryDeserialize(text, out var s, out string err);
            Assert.AreEqual(SaveSystem.LoadResult.Ok, res, err);
            Assert.AreEqual(123456.5, s.Cash, 1e-6);
            Assert.AreEqual(g.State.Vehicles.Count, s.Vehicles.Count);
            Assert.AreEqual(3, s.Vehicles[0].UpgradeLevel("engine"));
            Assert.AreEqual(g.State.Drivers[0].Name, s.Drivers[0].Name);
            Assert.AreEqual(g.State.Drivers[0].Vehicle, s.Drivers[0].Vehicle);
            Assert.IsTrue(s.ResearchDone.Contains("veh_1"));
            Assert.AreEqual(g.State.Missions.Count, s.Missions.Count);
            Assert.AreEqual(g.State.PlayClock, s.PlayClock, 1e-6);
        }

        [Test]
        public void Save_Corrupted_IsDetected()
        {
            var g = TestUtil.NewSession();
            string text = g.SaveToString();
            int i = text.IndexOf("\"cash\"", StringComparison.Ordinal) + 8;
            string broken = text.Substring(0, i) + (text[i] == '9' ? '8' : '9') + text.Substring(i + 1);
            Assert.AreEqual(SaveSystem.LoadResult.Corrupt, SaveSystem.TryDeserialize(broken, out _, out _));
            Assert.AreEqual(SaveSystem.LoadResult.Corrupt, SaveSystem.TryDeserialize(text.Substring(0, text.Length / 2), out _, out _), "yarım yazılmış kayıt");
            Assert.AreEqual(SaveSystem.LoadResult.Empty, SaveSystem.TryDeserialize("", out _, out _));
            Assert.AreEqual(SaveSystem.LoadResult.Corrupt, SaveSystem.TryDeserialize("çöp veri\n{}", out _, out _));
        }

        [Test]
        public void Save_TooNewVersion_IsRejected()
        {
            string body = "{\"version\":99}";
            string text = SaveSystem.Magic + " 99 " + SaveSystem.Fnv64(body).ToString("x16") + " " + body.Length + "\n" + body;
            Assert.AreEqual(SaveSystem.LoadResult.TooNew, SaveSystem.TryDeserialize(text, out _, out _));
        }

        [Test]
        public void Save_MigratesV1()
        {
            string body = "{\"version\":1,\"cash\":777,\"vehicles\":[{\"id\":1,\"class\":\"economy\",\"fuel\":0.5}],\"districts\":[\"kadikoy\"]}";
            string text = SaveSystem.Magic + " 1 " + SaveSystem.Fnv64(body).ToString("x16") + " " + body.Length + "\n" + body;
            Assert.AreEqual(SaveSystem.LoadResult.Ok, SaveSystem.TryDeserialize(text, out var s, out string err), err);
            Assert.AreEqual(777, s.Cash, 1e-9);
            Assert.AreEqual(50, s.Vehicles[0].Fuel, 1e-6, "v1 yakıt oranı yüzdeye çevrilmeli");
            Assert.AreEqual(SaveSystem.CurrentVersion, s.Version);
        }

        [Test]
        public void InterruptedTrip_IsPaidOnResume()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            g.State.PendingTripValue = 250;
            double cash = g.State.Cash;
            g.State.LastActiveUtc = T(time);
            g.ResumeAfterLoad();
            Assert.Greater(g.State.Cash, cash + 200);
            Assert.AreEqual(0, g.State.PendingTripValue, 1e-9);
        }

        [Test]
        public void ApplicationRestart_RestoresAndContinues()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            TestUtil.Run(g, 120f);
            string text = g.SaveToString();
            time.Advance(1800);
            Assert.AreEqual(SaveSystem.LoadResult.Ok, SaveSystem.TryDeserialize(text, out var s, out _));
            var g2 = new GameSession(g.Db, TestUtil.GridMap(), s, time);
            var rep = g2.ResumeAfterLoad();
            Assert.AreEqual(1800, rep.CountedSeconds, 1e-3);
            Assert.AreEqual(g.State.Vehicles.Count, g2.State.Vehicles.Count);
            TestUtil.Run(g2, 30f);
            Assert.IsTrue(g2.Fleet.Units[0].State != TaxiState.Idle || g2.Fleet.Units[0].Sim != null || g2.Fleet.Units[0].Parked);
        }
    }
}
