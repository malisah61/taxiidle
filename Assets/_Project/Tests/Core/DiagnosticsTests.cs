using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    /// <summary>
    /// Tanı amaçlı: tek taksinin 10 dakikada durumlarda geçirdiği süreleri, çağrı/kayıp sayılarını ve
    /// yolculuk sürelerini yazar. Dengeleme için CI günlüğünde okunur (sadece makul sınırları doğrular).
    /// </summary>
    public class DiagnosticsTests
    {
        [Test]
        public void SingleTaxi_Timeline()
        {
            var g = TestUtil.NewSession();
            var u = g.Fleet.Units[0];
            var time = new Dictionary<TaxiState, float>();
            int spawned = 0, lost = 0, trips = 0;
            g.Demand.Spawned += r => spawned++;
            g.Demand.Lost += r => lost++;
            g.TripCompleted += r => trips++;
            float waitAtZeroSpeed = 0f;
            var sb = new StringBuilder();
            TaxiState last = u.State;
            float stateStart = 0f;
            for (int i = 0; i < 12000; i++)
            {
                g.Tick(GameSession.Step);
                float t = i * GameSession.Step;
                time[u.State] = (time.TryGetValue(u.State, out float x) ? x : 0f) + GameSession.Step;
                if (u.Sim != null && u.Sim.Speed < 0.3f && u.State != TaxiState.PickingUpPassenger && u.State != TaxiState.DroppingOffPassenger) waitAtZeroSpeed += GameSession.Step;
                if (u.State != last)
                {
                    if (sb.Length < 6000) sb.Append(t.ToString("0.0")).Append("s ").Append(last).Append(" (").Append((t - stateStart).ToString("0.0")).Append("s) -> ").Append(u.State).Append('\n');
                    last = u.State;
                    stateStart = t;
                }
            }
            TestContext.WriteLine("Çağrı " + spawned + ", kayıp " + lost + ", yolculuk " + trips + ", durmuş bekleme " + waitAtZeroSpeed.ToString("0") + " sn");
            foreach (var kv in time) TestContext.WriteLine("  " + kv.Key + ": " + kv.Value.ToString("0") + " sn");
            TestContext.WriteLine("Trafik: " + g.Traffic.Vehicles.Count + " araç, yaya " + g.Peds.Peds.Count);
            TestContext.WriteLine(sb.ToString());
            Assert.Greater(trips, 0);
        }
    }
}
