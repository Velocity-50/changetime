using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json.Serialization;

namespace changetime
{
    public record GeoResult(string Ip, string Country, string CountryCode, string Capital, string IanaTimeZone);

    /// <summary>
    /// Looks up the public IPv4 address, its country, the country's capital and a time zone.
    /// </summary>
    public static class GeoLocator
    {
        // HttpClient that only connects over IPv4, so the lookup sees the IPv4 address.
        private static readonly HttpClient Http = new(new SocketsHttpHandler
        {
            ConnectCallback = async (ctx, ct) =>
            {
                var addrs = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, AddressFamily.InterNetwork, ct);
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(addrs, ctx.DnsEndPoint.Port, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        })
        { Timeout = TimeSpan.FromSeconds(15) };

        /// <summary>
        /// Time zone of the capital city, for countries that span several time zones.
        /// Countries with a single time zone use the zone returned by the lookup,
        /// which is the same zone as the capital.
        /// </summary>
        private static readonly Dictionary<string, string> CapitalZoneOverrides = new(StringComparer.OrdinalIgnoreCase)
        {
            ["US"] = "America/New_York",      // Washington, D.C.
            ["CA"] = "America/Toronto",       // Ottawa
            ["MX"] = "America/Mexico_City",   // Mexico City
            ["BR"] = "America/Sao_Paulo",     // Brasília
            ["AR"] = "America/Argentina/Buenos_Aires",
            ["CL"] = "America/Santiago",
            ["EC"] = "America/Guayaquil",     // Quito
            ["RU"] = "Europe/Moscow",
            ["UA"] = "Europe/Kyiv",
            ["ES"] = "Europe/Madrid",
            ["PT"] = "Europe/Lisbon",
            ["FR"] = "Europe/Paris",
            ["GB"] = "Europe/London",
            ["NL"] = "Europe/Amsterdam",
            ["DK"] = "Europe/Copenhagen",
            ["NO"] = "Europe/Oslo",
            ["AU"] = "Australia/Sydney",      // Canberra
            ["NZ"] = "Pacific/Auckland",      // Wellington
            ["ID"] = "Asia/Jakarta",
            ["KZ"] = "Asia/Almaty",           // Astana
            ["MN"] = "Asia/Ulaanbaatar",
            ["CD"] = "Africa/Kinshasa",
            ["KI"] = "Pacific/Tarawa",
            ["FM"] = "Pacific/Pohnpei",       // Palikir
            ["PG"] = "Pacific/Port_Moresby",
            ["CN"] = "Asia/Shanghai",         // Beijing
        };

        public static async Task<GeoResult> LookupAsync(bool useCapital, CancellationToken ct = default)
        {
            GeoResult raw;
            try
            {
                raw = await FromIpWhoIs(ct);
            }
            catch
            {
                raw = await FromIpApi(ct); // fallback provider
            }

            string zone = raw.IanaTimeZone;
            if (useCapital && CapitalZoneOverrides.TryGetValue(raw.CountryCode, out var capitalZone))
                zone = capitalZone;

            return raw with { IanaTimeZone = zone };
        }

        private static async Task<GeoResult> FromIpWhoIs(CancellationToken ct)
        {
            var r = await Http.GetFromJsonAsync<IpWhoIsResponse>("https://ipwho.is/", ct)
                    ?? throw new Exception("Empty response from ipwho.is");
            if (!r.Success || string.IsNullOrEmpty(r.CountryCode) || string.IsNullOrEmpty(r.TimeZone?.Id))
                throw new Exception("ipwho.is lookup failed: " + r.Message);
            return new GeoResult(r.Ip ?? "?", r.Country ?? r.CountryCode, r.CountryCode, r.Capital ?? "?", r.TimeZone!.Id!);
        }

        private static async Task<GeoResult> FromIpApi(CancellationToken ct)
        {
            // ip-api.com free tier is HTTP only.
            var r = await Http.GetFromJsonAsync<IpApiResponse>(
                        "http://ip-api.com/json/?fields=status,message,country,countryCode,timezone,query", ct)
                    ?? throw new Exception("Empty response from ip-api.com");
            if (r.Status != "success" || string.IsNullOrEmpty(r.CountryCode) || string.IsNullOrEmpty(r.Timezone))
                throw new Exception("ip-api.com lookup failed: " + r.Message);
            return new GeoResult(r.Query ?? "?", r.Country ?? r.CountryCode, r.CountryCode, "?", r.Timezone);
        }

        private class IpWhoIsResponse
        {
            [JsonPropertyName("ip")] public string? Ip { get; set; }
            [JsonPropertyName("success")] public bool Success { get; set; }
            [JsonPropertyName("message")] public string? Message { get; set; }
            [JsonPropertyName("country")] public string? Country { get; set; }
            [JsonPropertyName("country_code")] public string? CountryCode { get; set; }
            [JsonPropertyName("capital")] public string? Capital { get; set; }
            [JsonPropertyName("timezone")] public TimeZoneInfoDto? TimeZone { get; set; }
        }

        private class TimeZoneInfoDto
        {
            [JsonPropertyName("id")] public string? Id { get; set; }
        }

        private class IpApiResponse
        {
            [JsonPropertyName("status")] public string? Status { get; set; }
            [JsonPropertyName("message")] public string? Message { get; set; }
            [JsonPropertyName("country")] public string? Country { get; set; }
            [JsonPropertyName("countryCode")] public string? CountryCode { get; set; }
            [JsonPropertyName("timezone")] public string? Timezone { get; set; }
            [JsonPropertyName("query")] public string? Query { get; set; }
        }
    }
}
