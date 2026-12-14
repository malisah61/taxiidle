using System.Collections.Generic;
using NUnit.Framework;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    public class MapAndTrafficTests
    {
        [Test]
        public void Grid_BuildsLanesAndConnectors()
        {
            var map = TestUtil.GridMap();
            var net = new RoadNetwork(map);
            Assert.AreEqual(map.Roads.Length * 2, net.LaneCount);
            Assert.Greater(net.Segments.Length, net.LaneCount, "bağlantı eğrisi yok");
            // iç kavşak: 4 giriş × 3 çıkış (U dönüşü yok) = 12 bağlantı
            int interior = 2 * 10 + 2;
            Assert.AreEqual(12, net.Junctions[interior].Connectors.Length);
            for (int i = 0; i < net.LaneCount; i++) Assert.Greater(net.Segments[i].Length, 1f, "şerit " + i + " çok kısa");
        }

        [Test]
        public void Route_IsFound_AndAlternatesLaneConnector()
        {
            var net = new RoadNetwork(TestUtil.GridMap());
            var planner = new RoutePlanner(net);
            var route = new List<int>();
            bool ok = planner.Find(0, 2f, net.LaneCount - 3, 5f, route);
            Assert.IsTrue(ok, "rota bulunamadı");
            Assert.AreEqual(0, route[0]);
            for (int i = 0; i < route.Count; i++)
                Assert.AreEqual(i % 2 == 0 ? SegKind.Lane : SegKind.Connector, net.Segments[route[i]].Kind);
            for (int i = 1; i < route.Count; i += 2)
            {
                Assert.AreEqual(route[i - 1], net.Segments[route[i]].FromLane);
                Assert.AreEqual(route[i + 1], net.Segments[route[i]].ToLane);
            }
            Assert.Greater(planner.RouteLength(route, 2f, 5f), 40f);
        }

        [Test]
        public void Route_Invalid_ReturnsFalse()
        {
            var net = new RoadNetwork(TestUtil.GridMap());
            var planner = new RoutePlanner(net);
            var route = new List<int>();
            Assert.IsFalse(planner.Find(0, 1f, -1, 0f, route));
            Assert.IsFalse(planner.Find(0, 1f, 40, 3f, route, lane => false), "tüm şeritler kapalıyken rota olmamalı");
        }

        [Test]
        public void Signals_CycleThroughPhases()
        {
            var net = new RoadNetwork(TestUtil.GridMap());
            Junction sig = null;
            foreach (var j in net.Junctions) if (j.Signal) { sig = j; break; }
            Assert.IsNotNull(sig);
            var seen = new HashSet<int>();
            for (int i = 0; i < 2000; i++) { sig.Tick(0.05f); seen.Add(sig.Phase); }
            Assert.AreEqual(6, seen.Count);
            Assert.AreEqual(SignalState.Red, sig.Phase == 0 ? sig.StateFor(1) : SignalState.Red);
        }

        [Test]
        public void Traffic_MovesWithoutOverlap()
        {
            var net = new RoadNetwork(TestUtil.GridMap());
            var sim = new TrafficSim(net, 5);
            for (int i = 0; i < 60; i++)
                if (sim.RandomFreeSpot(null, 4.5f, out int lane, out float s, true)) sim.Spawn(VehicleKind.Car, lane, s, 0, 0xFFFFFFFF, 4.5f, 11f);
            var start = new Dictionary<SimVehicle, Vec2>();
            foreach (var v in sim.Vehicles) start[v] = v.Pos;
            for (int t = 0; t < 1200; t++) sim.Step(0.05f);
            int moved = 0;
            foreach (var v in sim.Vehicles) if (start.ContainsKey(v) && Vec2.Distance(start[v], v.Pos) > 5f) moved++;
            Assert.Greater(moved, sim.Vehicles.Count / 2, "araçların çoğu hareket etmeli");
            for (int seg = 0; seg < net.Segments.Length; seg++)
            {
                var list = sim.OnSegment(seg);
                for (int i = 1; i < list.Count; i++)
                {
                    float gap = list[i].S - list[i].Length - list[i - 1].S;
                    Assert.GreaterOrEqual(gap, -0.6f, "aynı şeritte araçlar iç içe geçti (parça " + seg + ")");
                }
            }
        }

        [Test]
        public void Vehicle_StopsAtTarget()
        {
            var net = new RoadNetwork(TestUtil.GridMap());
            var sim = new TrafficSim(net, 9);
            var planner = new RoutePlanner(net);
            var v = sim.Spawn(VehicleKind.Taxi, 0, 2f, 0, 0xFFFFFFFF, 4.4f, 11f);
            v.Owner = 1;
            var route = new List<int>();
            Assert.IsTrue(planner.Find(0, 2f, 30, 10f, route));
            sim.SetRoute(v, route, 10f);
            for (int t = 0; t < 4000 && !v.Arrived; t++) sim.Step(0.05f);
            Assert.IsTrue(v.Arrived, "araç hedefe varmadı");
            Assert.AreEqual(30, v.Seg);
            Assert.AreEqual(10f, v.S, 0.8f);
        }

        [Test]
        public void Pedestrians_WalkAndCross()
        {
            var net = new RoadNetwork(TestUtil.GridMap());
            var peds = new PedestrianSim(net, 3);
            for (int i = 0; i < 120; i++) peds.SpawnRandom(null, true);
            int crossed = 0;
            var start = new Dictionary<SimPed, int>();
            foreach (var p in peds.Peds) start[p] = p.Road;
            for (int t = 0; t < 2400; t++)
            {
                peds.Step(0.05f);
                net.TickSignals(0.05f);
                foreach (var p in peds.Peds) if (p.Mode == PedMode.Cross) crossed++;
            }
            int changedRoad = 0;
            foreach (var kv in start) if (kv.Key.Active && kv.Key.Road != kv.Value) changedRoad++;
            Assert.Greater(crossed, 0, "hiç yaya karşıya geçmedi");
            Assert.Greater(changedRoad, 5, "yayalar köşeyi dönmüyor");
            foreach (var p in peds.Peds) Assert.IsFalse(float.IsNaN(p.Pos.X) || float.IsNaN(p.Pos.Y));
        }
    }
}
