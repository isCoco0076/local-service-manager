using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace LocalServiceManager
{
    internal enum ActivityKind { Disk, Gpu }

    internal struct ActivitySample
    {
        internal bool Collected;
        internal double? ActivePercent;
        internal DateTime Time;
    }

    internal sealed class ActivityCounter : IDisposable
    {
        private const uint FormatDouble = 0x200;
        private const uint MoreData = 0x800007D2;
        private readonly ActivityKind kind;
        private readonly string path;
        private IntPtr query;
        private IntPtr counter;

        internal ActivityCounter(ActivityKind kind)
        {
            this.kind = kind;
            path = kind == ActivityKind.Gpu
                ? @"\GPU Engine(*)\Utilization Percentage"
                : @"\PhysicalDisk(_Total)\% Idle Time";
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterValue
        {
            public uint Status;
            public double Value;

            internal bool Valid
            {
                get { return Status <= 1 && !Double.IsNaN(Value) && !Double.IsInfinity(Value); }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterItem
        {
            public IntPtr Name;
            public CounterValue Reading;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQuery(string source, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);

        // The caller serializes reads and disposes this counter after its last read completes.
        internal ActivitySample Read(bool prime)
        {
            if (query == IntPtr.Zero)
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return default(ActivitySample);
                if (PdhAddEnglishCounter(query, path, IntPtr.Zero, out counter) != 0)
                {
                    Dispose();
                    return default(ActivitySample);
                }
                prime = true;
            }
            if (PdhCollectQueryData(query) != 0)
            {
                Dispose();
                return default(ActivitySample);
            }

            var sample = new ActivitySample { Collected = true, Time = DateTime.Now };
            if (prime) return sample;
            sample.ActivePercent = kind == ActivityKind.Gpu ? GpuPercent() : DiskPercent();
            return sample.ActivePercent.HasValue ? sample : default(ActivitySample);
        }

        private double? DiskPercent()
        {
            CounterValue value;
            if (PdhGetFormattedCounterValue(counter, FormatDouble, IntPtr.Zero, out value) != 0 || !value.Valid)
                return null;
            return Math.Max(0, Math.Min(100, 100 - value.Value));
        }

        private double? GpuPercent()
        {
            uint bytes = 0;
            uint count;
            if (PdhGetFormattedCounterArray(counter, FormatDouble, ref bytes, out count, IntPtr.Zero) != MoreData ||
                bytes == 0 || bytes > Int32.MaxValue) return null;

            IntPtr buffer = Marshal.AllocHGlobal((int)bytes);
            try
            {
                int stride = Marshal.SizeOf(typeof(CounterItem));
                if (PdhGetFormattedCounterArray(counter, FormatDouble, ref bytes, out count, buffer) != 0 ||
                    (ulong)count * (uint)stride > bytes) return null;

                var engines = new GpuEngineTotals();
                for (int index = 0; index < count; index++)
                {
                    var item = (CounterItem)Marshal.PtrToStructure(IntPtr.Add(buffer, index * stride), typeof(CounterItem));
                    if (!item.Reading.Valid || (engines.Peak.HasValue && item.Reading.Value == 0)) continue;
                    engines.Add(Marshal.PtrToStringUni(item.Name), item.Reading.Value);
                }
                return engines.Peak;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = counter = IntPtr.Zero;
        }
    }

    internal sealed class GpuEngineTotals
    {
        private readonly Dictionary<string, double> load = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        internal double? Peak { get; private set; }

        internal void Add(string instance, double value)
        {
            if (String.IsNullOrEmpty(instance) || !instance.StartsWith("pid_", StringComparison.OrdinalIgnoreCase) || value < 0) return;
            int start = instance.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
            int end = instance.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
            if (start < 0 || end <= start) return;

            // The key identifies the adapter, physical device, and engine. Processes sharing
            // that engine contribute to the same busy time. Separate engines run in parallel.
            string engine = instance.Substring(start, end - start);
            double existing;
            load.TryGetValue(engine, out existing);
            double combined = Math.Min(100, existing + value);
            load[engine] = combined;
            Peak = Math.Max(Peak.GetValueOrDefault(), combined);
        }
    }
}
