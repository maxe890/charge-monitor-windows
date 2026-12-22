using System;
using System.Collections.Generic;
using System.Linq;

namespace ChargeMonitorV2
{
    internal sealed class Estimate
    {
        public string Time = "—", Caption = "Waiting for battery data";
        public string RateSource = "Battery reading";
        public double? Watts;
        public bool Charging;
    }

    internal sealed class EstimateEngine
    {
        private sealed class Point
        {
            public DateTime At;
            public double Capacity;
        }
        private readonly List<Point> capacity = new List<Point>();
        private readonly List<double> rates = new List<double>();
        private double? previousFull;
        private string previousSource;

        public void Reset()
        {
            capacity.Clear(); rates.Clear(); previousFull = null; previousSource = null;
        }

        public Estimate Update(Reading r, DateTime now)
        {
            Estimate e = new Estimate();
            if (r == null) return e;
            if (previousSource != r.Source || previousFull != r.Full)
            {
                Reset(); previousSource = r.Source; previousFull = r.Full;
            }
            if (r.Online == false || !r.Capacity.HasValue || !r.Full.HasValue || r.Full <= 0)
                capacity.Clear();
            else
            {
                double current = r.Capacity.Value;
                if (capacity.Count > 0 && current < capacity[capacity.Count - 1].Capacity - r.Full.Value * 0.01)
                    capacity.Clear();
                capacity.Add(new Point { At = now, Capacity = current });
                capacity.RemoveAll(delegate(Point p) { return (now - p.At).TotalMinutes > 10; });
            }

            double? trend = null;
            if (r.Full.HasValue && capacity.Count > 1)
            {
                Point first = capacity[0];
                double hours = (now - first.At).TotalHours;
                double gain = capacity[capacity.Count - 1].Capacity - first.Capacity;
                double threshold = Math.Max(1, r.Full.Value * (r.Source == "Windows power status" ? 0.02 : 0.002));
                if (hours >= 1.0 / 60 && gain >= threshold) trend = gain / hours;
            }
            e.Charging = r.Charging == true || (r.Online == true && trend.HasValue);
            if (!e.Charging) rates.Clear();
            if (e.Charging && r.Rate.HasValue && r.Rate.Value > 0 && !r.Relative)
            {
                rates.Add(r.Rate.Value);
                while (rates.Count > 5) rates.RemoveAt(0);
                double[] sorted = rates.OrderBy(x => x).ToArray();
                e.Watts = sorted[sorted.Length / 2] / 1000;
            }
            else if (e.Charging && trend.HasValue && !r.Relative)
            {
                e.Watts = trend.Value / 1000;
                e.RateSource = "Measured battery gain";
            }

            if (!e.Charging)
            {
                if (r.Percent.HasValue && r.Percent >= 99.5) { e.Time = "Full"; e.Caption = "Battery is at 100%"; }
                else { e.Time = "—"; e.Caption = r.Online == true ? "Charging is paused" : "Connect a charger"; }
                return e;
            }
            if (r.Capacity.HasValue && r.Full.HasValue && r.Capacity >= r.Full)
            { e.Time = "Full"; e.Caption = "Full capacity reached"; return e; }

            double? unitsPerHour = e.Watts.HasValue ? (double?)(e.Watts.Value * 1000) : trend;
            string basis = e.Watts.HasValue && e.RateSource == "Battery reading"
                ? (r.Nominal ? "At recent rate · nominal capacity" : "At recent charge rate") : "From battery gain";
            if (unitsPerHour.HasValue && unitsPerHour > 0 && r.Capacity.HasValue && r.Full.HasValue)
            {
                double minutes = (r.Full.Value - r.Capacity.Value) / unitsPerHour.Value * 60;
                // Prefer a sustained measured trend when an instantaneous reading predicts an extreme duration.
                if (minutes > 1440 && trend.HasValue && trend.Value > 0)
                { minutes = (r.Full.Value - r.Capacity.Value) / trend.Value * 60; basis = "From battery gain"; }
                e.Time = FormatMinutes(minutes); e.Caption = basis; return e;
            }
            if (r.WindowsMinutes.HasValue)
            { e.Time = FormatMinutes(r.WindowsMinutes.Value); e.Caption = "Windows estimate"; return e; }
            e.Time = "Measuring"; e.Caption = "Waiting for a charge rate or battery gain";
            return e;
        }

        internal static string FormatMinutes(double minutes)
        {
            if (Double.IsNaN(minutes) || Double.IsInfinity(minutes) || minutes < 0) return "—";
            if (minutes > 1440) return "Over 24 h";
            int n = (int)Math.Ceiling(minutes);
            if (n < 1) return "<1 min";
            if (n < 60) return n + " min";
            return n / 60 + " h" + (n % 60 == 0 ? "" : " " + (n % 60).ToString("00") + " m");
        }
    }
}
