using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ChargeMonitorV2
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MonitorForm());
        }
    }

    internal sealed class MonitorForm : Form
    {
        private sealed class PlotPoint { public DateTime At; public double? Watts; }
        private readonly List<PlotPoint> history = new List<PlotPoint>();
        private readonly EstimateEngine engine = new EstimateEngine();
        private readonly BackgroundWorker worker = new BackgroundWorker();
        private readonly Timer timer = new Timer();
        private readonly Button copy = new Button(), reset = new Button();
        private Reading reading;
        private Estimate estimate = new Estimate();
        private DateTime updated;
        private double peak;
        private string error = "";
        private float scale = 1, ox, oy;

        private static readonly Color Ink = Color.FromArgb(14, 8, 24);
        private static readonly Color Shell = Color.FromArgb(35, 20, 54);
        private static readonly Color ShellLight = Color.FromArgb(48, 28, 73);
        private static readonly Color Edge = Color.FromArgb(100, 63, 135);
        private static readonly Color Vein = Color.FromArgb(57, 32, 80);
        private static readonly Color Acid = Color.FromArgb(174, 245, 100);
        private static readonly Color Pale = Color.FromArgb(247, 237, 255);
        private static readonly Color Muted = Color.FromArgb(187, 165, 208);
        private static readonly Color Pink = Color.FromArgb(224, 141, 255);
        private static readonly Color Amber = Color.FromArgb(255, 195, 106);

        public MonitorForm()
        {
            Text = "Charge Monitor";
            ClientSize = new Size(940, 690);
            MinimumSize = new Size(740, 565);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Ink;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            ConfigureButton(copy, "Copy details");
            ConfigureButton(reset, "Reset");
            copy.Click += delegate { CopyDetails(); };
            reset.Click += delegate { engine.Reset(); history.Clear(); peak = 0; estimate = new Estimate(); RefreshReading(); Invalidate(); };
            Controls.Add(copy); Controls.Add(reset);
            worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = BatteryReader.Read(); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
            {
                if (IsDisposed || Disposing) return;
                if (e.Error != null) { error = e.Error.Message; reading = null; estimate = new Estimate(); }
                else
                {
                    error = ""; reading = (Reading)e.Result; updated = DateTime.UtcNow;
                    estimate = engine.Update(reading, updated);
                    if (estimate.Watts.HasValue) peak = Math.Max(peak, estimate.Watts.Value);
                    history.Add(new PlotPoint { At = updated, Watts = estimate.Watts });
                    history.RemoveAll(p => (updated - p.At).TotalMinutes > 10);
                }
                Invalidate();
            };
            timer.Interval = 1000;
            timer.Tick += delegate { RefreshReading(); };
            Shown += delegate { RefreshReading(); timer.Start(); };
            FormClosed += delegate { timer.Stop(); };
            ArrangeButtons();
        }

        private void ConfigureButton(Button b, string text)
        {
            b.Text = text; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Edge;
            b.FlatAppearance.MouseOverBackColor = ShellLight; b.BackColor = Shell; b.ForeColor = Pale;
            b.Font = new Font("Segoe UI", 9, FontStyle.Bold);
            b.TabStop = true; b.Cursor = Cursors.Hand;
        }
        private void RefreshReading() { if (!worker.IsBusy) worker.RunWorkerAsync(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (copy != null && reset != null) ArrangeButtons(); }
        private void ArrangeButtons()
        {
            if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
            scale = Math.Min(ClientSize.Width / 900f, ClientSize.Height / 650f);
            ox = (ClientSize.Width - 900 * scale) / 2;
            oy = (ClientSize.Height - 650 * scale) / 2;
            Place(copy, 655, 606, 115, 32); Place(reset, 779, 606, 93, 32);
        }
        private void Place(Button b, int x, int y, int w, int h)
        {
            b.Bounds = new Rectangle((int)(ox + x * scale), (int)(oy + y * scale), (int)(w * scale), (int)(h * scale));
        }
        private string Details()
        {
            StringBuilder s = new StringBuilder("Charge Monitor diagnostics\r\n");
            s.AppendLine("Updated: " + updated.ToLocalTime().ToString("G"));
            s.AppendLine("Source: " + (reading == null ? "Unavailable" : reading.Source));
            if (reading != null)
            {
                s.AppendLine("Online: " + Value(reading.Online) + ", charging: " + Value(reading.Charging) + ", discharging: " + Value(reading.Discharging));
                s.AppendLine("Capacity: " + Value(reading.Capacity) + ", full: " + Value(reading.Full) + ", design: " + Value(reading.Design));
                s.AppendLine("Rate: " + Value(reading.Rate) + ", relative units: " + reading.Relative);
                s.AppendLine("Windows time to full: " + Value(reading.WindowsMinutes));
                s.AppendLine(reading.Detail);
            }
            s.AppendLine("Displayed estimate: " + estimate.Time + " (" + estimate.Caption + ")");
            if (error.Length > 0) s.AppendLine("Error: " + error);
            return s.ToString();
        }
        private static string Value(object value) { return value == null ? "unavailable" : Convert.ToString(value, CultureInfo.InvariantCulture); }
        private void CopyDetails()
        {
            try { Clipboard.SetText(Details()); copy.Text = "Copied"; }
            catch (Exception) { MessageBox.Show(this, "The clipboard is busy. Please try again.", "Charge Monitor"); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (LinearGradientBrush b = new LinearGradientBrush(ClientRectangle, Color.FromArgb(30, 13, 47), Ink, 65f))
                g.FillRectangle(b, ClientRectangle);
            g.TranslateTransform(ox, oy); g.ScaleTransform(scale, scale);
            DrawVeins(g); DrawHeader(g);
            Panel(g, 28, 108, 410, 166); Panel(g, 456, 108, 416, 166);
            DrawText(g, "CHARGE RATE", 48, 122, 200, 21, 13, Muted, true);
            string watts = estimate.Watts.HasValue ? estimate.Watts.Value.ToString("0.0") + " W" : "—";
            DrawText(g, watts, 46, 147, 370, 66, 49, Acid, true);
            string rateCaption = estimate.Watts.HasValue ? estimate.RateSource : "Live rate unavailable";
            if (reading == null) rateCaption = "Waiting for Windows";
            DrawText(g, rateCaption, 48, 231, 370, 24, 15, Muted, false);

            DrawText(g, "TIME TO FULL", 476, 122, 250, 21, 13, Muted, true);
            DrawText(g, estimate.Time, 474, 148, 376, 64, estimate.Time.Length > 10 ? 36 : 44, Pale, true);
            DrawText(g, estimate.Caption, 476, 230, 375, 28, 15, Muted, false);

            Panel(g, 28, 290, 270, 98); Panel(g, 314, 290, 270, 98); Panel(g, 600, 290, 272, 98);
            double? percent = reading == null ? null : reading.Percent;
            DrawText(g, "BATTERY", 44, 301, 220, 19, 12, Muted, true);
            DrawText(g, percent.HasValue ? Math.Round(percent.Value) + "%" : "—", 44, 320, 220, 35, 26, Pale, true);
            RoundFill(g, 44, 367, 236, 6, 3, Vein);
            if (percent.HasValue && percent > 0) RoundFill(g, 44, 367, (float)(236 * Math.Min(100, percent.Value) / 100), 6, 3, Acid);
            DrawText(g, "POWER STATE", 330, 301, 220, 19, 12, Muted, true);
            DrawText(g, StateText(), 330, 323, 240, 33, 23, Pale, true);
            DrawText(g, reading != null && reading.Online == true ? "External power" : reading != null && reading.Online == false ? "Battery power" : "Status unavailable", 330, 358, 240, 20, 13, Muted, false);
            DrawText(g, "BATTERY HEALTH", 616, 301, 230, 19, 12, Muted, true);
            double? health = reading != null && reading.Full.HasValue && reading.Design.HasValue && reading.Design > 0
                ? (double?)(reading.Full.Value * 100 / reading.Design.Value) : null;
            DrawText(g, health.HasValue ? Math.Round(health.Value) + "%" : "—", 616, 320, 220, 35, 26, Pale, true);
            DrawText(g, health.HasValue ? "Full / design capacity" : "Capacity unavailable", 616, 358, 240, 20, 13, Muted, false);

            Panel(g, 28, 404, 844, 190);
            DrawText(g, "CHARGE HISTORY", 48, 413, 270, 24, 14, Muted, true);
            DrawText(g, peak > 0 ? "Session peak  " + peak.ToString("0.0") + " W" : "Session peak  —", 655, 413, 198, 24, 14, Pink, true);
            DrawChart(g);
            DrawText(g, reading == null ? "Waiting for battery data" : reading.Source, 28, 602, 610, 21, 14, Muted, true);
            DrawText(g, "Battery side power • updates every second", 28, 623, 615, 21, 13, Muted, false);
            if (error.Length > 0) DrawText(g, "Reading unavailable", 28, 623, 615, 21, 13, Amber, false);
        }

        private string StateText()
        {
            if (reading == null) return "Reading";
            if (estimate.Charging) return "Charging";
            if (reading.Discharging == true) return "Discharging";
            if (reading.Online == true) return "Plugged in";
            if (reading.Online == false) return "On battery";
            return "Unknown";
        }
        private void DrawHeader(Graphics g)
        {
            DrawCrest(g, 30, 24);
            DrawText(g, "Charge Monitor", 104, 20, 470, 43, 32, Pale, true);
            DrawText(g, "Laptop battery telemetry", 106, 64, 420, 23, 16, Muted, false);
            RoundFill(g, 687, 35, 185, 36, 18, ShellLight);
            using (SolidBrush b = new SolidBrush(estimate.Charging ? Acid : Amber)) g.FillEllipse(b, 701, 47, 10, 10);
            DrawText(g, StateText(), 720, 40, 145, 26, 15, Pale, true);
        }
        private static void DrawCrest(Graphics g, float x, float y)
        {
            GraphicsState saved = g.Save(); g.TranslateTransform(x, y);
            Polygon(g, new PointF[] { new PointF(27,0), new PointF(52,12), new PointF(57,34), new PointF(42,53), new PointF(28,64), new PointF(13,53), new PointF(0,34), new PointF(5,12) }, ShellLight, Edge);
            Polygon(g, new PointF[] { new PointF(5,13), new PointF(24,22), new PointF(27,49), new PointF(12,35) }, Edge, Pink);
            Polygon(g, new PointF[] { new PointF(52,13), new PointF(33,22), new PointF(29,49), new PointF(45,35) }, Edge, Pink);
            Polygon(g, new PointF[] { new PointF(28,7), new PointF(35,25), new PointF(28,54), new PointF(21,25) }, Acid, Acid);
            g.Restore(saved);
        }
        private static void DrawVeins(Graphics g)
        {
            using (Pen p = new Pen(Vein, 1))
            {
                for (int i = 0; i < 7; i++)
                {
                    float y = 16 + i * 95;
                    g.DrawBezier(p, 0, y, 42, y + 16, 12, y + 42, 59, y + 68);
                    g.DrawBezier(p, 900, y + 14, 860, y + 20, 884, y + 47, 851, y + 70);
                }
            }
        }
        private static void Panel(Graphics g, float x, float y, float w, float h)
        {
            RoundFill(g, x, y + 3, w, h, 15, Color.FromArgb(8, 4, 16));
            using (GraphicsPath path = Rounded(x, y, w, h, 15))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(x, y, w, h), ShellLight, Shell, 90f))
            using (Pen p = new Pen(Edge, 1))
            { g.FillPath(b, path); g.DrawPath(p, path); }
            using (Pen p = new Pen(Pink, 2)) g.DrawLine(p, x + 17, y + 1, x + 45, y + 1);
        }
        private void DrawChart(Graphics g)
        {
            float left = 103, right = 850, top = 448, bottom = 562;
            DateTime now = updated == DateTime.MinValue ? DateTime.UtcNow : updated;
            double max = Math.Max(5, history.Where(p => p.Watts.HasValue).Select(p => p.Watts.Value).DefaultIfEmpty(0).Max());
            max = Math.Ceiling(max / 5) * 5;
            using (Pen grid = new Pen(Vein, 1))
                for (int i = 0; i <= 2; i++)
                {
                    float y = bottom - (bottom - top) * i / 2;
                    g.DrawLine(grid, left, y, right, y);
                    DrawText(g, (max * i / 2).ToString("0.#") + " W", 47, y - 10, 55, 20, 12, Muted, false);
                }
            List<PointF> line = new List<PointF>(); bool any = false;
            using (Pen pen = new Pen(Acid, 2.5f))
            {
                pen.LineJoin = LineJoin.Round;
                foreach (PlotPoint p in history)
                {
                    if (!p.Watts.HasValue) { DrawLine(g, pen, line); line.Clear(); continue; }
                    float x = right - (float)Math.Min(10, Math.Max(0, (now - p.At).TotalMinutes)) / 10 * (right - left);
                    float y = bottom - (float)(p.Watts.Value / max) * (bottom - top);
                    line.Add(new PointF(x, y)); any = true;
                }
                DrawLine(g, pen, line);
            }
            if (!any) DrawText(g, "Charge readings will appear here", 290, 486, 360, 28, 16, Muted, false);
            DrawText(g, "10 min ago", left, 565, 140, 20, 12, Muted, false);
            DrawText(g, "Now", right - 38, 565, 45, 20, 12, Muted, false);
        }
        private static void DrawLine(Graphics g, Pen pen, List<PointF> points)
        {
            if (points.Count > 1) g.DrawLines(pen, points.ToArray());
            else if (points.Count == 1) g.DrawEllipse(pen, points[0].X - 2, points[0].Y - 2, 4, 4);
        }
        private static void DrawText(Graphics g, string text, float x, float y, float w, float h, float size, Color color, bool bold)
        {
            using (Font f = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat fmt = new StringFormat())
            {
                fmt.LineAlignment = StringAlignment.Center; fmt.Trimming = StringTrimming.EllipsisCharacter;
                fmt.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text ?? "", f, b, new RectangleF(x, y, w, h), fmt);
            }
        }
        private static GraphicsPath Rounded(float x, float y, float w, float h, float r)
        {
            r = Math.Min(r, Math.Min(w, h) / 2);
            GraphicsPath p = new GraphicsPath();
            p.AddArc(x, y, r * 2, r * 2, 180, 90); p.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            p.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90); p.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            p.CloseFigure(); return p;
        }
        private static void RoundFill(Graphics g, float x, float y, float w, float h, float r, Color c)
        {
            using (GraphicsPath p = Rounded(x, y, w, h, r))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }
        private static void Polygon(Graphics g, PointF[] points, Color fill, Color border)
        {
            using (SolidBrush b = new SolidBrush(fill))
            using (Pen p = new Pen(border, 1.2f)) { g.FillPolygon(b, points); g.DrawPolygon(p, points); }
        }
    }
}
