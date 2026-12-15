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
            // şoförsüz araç varsa önce şoför al (tam gün ya da gündüz)
            bool needDriver = s.Vehicles.Exists(v => !g.Db.Vehicle(v.ClassId).Autonomous && v.DayDriver < 0);
            if (needDriver && s.HirePool.Count > 0)
            {
                int best = -1;
                for (int i = 0; i < s.HirePool.Count; i++)
                    if (s.HirePool[i].Shift != ShiftKind.Night && (best < 0 || g.Eco.HireCost(s.HirePool[i]) < g.Eco.HireCost(s.HirePool[best]))) best = i;
                if (best < 0 && s.Cash > g.Drivers.RefreshPoolCost * 2) g.Drivers.BuyPoolRefresh();
                else if (best >= 0 && s.Cash > g.Eco.HireCost(s.HirePool[best])) g.Drivers.Hire(best);
                return;
            }
            // ilçe aç
            foreach (var d in g.City.Districts)
                if (!g.IsUnlocked(d.Id) && s.CompanyLevel >= d.RequiredLevel && s.Cash > g.Eco.DistrictUnlockCost(d) * 1.1) g.UnlockDistrict(d.Id);
            // araç al
            string best2 = "economy";
            foreach (var v in g.Db.Vehicles) if (g.VehicleClassUnlocked(v) && !v.Autonomous && v.Price <= s.Cash * 0.4) best2 = v.Id;
            var def = g.Db.Vehicle(best2);
            double cheapestHire = double.MaxValue;
            foreach (var c in s.HirePool) if (c.Shift != ShiftKind.Night) cheapestHire = System.Math.Min(cheapestHire, g.Eco.HireCost(c));
            if (cheapestHire == double.MaxValue) cheapestHire = 0;
            if (s.Cash > g.VehiclePrice(def) * 1.1 + (def.Autonomous ? 0 : cheapestHire))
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
            var g = new GameSession(TestUtil.Db(), CityMapBuilder.CreateGrid(20, 7, 46f, 5, TestUtil.Istanbul), null, time);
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
            // trafik ve ışıklar gerçek zamanlı simüle edildiği için yolculuk sayısı sınırlı; ilerleme asıl kazançla ölçülür
            Assert.GreaterOrEqual(g.State.Stat("trips"), 15, "20 dakikada en az 15 yolculuk");
            Assert.GreaterOrEqual(g.State.RunEarnings, 10000, "20 dakikada en az 10 bin kazanç");
            Assert.GreaterOrEqual(g.State.Vehicles.Count, 4, "20 dakikada en az 4 araç");
            Assert.GreaterOrEqual(g.State.CompanyLevel, 2, "20 dakikada şirket seviye 2 olmalı");
        }
    }
}
