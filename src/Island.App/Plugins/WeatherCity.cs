using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Island.App;

internal record WeatherCity(string Name, string Region, double Latitude, double Longitude)
{
    internal bool Valid => Name is { Length: > 0 and <= 48 } && !string.IsNullOrWhiteSpace(Name)
        && Region is { Length: <= 120 } && !Name.Any(char.IsControl) && !Region.Any(char.IsControl)
        && Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180;

    internal bool Near(WeatherCity other) => Math.Abs(Latitude - other.Latitude) < .01
        && Math.Abs(Longitude - other.Longitude) < .01;

    internal string Forecast => FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={Latitude:F5}&longitude={Longitude:F5}") +
        "&current=temperature_2m,weather_code,relative_humidity_2m,apparent_temperature,wind_speed_10m" +
        "&daily=temperature_2m_max,temperature_2m_min,weather_code,precipitation_probability_max&timezone=auto&forecast_days=3";

    internal static bool Supports(PluginManifest m) => m.Id == "com.island.weather" && m.Network is ["api.open-meteo.com"];

    internal static IEnumerable<WeatherCity> Presets(PluginManifest m)
    {
        foreach (var (name, url) in m.Choices)
        {
            var query = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
            if (double.TryParse(query["latitude"], CultureInfo.InvariantCulture, out var lat) &&
                double.TryParse(query["longitude"], CultureInfo.InvariantCulture, out var lon) &&
                new WeatherCity(name, "中国", lat, lon) is { Valid: true } city) yield return city;
        }
    }
}

// Host-only lookups. The card script never receives an IP response or an HTTP client.
internal static class WeatherLookup
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 262144 };

    private static readonly Lazy<string[]> Index = new(() =>
    {
        using var resource = typeof(WeatherLookup).Assembly.GetManifestResourceStream("Island.WeatherCities")!;
        using var reader = new StreamReader(new GZipStream(resource, CompressionMode.Decompress));
        return reader.ReadToEnd().Split('\n');
    });

    internal static IEnumerable<WeatherCity> Local(string query)
    {
        var key = query.Replace(" ", "");
        return Index.Value.Where(line => line.Contains(key, StringComparison.OrdinalIgnoreCase))
            .Select(line => line.Split('\t'))
            .Where(f => f[0].Contains(key) || f[2].StartsWith(key, StringComparison.OrdinalIgnoreCase) ||
                (f[1].Replace(" · ", "") + f[0]).Contains(key))
            .OrderBy(f => f[0] == key || f[2].Equals(key, StringComparison.OrdinalIgnoreCase) ? 0 :
                f[0] == key + "市" ? 1 : f[0].StartsWith(key) ? 2 : 3)
            .Take(8).Select(f => new WeatherCity(f[0], f[1] + " · 中国",
                double.Parse(f[3], CultureInfo.InvariantCulture), double.Parse(f[4], CultureInfo.InvariantCulture)));
    }

    private static string Field(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";

    internal static List<WeatherCity> Parse(JsonElement root)
    {
        var cities = new List<WeatherCity>();
        void Add(JsonElement row, string name, string[] fields, JsonElement lat, JsonElement lon)
        {
            if (!double.TryParse(lat.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
                !double.TryParse(lon.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return;
            var region = string.Join(" · ", fields.Select(k => Field(row, k)).Where(v => v != "" && v != name).Distinct());
            var city = new WeatherCity(name, region, y, x);
            if (city.Valid && !cities.Any(city.Near)) cities.Add(city);
        }
        void Read(JsonElement row, string key, string[] fields)
        {
            if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("latitude", out var lat)
                && row.TryGetProperty("longitude", out var lon)) Add(row, Field(row, key), fields, lat, lon);
        }
        if (root.ValueKind != JsonValueKind.Object) return cities;
        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in results.EnumerateArray().Take(20)) Read(row, "name", ["admin2", "admin1", "country"]);
        }
        else if (root.TryGetProperty("features", out var features) && features.ValueKind == JsonValueKind.Array)
        {
            foreach (var feature in features.EnumerateArray().Take(12))
                if (feature.ValueKind == JsonValueKind.Object && feature.TryGetProperty("properties", out var p)
                    && feature.TryGetProperty("geometry", out var g) && Field(g, "type") == "Point"
                    && g.TryGetProperty("coordinates", out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() >= 2)
                    Add(p, Field(p, "name"), ["city", "state", "country"], c[1], c[0]);
        }
        else if (!root.TryGetProperty("success", out var ok) || ok.ValueKind == JsonValueKind.True)
            Read(root, "city", ["region", "country"]);
        return cities;
    }

    internal static async Task<List<WeatherCity>> Find(string? query, CancellationToken token)
    {
        var name = Uri.EscapeDataString(query ?? "");
        string[] urls = query == null
            ? ["https://ipwho.is/", "https://get.geojs.io/v1/ip/geo.json"]
            : [$"https://geocoding-api.open-meteo.com/v1/search?name={name}&language=zh&count=12",
               $"https://photon.komoot.io/api/?q={name}&limit=8"];
        var cities = new List<WeatherCity>();
        bool responded = false;
        foreach (var url in urls)
        {
            try
            {
                using var response = await Client.GetAsync(url, token);
                response.EnsureSuccessStatusCode();
                var matches = Parse(JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(token)));
                responded = true;
                foreach (var city in matches)
                    if (!cities.Any(city.Near)) cities.Add(city);
                if (cities.Count > 0 && (query == null || cities.Count >= 5)) break;
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
            }
        }
        if (!responded) throw new HttpRequestException();
        return cities;
    }
}
