using NUnit.Framework;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    public class RngTests
    {
        [Test]
        public void SameSeed_SameSequence()
        {
            var a = new Rng(42);
            var b = new Rng(42);
            for (int i = 0; i < 100; i++) Assert.AreEqual(a.NextULong(), b.NextULong());
        }

        [Test]
        public void Ranges_StayInBounds()
        {
            var r = new Rng(7);
            for (int i = 0; i < 10000; i++)
            {
                double d = r.NextDouble();
                Assert.IsTrue(d >= 0 && d < 1);
                int k = r.Range(3, 9);
                Assert.IsTrue(k >= 3 && k < 9);
            }
        }

        [Test]
        public void Poisson_MeanIsClose()
        {
            var r = new Rng(11);
            double sum = 0;
            const int n = 20000;
            for (int i = 0; i < n; i++) sum += r.Poisson(2.5);
            Assert.AreEqual(2.5, sum / n, 0.08);
        }
    }
}
