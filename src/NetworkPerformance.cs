using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace LocalServiceManager
{
    internal struct LinkCounters
    {
        internal ulong ReceivedBytes;
        internal ulong SentBytes;
        internal ulong ReceiveBitsPerSecond;
        internal ulong SendBitsPerSecond;
    }

    internal struct NetworkRate
    {
        private static readonly string[] Units = { "B/s", "KiB/s", "MiB/s", "GiB/s" };
        internal double ReceivedPerSecond;
        internal double SentPerSecond;
        internal double? ReceiveLinkUsage;
        internal double? SendLinkUsage;

        internal static string Format(double bytesPerSecond)
        {
            int index = 0;
            while (bytesPerSecond >= 1024 && index < Units.Length - 1)
            {
                bytesPerSecond /= 1024;
                index++;
            }
            return bytesPerSecond.ToString(index == 0 ? "0" : "0.0", CultureInfo.CurrentCulture) + " " + Units[index];
        }
    }

    internal sealed class NetworkSnapshot
    {
        private const byte HardwareInterface = 0x01;
        private const byte FilterInterface = 0x02;
        private const uint Up = 1;
        private readonly Dictionary<ulong, LinkCounters> links;
        private readonly long sampleTick;
        internal readonly DateTime Time;

        internal NetworkSnapshot(Dictionary<ulong, LinkCounters> links, long sampleTick, DateTime time)
        {
            this.links = links;
            this.sampleTick = sampleTick;
            Time = time;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InterfaceRow
        {
            public ulong Luid;
            public uint Index;
            public Guid InterfaceGuid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Alias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Description;
            public uint PhysicalAddressLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PhysicalAddress;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PermanentPhysicalAddress;
            public uint Mtu, Type, TunnelType, MediaType, PhysicalMediumType, AccessType, DirectionType;
            public byte Flags;
            public uint OperStatus, AdminStatus, MediaConnectState;
            public Guid NetworkGuid;
            public uint ConnectionType;
            public ulong TransmitLinkSpeed, ReceiveLinkSpeed;
            public ulong InOctets, InUcastPkts, InNUcastPkts, InDiscards, InErrors, InUnknownProtos;
            public ulong InUcastOctets, InMulticastOctets, InBroadcastOctets;
            public ulong OutOctets, OutUcastPkts, OutNUcastPkts, OutDiscards, OutErrors;
            public ulong OutUcastOctets, OutMulticastOctets, OutBroadcastOctets, OutQLen;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceTable
        {
            public uint Count;
            public InterfaceRow First;
        }

        private static readonly int RowSize = Marshal.SizeOf(typeof(InterfaceRow));
        private static readonly int FirstOffset = Marshal.OffsetOf(typeof(InterfaceTable), "First").ToInt32();

        [DllImport("iphlpapi.dll")]
        private static extern uint GetIfTable2(out IntPtr table);

        [DllImport("iphlpapi.dll")]
        private static extern void FreeMibTable(IntPtr table);

        internal static NetworkSnapshot Read()
        {
            IntPtr table;
            if (GetIfTable2(out table) != 0 || table == IntPtr.Zero) return null;
            try
            {
                var rows = new Dictionary<ulong, LinkCounters>();
                int count = Marshal.ReadInt32(table);
                for (int i = 0; i < count; i++)
                {
                    var row = (InterfaceRow)Marshal.PtrToStructure(IntPtr.Add(table, FirstOffset + i * RowSize), typeof(InterfaceRow));
                    if ((row.Flags & (HardwareInterface | FilterInterface)) != HardwareInterface || row.OperStatus != Up) continue;

                    rows[row.Luid] = new LinkCounters
                    {
                        ReceivedBytes = row.InOctets,
                        SentBytes = row.OutOctets,
                        ReceiveBitsPerSecond = row.ReceiveLinkSpeed,
                        SendBitsPerSecond = row.TransmitLinkSpeed
                    };
                }
                return new NetworkSnapshot(rows, Stopwatch.GetTimestamp(), DateTime.Now);
            }
            finally { FreeMibTable(table); }
        }

        internal NetworkRate? RateSince(NetworkSnapshot previous)
        {
            if (links.Count == 0) return new NetworkRate();
            if (previous == null || links.Count != previous.links.Count || sampleTick <= previous.sampleTick) return null;

            double seconds = (sampleTick - previous.sampleTick) / (double)Stopwatch.Frequency;
            double receivedBytes = 0, sentBytes = 0, receiveSpeed = 0, sendSpeed = 0;
            bool canEstimateReceive = true, canEstimateSend = true;
            foreach (var pair in links)
            {
                LinkCounters before;
                var now = pair.Value;
                if (!previous.links.TryGetValue(pair.Key, out before) ||
                    now.ReceivedBytes < before.ReceivedBytes || now.SentBytes < before.SentBytes) return null;

                receivedBytes += now.ReceivedBytes - before.ReceivedBytes;
                sentBytes += now.SentBytes - before.SentBytes;
                receiveSpeed += now.ReceiveBitsPerSecond;
                sendSpeed += now.SendBitsPerSecond;
                canEstimateReceive &= now.ReceiveBitsPerSecond > 0 && now.ReceiveBitsPerSecond != UInt64.MaxValue;
                canEstimateSend &= now.SendBitsPerSecond > 0 && now.SendBitsPerSecond != UInt64.MaxValue;
            }

            var rate = new NetworkRate { ReceivedPerSecond = receivedBytes / seconds, SentPerSecond = sentBytes / seconds };
            if (canEstimateReceive) rate.ReceiveLinkUsage = Math.Min(100, rate.ReceivedPerSecond * 800 / receiveSpeed);
            if (canEstimateSend) rate.SendLinkUsage = Math.Min(100, rate.SentPerSecond * 800 / sendSpeed);
            return rate;
        }
    }
}
