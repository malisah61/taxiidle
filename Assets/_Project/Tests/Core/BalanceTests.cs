using NUnit.Framework;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    /// <summary>
    /// Denge simülasyonu: basit bir "oyuncu botu" ilk 20 dakikayı oynar (araç alır, şoför tutar, yükseltir, ilçe açar).
    /// Amaç ilk ilerlemenin ne çok yavaş ne çok hızlı olduğunu yakalamak. Çıktı test günlüğüne yazılır.
    /// </summary>
    public class BalanceTests
    {
        private static void Bot(GameSession g)
        {
            var s = g.State;
            // boş yuva varsa şoför al
            bool needDriver = s.Vehicles.Exists(v => !g.Db.Vehicle(v.ClassId).Autonomous && (v.DayDriver < 0 || v.NightDriver < 0));
            if (needDriver && s.HirePool.Count > 0)
            {
                int best = 0;
                for (int i = 0; i < s.HirePool.Count; i++) if (g.Eco.HireCost(s.HirePool[i]) < g.Eco.HireCost(s.HirePool[best])) best = i;
                if (s.Cash > g.Eco.HireCost(s.HirePool[best]) * 1.5) g.Drivers.Hire(best);
            }
            // ilçe aç
            foreach (var d in g.City.Districts)
                if (!g.IsUnlocked(d.Id) && s.CompanyLevel >= d.RequiredLevel && s.Cash > g.Eco.DistrictUnlockCost(d) * 1.1) g.UnlockDistrict(d.Id);
            // araç al
            string best2 = "economy";
            foreach (var v in g.Db.Vehicles) if (g.VehicleClassUnlocked(v) && !v.Autonomous && v.Price <= s.Cash * 0.4) best2 = v.Id;
            var def = g.Db.Vehicle(best2);
            if (s.Cash > g.VehiclePrice(def) * 1.2)
            {
                var r = g.BuyVehicle(best2);
                if (!r.Ok && r.Error == "garage_full")
                    foreach (var dist in s.UnlockedDistricts) { if (g.UpgradeGarage(dist).Ok) break; }
            }
            // yükselt
            foreach (var v in s.Vehicles)
            {
                var up = g.Db.Upgrade("engine");
                if (s.Cash > g.UpgradeCost(v, up) * 4) g.UpgradeVehicle(v.Id, "engine");
            }
            // görevleri al
            foreach (var m in s.Missions) if (m.Done && !m.Claimed) g.Progress.Claim(m);
            // araştırma
            if (string.IsNullOrEmpty(s.ResearchActive))
                foreach (var r in g.Db.Research)
                    if (!s.ResearchDone.Contains(r.Id) && g.Progress.ResearchUnlocked(r) && s.ResearchPoints >= r.Cost) { g.Progress.StartResearch(r.Id); break; }
        }

        [Test]
        public void FirstTwentyMinutes_Progress()
        {
            var time = new FakeTime();
            var g = TestUtil.NewSession(time);
            double minCash = double.MaxValue;
            for (int sec = 0; sec < 1200; sec++)
            {
                TestUtil.Run(g, 1f);
                time.Advance(1);
                if (sec % 5 == 0) Bot(g);
                if (g.State.Cash < minCash) minCash = g.State.Cash;
                if (sec == 299 || sec == 599 || sec == 1199)
                    TestContext.WriteLine("dk " + (sec + 1) / 60 + ": kasa " + NumberFormat.Short(g.State.Cash) + ", kazanç " + NumberFormat.Short(g.State.RunEarnings)
                        + ", araç " + g.State.Vehicles.Count + ", şoför " + g.State.Drivers.Count + ", yolculuk " + g.State.Stat("trips")
                        + ", seviye " + g.State.CompanyLevel + ", ilçe " + g.State.UnlockedDistricts.Count + ", net/sa " + NumberFormat.Short(g.Finance.NetPerHour)
                        + ", kayıp yolcu " + g.State.Stat("lost_passengers") + ", itibar " + g.State.Reputation.ToString("0.0"));
            }
            Assert.GreaterOrEqual(minCash, 0, "kasa eksiye düşmemeli");
            Assert.Greater(g.State.Stat("trips"), 40, "20 dakikada en az 40 yolculuk");
            Assert.GreaterOrEqual(g.State.Vehicles.Count, 3, "20 dakikada en az 3 araç");
            Assert.GreaterOrEqual(g.State.CompanyLevel, 2, "20 dakikada şirket seviye 2 olmalı");
        }
    }
}
