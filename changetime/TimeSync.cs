using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace changetime
{
    /// <summary>
    /// Sets the Windows time zone and corrects the system clock using NTP.
    /// </summary>
    public static class TimeSync
    {
        private static readonly string[] NtpServers = { "time.windows.com", "pool.ntp.org", "time.google.com" };

        /// <summary>Converts an IANA zone to a Windows zone and applies it. Returns the Windows ID.</summary>
        public static string ApplyTimeZone(string ianaZone)
        {
            if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(ianaZone, out var windowsId) || windowsId is null)
                throw new Exception($"Unknown time zone '{ianaZone}'");

            TimeZoneInfo.ClearCachedData();
            if (TimeZoneInfo.Local.Id != windowsId)
            {
                var psi = new ProcessStartInfo("tzutil.exe", $"/s \"{windowsId}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                };
                using var p = Process.Start(psi)!;
                p.WaitForExit(10000);
                if (p.ExitCode != 0)
                    throw new Exception($"tzutil failed with exit code {p.ExitCode}");
                TimeZoneInfo.ClearCachedData();
            }
            return windowsId;
        }

        /// <summary>
        /// Gets the time from an NTP server and sets the system clock if it is off by more than a second.
        /// Returns how far the clock was off.
        /// </summary>
        public static async Task<TimeSpan> SyncClockAsync(CancellationToken ct = default)
        {
            Exception? last = null;
            foreach (var server in NtpServers)
            {
                try
                {
                    var offset = await GetNtpOffsetAsync(server, ct);
                    if (Math.Abs(offset.TotalSeconds) > 1)
                    {
                        var st = SYSTEMTIME.FromDateTime(DateTime.UtcNow + offset);
                        if (!SetSystemTime(ref st))
                            throw new Exception($"SetSystemTime failed (error {Marshal.GetLastWin32Error()}). Is the app running as administrator?");
                    }
                    return offset;
                }
                catch (Exception ex) when (ex is SocketException or TimeoutException or OperationCanceledException)
                {
                    last = ex;
                }
            }
            throw new Exception("Could not reach any NTP server", last);
        }

        private static async Task<TimeSpan> GetNtpOffsetAsync(string server, CancellationToken ct)
        {
            var addresses = await Dns.GetHostAddressesAsync(server, AddressFamily.InterNetwork, ct);
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(addresses[0], 123);

            var request = new byte[48];
            request[0] = 0x1B; // LI = 0, Version = 3, Mode = 3 (client)

            var t1 = DateTime.UtcNow;
            await udp.SendAsync(request, ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            UdpReceiveResult result;
            try
            {
                result = await udp.ReceiveAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"NTP server {server} did not respond");
            }
            var t4 = DateTime.UtcNow;

            var data = result.Buffer;
            if (data.Length < 48) throw new TimeoutException("Short NTP reply");

            var t2 = ReadTimestamp(data, 32); // server receive time
            var t3 = ReadTimestamp(data, 40); // server transmit time

            // Standard NTP clock offset: ((t2 - t1) + (t3 - t4)) / 2
            return TimeSpan.FromTicks(((t2 - t1).Ticks + (t3 - t4).Ticks) / 2);
        }

        private static DateTime ReadTimestamp(byte[] data, int offset)
        {
            ulong seconds = (ulong)data[offset] << 24 | (ulong)data[offset + 1] << 16 | (ulong)data[offset + 2] << 8 | data[offset + 3];
            ulong fraction = (ulong)data[offset + 4] << 24 | (ulong)data[offset + 5] << 16 | (ulong)data[offset + 6] << 8 | data[offset + 7];
            double ms = seconds * 1000.0 + fraction * 1000.0 / 0x100000000L;
            return new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEMTIME
        {
            public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;

            public static SYSTEMTIME FromDateTime(DateTime utc) => new()
            {
                Year = (ushort)utc.Year,
                Month = (ushort)utc.Month,
                DayOfWeek = (ushort)utc.DayOfWeek,
                Day = (ushort)utc.Day,
                Hour = (ushort)utc.Hour,
                Minute = (ushort)utc.Minute,
                Second = (ushort)utc.Second,
                Milliseconds = (ushort)utc.Millisecond,
            };
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetSystemTime(ref SYSTEMTIME st);
    }
}
