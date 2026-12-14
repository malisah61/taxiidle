using System;

namespace TaxiEmpire.Core
{
    public struct OfflineReport
    {
        public double RealSeconds;       // gerçek geçen süre (saat geri alınmışsa 0)
        public double CountedSeconds;    // azami süreyle sınırlanmış
        public bool Capped;
        public bool ClockWentBack;
        public int Trips;
        public double Revenue;
        public double Expenses;
        public double Net => Revenue - Expenses;
        public double Reputation;
        public double ResearchPoints;
        public double MaxHours;
        public bool Worth => CountedSeconds >= 60 && (Trips > 0 || Expenses > 0);
    }

    /// <summary>
    /// Çevrimdışı kazanç: araçları kare kare simüle etmez; son yolculuklardan öğrenilen ortalamalarla (çevrim süresi,
    /// net kazanç), vardiya kapsaması, talep sınırı ve verim çarpanıyla deterministik hesaplar.
    /// Saat geri alınırsa (negatif süre) hiçbir şey verilmez; süre azami çevrimdışı süreyle sınırlanır.
    /// </summary>
    public static class OfflineCalculator
    {
        public static double MaxOfflineHours(GameSession g) => g.Db.Balance.MaxOfflineHours + g.Mods["offline_hours"];

        public static OfflineReport Compute(GameSession g, long lastActiveTicks, long nowTicks)
        {
            var rep = new OfflineReport { MaxHours = MaxOfflineHours(g) };
            if (lastActiveTicks <= 0) return rep;
            double seconds = (nowTicks - lastActiveTicks) / (double)TimeSpan.TicksPerSecond;
            if (seconds < 0) { rep.ClockWentBack = true; return rep; }
            rep.RealSeconds = seconds;
            double max = rep.MaxHours * 3600.0;
            rep.CountedSeconds = Math.Min(seconds, max);
            rep.Capped = seconds > max;
            if (rep.CountedSeconds < 1) return rep;
            double hours = rep.CountedSeconds / 3600.0;
            var b = g.Db.Balance;
            double eff = b.OfflineEfficiency * g.Mods.Mult("offline_efficiency");

            // talep sınırı: açık ilçelerin günlük ortalama talebi (yolcu/saat)
            double demandPerHour = 0;
            for (int i = 0; i < g.City.Districts.Count; i++)
            {
                if (!g.IsUnlocked(i)) continue;
                var d = g.City.Districts[i];
                double avgCurve = 0;
                for (int h = 0; h < 24; h++) avgCurve += DemandSystem.TimeCurve(h + 0.5, d);
                avgCurve /= 24.0;
                demandPerHour += b.DemandPerMinute * 60.0 * d.Demand * d.Population * avgCurve * g.Mods.Mult("demand") * (1.0 + 0.08 * g.State.Development(d.Id))
                                 * (0.7 + 0.6 * g.State.Reputation / 100.0);
            }

            double tripsCapacity = 0, netSum = 0;
            int contributing = 0;
            foreach (var v in g.State.Vehicles)
            {
                if (v.Paused) continue;
                var def = g.Db.Vehicle(v.ClassId);
                if (def == null) continue;
                double coverage;
                if (def.Autonomous) coverage = 1.0;
                else
                {
                    var day = v.DayDriver >= 0 ? g.State.Driver(v.DayDriver) : null;
                    var night = v.NightDriver >= 0 ? g.State.Driver(v.NightDriver) : null;
                    coverage = (day != null ? 0.5 : 0) + (night != null ? 0.5 : 0);
                }
                if (coverage <= 0) continue;
                double cycle = v.AvgCycle > 5 ? v.AvgCycle : 75.0;
                double net = v.AvgNet > 0 ? v.AvgNet : EstimateNet(g, def, v);
                double tph = 3600.0 / cycle * coverage;
                tripsCapacity += tph * hours;
                netSum += net * tph * hours;
                contributing++;
            }
            if (contributing == 0 || tripsCapacity <= 0)
            {
                rep.Expenses = RunningCosts(g, hours);
                return rep;
            }
            double demandTrips = demandPerHour * hours * 0.85;
            double served = Math.Min(tripsCapacity, demandTrips);
            double avgNet = netSum / tripsCapacity;
            double trips = served * eff;
            rep.Trips = (int)Math.Floor(trips);
            rep.Revenue = Math.Max(0, trips * avgNet);
            rep.Expenses = RunningCosts(g, hours);
            rep.Reputation = Math.Min(10, trips * b.ReputationPerGoodTrip * 0.25);
            rep.ResearchPoints = trips * b.RpPerTrip * 0.5;
            return rep;
        }

        private static double EstimateNet(GameSession g, VehicleDef def, OwnedVehicle v)
        {
            var input = new TripInput
            {
                Passenger = g.Db.PassengerTypes[0], Vehicle = def, Owned = v, District = g.City.Districts[0], Meters = 260, WaitSeconds = 10,
            };
            var f = g.Eco.ComputeFare(input);
            return Math.Max(1, f.Profit);
        }

        public static double RunningCosts(GameSession g, double hours)
        {
            double salaries = 0;
            foreach (var d in g.State.Drivers) salaries += g.Eco.SalaryPerHour(d);
            double garages = 0;
            foreach (var kv in g.State.GarageLevels) garages += g.Eco.GarageUpkeepPerHour(kv.Value);
            // çevrimdışıyken maaşlar indirimli sayılır (gece vardiyası kapalıysa vb. kayıp olmasın)
            return (salaries * 0.6 + garages) * hours;
        }

        public static void Apply(GameSession g, OfflineReport r)
        {
            if (r.CountedSeconds < 1) return;
            var s = g.State;
            if (r.Revenue > 0) g.Earn(r.Revenue);
            if (r.Expenses > 0) g.Spend(Math.Min(r.Expenses, s.Cash), false);
            s.Reputation = Mathx.Clamp(s.Reputation + r.Reputation, 0, 100);
            s.ResearchPoints += r.ResearchPoints;
            s.AddStat("trips", r.Trips);
            s.AddStat("offline_trips", r.Trips);
            s.AddStat("offline_seconds", r.CountedSeconds);
            // araç aşınması ve şoför tecrübesi
            if (r.Trips > 0 && s.Vehicles.Count > 0)
            {
                double perVehicle = (double)r.Trips / s.Vehicles.Count;
                foreach (var v in s.Vehicles)
                {
                    v.Trips += (int)perVehicle;
                    v.Condition = Math.Max(40, v.Condition - perVehicle * 0.3);   // bakım otomatik yapılmış sayılır
                    v.Fuel = 100;
                }
                foreach (var d in s.Drivers)
                    if (d.Vehicle >= 0) g.Drivers.AddXp(d, perVehicle * g.Db.Balance.XpPerTrip * 0.5);
            }
        }
    }
}
