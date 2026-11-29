using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LocalServiceManager
{
    internal sealed class SystemPerformanceBar : FlowLayoutPanel
    {
        private const int IntervalMs = 3000;
        private const int CounterRetryMs = 30000;
        private readonly Label cpu;
        private readonly Label memory;
        private readonly Label network;
        private readonly Label sampled;
        private readonly ToolTip hints;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly ActivityGauge[] gauges;

        private bool sampling;
        private int session;
        private long nextSystemSample;
        private long nextNetworkSample;
        private bool readingSystem;
        private bool readingNetwork;
        private CpuTimes? previousCpu;
        private NetworkSnapshot previousNetwork;

        private sealed class ActivityGauge
        {
            internal readonly string Caption;
            internal readonly string Description;
            internal readonly ActivityCounter Source;
            internal readonly Label Label;
            internal bool Primed;
            internal long NextSample;
            internal Task<ActivitySample> Pending;

            internal ActivityGauge(string caption, string description, ActivityKind kind, Label label)
            {
                Caption = caption;
                Description = description;
                Source = new ActivityCounter(kind);
                Label = label;
            }
        }

        internal SystemPerformanceBar(ToolTip hints)
        {
            this.hints = hints;
            Dock = DockStyle.Fill;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Color.FromArgb(234, 239, 246);
            Padding = new Padding(10, 4, 0, 4);
            Margin = new Padding(0, 0, 0, 6);
            Name = "systemPerformance";
            AccessibleName = "整机性能";

            var title = AddLabel("整机性能");
            title.ForeColor = Color.FromArgb(36, 71, 112);
            cpu = AddLabel("CPU —", 82);
            memory = AddLabel("内存 —", 82);
            gauges = new[]
            {
                new ActivityGauge("磁盘活动", "Windows 磁盘合计计数器的活动率。", ActivityKind.Disk, AddLabel("磁盘活动 —", 112)),
                new ActivityGauge("GPU", "合计同一引擎的使用率，显示所有显卡中最忙的引擎。", ActivityKind.Gpu, AddLabel("GPU —", 78))
            };
            network = AddLabel("网络 —", 176);
            sampled = AddLabel("采样中…");
            sampled.ForeColor = Color.FromArgb(75, 91, 115);
            hints.SetToolTip(title, "每 3 秒更新整机指标。窗口最小化时暂停。");
            hints.SetToolTip(cpu, "整机 CPU 在采样间隔内的平均使用率。");
            hints.SetToolTip(sampled, "CPU 与内存的最近读取时间。其余指标的读取时间可悬停查看。");
        }

        private Label AddLabel(string text, int minimumWidth = 0)
        {
            var label = new Label
            {
                AutoSize = true,
                MinimumSize = new Size(minimumWidth, 0),
                Text = text,
                ForeColor = Color.FromArgb(26, 45, 73),
                Margin = new Padding(0, 2, 12, 2)
            };
            Controls.Add(label);
            return label;
        }

        internal void Pulse(bool visible)
        {
            if (visible != sampling)
            {
                sampling = visible;
                session++;
                previousCpu = null;
                previousNetwork = null;
                nextSystemSample = nextNetworkSample = 0;
                foreach (var gauge in gauges)
                {
                    gauge.Primed = false;
                    gauge.NextSample = 0;
                    if (!visible) continue;
                    gauge.Label.Text = gauge.Caption + " —";
                    hints.SetToolTip(gauge.Label, gauge.Description + "\r\n正在采样。");
                }
                if (visible)
                {
                    cpu.Text = "CPU —";
                    memory.Text = "内存 —";
                    network.Text = "网络 —";
                    sampled.Text = "采样中…";
                    hints.SetToolTip(memory, "物理内存占用率。");
                    hints.SetToolTip(network, "正在读取物理网卡的总收发速率。");
                }
            }
            if (!sampling || IsDisposed) return;

            long now = clock.ElapsedMilliseconds;
            if (!readingSystem && now >= nextSystemSample) RefreshSystem(session);
            if (!readingNetwork && now >= nextNetworkSample) RefreshNetwork(session);
            foreach (var gauge in gauges)
                if (gauge.Pending == null && now >= gauge.NextSample) RefreshActivity(gauge, session);
        }

        private bool CanDisplay(int sampleSession)
        {
            return sampling && sampleSession == session && !Disposing && !IsDisposed;
        }

        private async void RefreshSystem(int sampleSession)
        {
            readingSystem = true;
            nextSystemSample = clock.ElapsedMilliseconds + IntervalMs;
            try
            {
                var sample = await Task.Run((Func<SystemSample>)SystemSample.Read);
                if (!CanDisplay(sampleSession)) return;

                double? usage = sample.Cpu.UsageSince(previousCpu);
                if (!previousCpu.HasValue && sample.Cpu.Available)
                    nextSystemSample = clock.ElapsedMilliseconds;
                previousCpu = sample.Cpu.Available ? (CpuTimes?)sample.Cpu : null;
                cpu.Text = "CPU " + FormatPercent(usage);
                memory.Text = "内存 " + FormatPercent(sample.MemoryPercent);
                if (sample.MemoryPercent.HasValue)
                {
                    hints.SetToolTip(memory, String.Format(CultureInfo.CurrentCulture,
                        "物理内存可用 {0:0.0} GiB / 共 {1:0.0} GiB",
                        sample.AvailableBytes / 1073741824.0, sample.TotalBytes / 1073741824.0));
                }
                else hints.SetToolTip(memory, "暂时无法读取物理内存占用率。");
                sampled.Text = sample.Cpu.Available || sample.MemoryPercent.HasValue
                    ? "采样 " + FormatTime(sample.Time) : "暂未取得数据";
            }
            catch (Exception)
            {
                if (!CanDisplay(sampleSession)) return;
                previousCpu = null;
                cpu.Text = "CPU —";
                memory.Text = "内存 —";
                sampled.Text = "暂未取得数据";
                hints.SetToolTip(memory, "暂时无法读取物理内存占用率。");
            }
            finally { readingSystem = false; }
        }

        private async void RefreshActivity(ActivityGauge gauge, int sampleSession)
        {
            bool prime = !gauge.Primed;
            gauge.NextSample = clock.ElapsedMilliseconds + IntervalMs;
            try
            {
                gauge.Pending = Task.Run(() => gauge.Source.Read(prime));
                var sample = await gauge.Pending;
                if (!CanDisplay(sampleSession)) return;

                if (!sample.Collected)
                {
                    ActivityUnavailable(gauge);
                    return;
                }
                gauge.Primed = true;
                if (!sample.ActivePercent.HasValue)
                {
                    // The first counter value establishes the baseline for the next read.
                    gauge.NextSample = clock.ElapsedMilliseconds;
                    return;
                }

                gauge.Label.Text = gauge.Caption + " " + FormatPercent(sample.ActivePercent);
                hints.SetToolTip(gauge.Label, gauge.Description + "\r\n采样 " + FormatTime(sample.Time));
            }
            catch (Exception)
            {
                if (CanDisplay(sampleSession)) ActivityUnavailable(gauge);
            }
            finally { gauge.Pending = null; }
        }

        private void ActivityUnavailable(ActivityGauge gauge)
        {
            gauge.Primed = false;
            gauge.Label.Text = gauge.Caption + " —";
            gauge.NextSample = clock.ElapsedMilliseconds + CounterRetryMs;
            hints.SetToolTip(gauge.Label, gauge.Description + "\r\n系统暂未提供有效读数，稍后重试。");
        }

        private async void RefreshNetwork(int sampleSession)
        {
            readingNetwork = true;
            nextNetworkSample = clock.ElapsedMilliseconds + IntervalMs;
            try
            {
                var snapshot = await Task.Run((Func<NetworkSnapshot>)NetworkSnapshot.Read);
                if (!CanDisplay(sampleSession)) return;

                NetworkRate? rate = snapshot == null ? null : snapshot.RateSince(previousNetwork);
                previousNetwork = snapshot;
                if (!rate.HasValue)
                {
                    network.Text = "网络 —";
                    hints.SetToolTip(network, snapshot == null ? "暂时无法读取网卡数据。" : "等待下一次采样以计算总收发速率。");
                    if (snapshot != null) nextNetworkSample = clock.ElapsedMilliseconds;
                    return;
                }

                var value = rate.Value;
                network.Text = "网络 ↓ " + NetworkRate.Format(value.ReceivedPerSecond) + "  ↑ " + NetworkRate.Format(value.SentPerSecond);
                string tip = "已连接物理网卡的总流量。↓ 接收，↑ 发送。";
                if (value.ReceiveLinkUsage.HasValue || value.SendLinkUsage.HasValue)
                    tip += "\r\n链路占用估算  ↓ " + FormatPercent(value.ReceiveLinkUsage, "0.##") +
                        "  ↑ " + FormatPercent(value.SendLinkUsage, "0.##");
                hints.SetToolTip(network, tip + "\r\n采样 " + FormatTime(snapshot.Time));
            }
            catch (Exception)
            {
                if (!CanDisplay(sampleSession)) return;
                previousNetwork = null;
                network.Text = "网络 —";
                hints.SetToolTip(network, "暂时无法读取网卡数据。");
            }
            finally { readingNetwork = false; }
        }

        private static string FormatPercent(double? value, string format = "0")
        {
            return value.HasValue ? value.Value.ToString(format, CultureInfo.CurrentCulture) + "%" : "—";
        }

        private static string FormatTime(DateTime time)
        {
            return time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                sampling = false;
                // Closing the window must not wait for an outstanding PDH call.
                if (gauges != null)
                {
                    foreach (var gauge in gauges)
                    {
                        if (gauge.Pending != null)
                            gauge.Pending.ContinueWith(_ => gauge.Source.Dispose(), TaskScheduler.Default);
                        else
                            Task.Run((Action)gauge.Source.Dispose);
                    }
                }
            }
            base.Dispose(disposing);
        }
    }

    internal struct CpuTimes
    {
        internal bool Available;
        internal long Idle;
        internal long Kernel;
        internal long User;

        internal double? UsageSince(CpuTimes? before)
        {
            if (!Available || !before.HasValue) return null;
            var baseline = before.Value;
            long kernel = Kernel - baseline.Kernel;
            long user = User - baseline.User;
            long idle = Idle - baseline.Idle;
            long total = kernel + user;
            if (total <= 0 || kernel < 0 || user < 0 || idle < 0 || idle > kernel) return null;
            // Windows includes idle time in the kernel value.
            return 100.0 * (total - idle) / total;
        }
    }

    internal struct SystemSample
    {
        internal CpuTimes Cpu;
        internal double? MemoryPercent;
        internal ulong AvailableBytes;
        internal ulong TotalBytes;
        internal DateTime Time;

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
            public ulong TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll")]
        private static extern ushort GetActiveProcessorGroupCount();

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        internal static SystemSample Read()
        {
            var sample = new SystemSample();
            // On a multi-group machine GetSystemTimes does not cover the whole host.
            sample.Cpu.Available = GetActiveProcessorGroupCount() == 1 &&
                GetSystemTimes(out sample.Cpu.Idle, out sample.Cpu.Kernel, out sample.Cpu.User);
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref status) && status.TotalPhysical > 0 && status.Load <= 100)
            {
                sample.MemoryPercent = status.Load;
                sample.AvailableBytes = status.AvailablePhysical;
                sample.TotalBytes = status.TotalPhysical;
            }
            sample.Time = DateTime.Now;
            return sample;
        }
    }

}
