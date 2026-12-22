using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ChargeMonitorV2
{
    internal sealed class Reading
    {
        public bool? Online, Charging, Discharging;
        public double? Capacity, Full, Design, Rate, Percent, WindowsMinutes;
        public bool Relative, Nominal;
        public string Source = "Unavailable", Detail = "";
    }

    internal static class BatteryReader
    {
        private sealed class WmiValues { public double? Full, Design, Minutes; }
        private static readonly object WmiLock = new object();
        private static WmiValues cachedWmi = new WmiValues();
        private static DateTime nextWmi = DateTime.MinValue;
        private static bool wmiBusy;

        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData
        {
            public uint Size;
            public Guid ClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct QueryInfo { public uint Tag; public int Level, AtRate; }
        [StructLayout(LayoutKind.Sequential)]
        private struct WaitStatus { public uint Tag, Timeout, PowerState, LowCapacity, HighCapacity; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BatteryInfo
        {
            public uint Capabilities;
            public byte Technology, R1, R2, R3, C1, C2, C3, C4;
            public uint Designed, Full, Alert1, Alert2, Bias, Cycles;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct BatteryStatus { public uint State, Capacity, Voltage; public int Rate; }
        [StructLayout(LayoutKind.Sequential)]
        private struct PowerStatus
        {
            public byte AC, Flags, Percent, Saver;
            public uint Life, FullLife;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct SystemBattery
        {
            public byte Online, Present, Charging, Discharging, R1, R2, R3, Tag;
            public uint Maximum, Remaining;
            public int Rate;
            public uint EstimatedTime, Alert1, Alert2;
        }

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, uint size, out uint required, IntPtr device);
        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        private static extern bool QueryTag(SafeFileHandle h, uint code, ref uint input, int inputSize, out uint tag, int outputSize, out int returned, IntPtr overlap);
        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        private static extern bool QueryInfoDevice(SafeFileHandle h, uint code, ref QueryInfo input, int inputSize, out BatteryInfo output, int outputSize, out int returned, IntPtr overlap);
        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        private static extern bool QueryStatus(SafeFileHandle h, uint code, ref WaitStatus input, int inputSize, out BatteryStatus output, int outputSize, out int returned, IntPtr overlap);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemPowerStatus(out PowerStatus status);
        [DllImport("powrprof.dll")]
        private static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out SystemBattery output, int outputSize);

        private static bool Valid(uint n) { return n != 0 && n != UInt32.MaxValue; }

        private static List<Reading> ReadDevices(List<string> errors)
        {
            List<Reading> results = new List<Reading>();
            Guid guid = new Guid("72631E54-78A4-11D0-BCF7-00AA00B7B32A");
            IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) { errors.Add("Battery enumeration: " + Marshal.GetLastWin32Error()); return results; }
            try
            {
                for (uint i = 0; i < 32; i++)
                {
                    InterfaceData data = new InterfaceData();
                    data.Size = (uint)Marshal.SizeOf(typeof(InterfaceData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                    uint required;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required < 6 || required > 65536) continue;
                    IntPtr detail = Marshal.AllocHGlobal((int)required);
                    string path = null;
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, detail, required, out required, IntPtr.Zero))
                            path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                    if (String.IsNullOrEmpty(path)) continue;
                    using (SafeFileHandle h = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (h.IsInvalid) { errors.Add("Open battery: " + Marshal.GetLastWin32Error()); continue; }
                        uint wait = 0, tag; int returned;
                        if (!QueryTag(h, 0x294040, ref wait, 4, out tag, 4, out returned, IntPtr.Zero) || tag == 0) continue;
                        QueryInfo qi = new QueryInfo { Tag = tag, Level = 0, AtRate = 0 };
                        BatteryInfo info;
                        if (!QueryInfoDevice(h, 0x294044, ref qi, Marshal.SizeOf(typeof(QueryInfo)), out info,
                            Marshal.SizeOf(typeof(BatteryInfo)), out returned, IntPtr.Zero))
                        { errors.Add("Battery information: " + Marshal.GetLastWin32Error()); continue; }
                        if ((info.Capabilities & 0x80000000) == 0) continue;
                        WaitStatus ws = new WaitStatus { Tag = tag, Timeout = 0 };
                        BatteryStatus s;
                        if (!QueryStatus(h, 0x29404C, ref ws, Marshal.SizeOf(typeof(WaitStatus)), out s,
                            Marshal.SizeOf(typeof(BatteryStatus)), out returned, IntPtr.Zero))
                        { errors.Add("Battery status: " + Marshal.GetLastWin32Error()); continue; }
                        bool relative = (info.Capabilities & 0x40000000) != 0;
                        Reading r = new Reading();
                        r.Online = (s.State & 1) != 0;
                        r.Discharging = (s.State & 2) != 0 || s.Rate < 0 && s.Rate != Int32.MinValue;
                        r.Charging = (s.State & 4) != 0 || s.Rate > 0;
                        r.Relative = relative;
                        if (Valid(s.Capacity)) r.Capacity = s.Capacity;
                        else if (s.Capacity == 0) r.Capacity = 0;
                        if (Valid(info.Full)) r.Full = info.Full;
                        if (Valid(info.Designed)) r.Design = info.Designed;
                        if (!relative && s.Rate != Int32.MinValue) r.Rate = s.Rate;
                        if (r.Capacity.HasValue && r.Full.HasValue && r.Capacity <= r.Full * 1.1)
                            r.Percent = Math.Min(100, r.Capacity.Value * 100 / r.Full.Value);
                        r.Source = "Windows battery device";
                        r.Detail = "State=" + s.State + ", rate=" + s.Rate + ", capacity=" + s.Capacity +
                            ", full=" + info.Full + ", relative=" + relative;
                        results.Add(r);
                    }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return results;
        }

        private static double? Number(ManagementBaseObject o, string name)
        {
            try
            {
                object v = o[name];
                if (v == null) return null;
                double n = Convert.ToDouble(v);
                return n > 0 && n < UInt32.MaxValue ? (double?)n : null;
            }
            catch { return null; }
        }

        private static WmiValues GetCachedWmi()
        {
            lock (WmiLock)
            {
                if (!wmiBusy && DateTime.UtcNow >= nextWmi)
                {
                    wmiBusy = true;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        WmiValues values = new WmiValues();
                        try
                        {
                            using (ManagementObjectSearcher search = new ManagementObjectSearcher(
                                "root\\CIMV2", "SELECT FullChargeCapacity, DesignCapacity, TimeToFullCharge FROM Win32_Battery"))
                            using (ManagementObjectCollection rows = search.Get())
                            {
                                foreach (ManagementObject row in rows)
                                using (row)
                                {
                                    values.Full = Number(row, "FullChargeCapacity");
                                    values.Design = Number(row, "DesignCapacity");
                                    values.Minutes = Number(row, "TimeToFullCharge");
                                    break;
                                }
                            }
                        }
                        catch { }
                        finally
                        {
                            lock (WmiLock)
                            {
                                cachedWmi = values;
                                nextWmi = DateTime.UtcNow.AddMinutes(1);
                                wmiBusy = false;
                            }
                        }
                    });
                }
                return cachedWmi;
            }
        }

        public static Reading Read()
        {
            List<string> errors = new List<string>();
            try
            {
                List<Reading> devices = ReadDevices(errors);
                if (devices.Count == 1) return devices[0];
                if (devices.Count > 1)
                {
                    // Sum only absolute readings. Relative units cannot be combined across batteries.
                    bool absolute = true;
                    foreach (Reading d in devices) absolute &= !d.Relative && d.Full.HasValue && d.Capacity.HasValue;
                    if (absolute)
                    {
                        Reading sum = new Reading { Capacity = 0, Full = 0, Design = 0, Rate = 0, Online = false, Charging = false, Discharging = false };
                        foreach (Reading d in devices)
                        {
                            sum.Capacity += d.Capacity; sum.Full += d.Full;
                            sum.Design = sum.Design.HasValue && d.Design.HasValue ? sum.Design + d.Design : null;
                            sum.Rate = sum.Rate.HasValue && d.Rate.HasValue ? sum.Rate + d.Rate : null;
                            sum.Online = sum.Online == true || d.Online == true;
                            sum.Charging = sum.Charging == true || d.Charging == true;
                            sum.Discharging = sum.Discharging == true || d.Discharging == true;
                        }
                        sum.Percent = Math.Min(100, sum.Capacity.Value * 100 / sum.Full.Value);
                        sum.Source = "Windows battery devices";
                        sum.Detail = devices.Count + " system batteries";
                        return sum;
                    }
                    return devices[0];
                }
            }
            catch (Exception e) { errors.Add(e.GetType().Name); }
            Reading fallback = new Reading { Source = "Windows power status" };
            PowerStatus p;
            if (GetSystemPowerStatus(out p))
            {
                fallback.Online = p.AC == 255 ? (bool?)null : p.AC == 1;
                if (p.Flags != 255 && p.Flags != 128)
                {
                    fallback.Charging = (p.Flags & 8) != 0;
                    fallback.Discharging = p.AC == 0;
                }
                if (p.Percent <= 100 && p.Flags != 128) fallback.Percent = p.Percent;
                fallback.Detail = "AC=" + p.AC + ", flags=" + p.Flags + ", percent=" + p.Percent;
            }
            // This API can remain available when individual battery handles are denied.
            try
            {
                SystemBattery b;
                int status = CallNtPowerInformation(5, IntPtr.Zero, 0, out b, Marshal.SizeOf(typeof(SystemBattery)));
                if (status == 0 && b.Present != 0)
                {
                    fallback.Source = "Windows system battery";
                    fallback.Online = b.Online != 0;
                    fallback.Charging = b.Charging != 0 || b.Rate > 0;
                    fallback.Discharging = b.Discharging != 0 || (b.Rate < 0 && b.Rate != Int32.MinValue);
                    fallback.Rate = b.Rate == Int32.MinValue ? (double?)null : b.Rate;
                    if (Valid(b.Maximum) && b.Remaining != UInt32.MaxValue)
                    {
                        fallback.Full = b.Maximum; fallback.Capacity = b.Remaining;
                        fallback.Nominal = true;
                        if (!fallback.Percent.HasValue)
                            fallback.Percent = Math.Min(100, b.Remaining * 100d / b.Maximum);
                    }
                    fallback.Detail += "; system rate=" + b.Rate + ", capacity=" + b.Remaining + ", nominal=" + b.Maximum;
                }
                else errors.Add("System battery status: " + status);
            }
            catch (Exception e) { errors.Add("System battery: " + e.GetType().Name); }
            // WMI can be slow. Refresh its optional fields in the background.
            WmiValues wmi = GetCachedWmi();
            double? full = wmi.Full, design = wmi.Design;
            if (full.HasValue && (!fallback.Full.HasValue || (full >= fallback.Capacity && full / fallback.Full > 0.5 && full / fallback.Full < 1.2)))
            {
                fallback.Full = full; fallback.Design = design; fallback.Nominal = false;
            }
            if (fallback.Charging == true && wmi.Minutes.HasValue && wmi.Minutes <= 1440) fallback.WindowsMinutes = wmi.Minutes;
            if (!fallback.Capacity.HasValue && fallback.Full.HasValue && fallback.Percent.HasValue)
                fallback.Capacity = fallback.Full * fallback.Percent / 100;
            if (errors.Count > 0) fallback.Detail += "; " + String.Join("; ", errors.ToArray());
            return fallback;
        }
    }
}
