using System;

namespace ChargeMonitorV2
{
    internal static class EstimateTests
    {
        private static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("Failed: " + name);
            Console.WriteLine("Passed: " + name);
        }

        private static void Main()
        {
            EstimateEngine engine = new EstimateEngine();
            DateTime now = DateTime.UtcNow;
            Reading r = new Reading { Source = "test", Online = true, Charging = true,
                Capacity = 25000, Full = 50000, Rate = 25000 };
            Estimate e = engine.Update(r, now);
            Check(e.Time == "1 h" && e.Watts == 25, "rate and time calculation");
            engine.Reset();
            r.Rate = null;
            e = engine.Update(r, now);
            Check(e.Time == "Measuring", "missing rate is explained");
            r.Capacity = 26000;
            e = engine.Update(r, now.AddMinutes(2));
            Check(e.Time == "48 min" && e.RateSource == "Measured battery gain", "capacity trend estimate");
            engine.Reset();
            r.Charging = false;
            e = engine.Update(r, now);
            Check(e.Time == "—" && e.Caption == "Charging is paused", "paused charging");
            Check(EstimateEngine.FormatMinutes(27000) == "Over 24 h", "extreme estimate");
        }
    }
}
