using System;
using NUnit.Framework;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    /// <summary>Gerçek (baker çıktısı) İstanbul haritası: okunur, tutarlıdır ve üzerinde simülasyon çalışır.</summary>
    public class IstanbulMapTests
    {
        [Test]
        public void Map_Loads_WithDistrictsInDataOrder()
        {
            var map = TestUtil.IstanbulMap();
            Assert.AreEqual(TestUtil.Istanbul.Length, map.Districts.Length);
            for (int i = 0; i < map.Districts.Length; i++) Assert.AreEqual(TestUtil.Istanbul[i], map.Districts[i].Key);
            Assert.Greater(map.Spots.Length, 500, "yolcu noktası");
            Assert.AreEqual(2, map.AirportExits.Length, "iki havalimanı çıkışı");
            Assert.GreaterOrEqual(map.FerryRoutes.Count, 3, "vapur hatları");
            for (int d = 0; d < map.Districts.Length; d++)
            {
                bool garage = false;
                foreach (var f in map.Facilities) if (f.District == d && f.Kind == FacilityKind.Garage) garage = true;
                Assert.IsTrue(garage, map.Districts[d].Key + " garajı yok");
            }
            foreach (var r in map.Roads) Assert.Greater(r.Length, 10f);
        }

        [Test]
        public void SpotsAndFacilities_MapToEnabledLanes()
        {
            var map = TestUtil.IstanbulMap();
            var net = new RoadNetwork(map);
            foreach (var sp in map.Spots)
            {
                net.CurbToLane(sp.Road, sp.Side, sp.S, out int lane, out float s);
                Assert.IsTrue(net.Segments[lane].Enabled, "nokta şeridi kapalı");
                Assert.That(s, Is.InRange(0f, net.Segments[lane].Length));
                Assert.AreEqual(0, (int)(map.Roads[sp.Road].Flags & RoadFlags.NoPedestrians), "nokta yaya yasak yolda");
            }
            foreach (var f in map.Facilities)
            {
                net.CurbToLane(f.Road, f.Side, f.S, out int lane, out float s);
                Assert.IsTrue(net.Segments[lane].Enabled);
                Assert.That(s, Is.InRange(0f, net.Segments[lane].Length));
            }
        }

        [Test]
        public void Session_AllDistricts_RunsAndCompletesTrips()
        {
            var time = new FakeTime();
            var g = new GameSession(TestUtil.Db(), TestUtil.IstanbulMap(), null, time);
            foreach (var d in g.City.Districts) g.State.UnlockedDistricts.Add(d.Id);
            g.State.Cash = 1e9;
            g.State.CompanyLevel = 5;
            for (int i = 0; i < 9; i++)
            {
                var r = g.BuyVehicle("economy");
                if (!r.Ok && r.Error == "garage_full")
                {
                    foreach (var dist in g.State.UnlockedDistricts) g.UpgradeGarage(dist);
                    r = g.BuyVehicle("economy");
                }
                Assert.IsTrue(r.Ok, "araç alınamadı: " + r.Error);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    int pick = -1;
                    for (int k = 0; k < g.State.HirePool.Count; k++) if (g.State.HirePool[k].Shift != ShiftKind.Night) { pick = k; break; }
                    if (pick >= 0) { Assert.IsTrue(g.Drivers.Hire(pick).Ok); break; }
                    g.Drivers.BuyPoolRefresh();
                }
            }
            double moving = 0, samples = 0;
            for (int sec = 0; sec < 600; sec++)
            {
                TestUtil.Run(g, 1f);
                time.Advance(1);
                if (sec >= 120 && sec % 10 == 0)
                {
                    foreach (var v in g.Traffic.Vehicles) { samples++; if (v.Speed > 0.5f) moving++; }
                }
            }
            TestContext.WriteLine("araç " + g.State.Vehicles.Count + ", şoför " + g.State.Drivers.Count + ", yolculuk " + g.State.Stat("trips")
                + ", trafik " + g.Traffic.Vehicles.Count + ", yaya " + g.Peds.Peds.Count + ", hareketli oranı " + (moving / Math.Max(1, samples)).ToString("0.00")
                + ", kayıp " + g.State.Stat("lost_passengers"));
            Assert.GreaterOrEqual(g.State.Vehicles.Count, 6);
            Assert.Greater(g.State.Stat("trips"), 20, "10 dakikada en az 20 yolculuk");
            Assert.Greater(moving / Math.Max(1, samples), 0.45, "trafik kilitlenmemeli");
            Assert.Greater(g.Traffic.Vehicles.Count, 60, "kalabalık trafik");
            Assert.Greater(g.Peds.Peds.Count, 200, "kalabalık kaldırımlar");
        }
    }
}
