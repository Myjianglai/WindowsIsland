using System.IO.Compression;
using System.Text.Json;
using Island.App;
using Island.App.Persistence;

// The renderer runs in the supplied published Island.exe, never inside the test runner.
namespace Island.App { internal static class App { internal static void Main() => throw new NotSupportedException(); } }

internal static class PluginTests
{
    static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }

    static byte[] Repack(PluginPackage package, PluginManifest manifest, string script)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            void Add(string name, string value)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(value);
            }
            Add("plugin.json", JsonSerializer.Serialize(manifest, JsonSerializerOptions.Web));
            Add("dist/index.js", script);
            Add("sample.json", package.Sample.GetRawText());
        }
        return stream.ToArray();
    }

    static async Task Main(string[] args)
    {
        var defaults = HomeLayout.Normalize(null);
        var custom = HomeLayout.Normalize([new(HomeCard.Weather, false), new(HomeCard.Weather, true), new((HomeCard)99, true)]);
        Require(defaults.Length == 10 && custom.Length == 10 && !custom[0].Enabled &&
            HomeLayout.Arrange(defaults, false).All(x => x.Card != HomeCard.Weather) &&
            HomeLayout.Arrange(defaults, true).Any(x => x.Card == HomeCard.Weather), "home defaults, duplicate recovery and plugin availability");
        for (int mask = 0; mask < 1 << defaults.Length; mask++)
        for (int i = 0; i < defaults.Length; i++)
        {
            var order = defaults.Skip(i).Concat(defaults.Take(i)).Select(x => x with { Enabled = (mask & 1 << (int)x.Card) != 0 }).ToArray();
            var slots = HomeLayout.Arrange(order, true);
            var occupied = new HashSet<(int, int)>();
            foreach (var slot in slots)
                for (int y = slot.Row; y < slot.Row + slot.Height; y++)
                for (int x = slot.Column; x < slot.Column + slot.Width; x++)
                    if (!occupied.Add((x,y)) || y >= 2) throw new Exception("Overlapping home cards");
            if (slots.Length != order.Count(x => x.Enabled) || occupied.Count > 0 && occupied.Count != 2 * (1 + occupied.Max(p => p.Item1)))
                throw new Exception("Missing home card or gap");
        }
        Require(true, "all home visibility combinations and rotations fit without gaps");
        Require(WeatherCard.WindLabel(9, 135) == "东南风 2级" && WeatherCard.WindLabel(35, 360) == "北风 5级",
            "home wind direction and force");
        var root = Directory.CreateTempSubdirectory("island-plugins-");
        var exe = Path.GetFullPath(args[0]);
        var pkg = PluginPackage.Read(File.ReadAllBytes(args[1]));
        var m = pkg.Info;
        Require(WeatherCard.ReadWind(pkg.Sample) == 10.8 && WeatherCard.ReadWind(JsonSerializer.SerializeToElement(new { })) == null,
            "current wind read without display preferences");
        Require(WeatherCard.Scene("晴", null) == WeatherScene.Clear && WeatherCard.Scene("多云", 12) == WeatherScene.PartlyCloudy &&
            WeatherCard.Scene("阴", 28.9) == WeatherScene.Overcast && WeatherCard.Scene("晴", 29) == WeatherScene.Wind,
            "sky selection and wind boundary");
        Require(WeatherCard.Scene("冻雨", 45) == WeatherScene.Rain && WeatherCard.Scene("阵雪", 36) == WeatherScene.Snow &&
            WeatherCard.Scene("雷暴", 70) == WeatherScene.Storm && WeatherCard.Scene("雾", 9) == WeatherScene.Fog,
            "precipitation, storms and fog take priority over wind");
        var hours = WeatherHour.Read(JsonSerializer.Deserialize<JsonElement>("""
            {"current":{"time":"2026-12-22T23:45","temperature_2m":-1.2},
             "hourly":{"time":["2026-12-22T23:00","2026-12-23T00:00","2026-12-23T01:00","2026-12-23T02:00"],
                       "temperature_2m":[0,-2,null,-4]}}
            """));
        Require(hours.Length == 2 && hours[0].Celsius == -1.2 && hours[1].Time.Day == 23 &&
            hours[1].Celsius == -2, "hourly forecast crosses midnight and stops at missing temperature");
        Require(WeatherHour.Read(pkg.Sample).Length == 0, "no invented hourly values for legacy data");
        var sample = await PluginEntry.Render(exe, new(pkg.Script, "浦江镇", pkg.Sample), CancellationToken.None);
        var preview = new PluginItem(pkg, new(pkg.Bytes, true, true, "浦江镇", View: sample));
        Require(WeatherCard.From(preview) is { Days.Length: 3, Metrics.Length: 3, Sky: "多云" },
            "weather layout accepts installed card output");
        var dates = Enumerable.Range(0, 14).Select(i => new DateOnly(2026, 12, 22).AddDays(i).ToString("yyyy-MM-dd")).ToArray();
        var daily = JsonSerializer.SerializeToElement(new { daily = new { time = dates,
            temperature_2m_min = Enumerable.Repeat(-5, 14), temperature_2m_max = Enumerable.Repeat(10, 14),
            weather_code = Enumerable.Repeat(61, 14), precipitation_probability_max = new[] { 0, 1, 2, 99 } } });
        foreach (int count in new[] { 3, 7, 14 })
        {
            var url = WeatherDay.RequestUrl(m.Choices.Values.First(), count);
            Require(url.Split("forecast_days=").Length == 2 && url.Contains($"forecast_days={count}") &&
                url.Contains("hourly=temperature_2m"), $"request {count} days and hourly data");
            var extra = WeatherDay.ReadExtra(daily, count);
            preview.State = preview.State with { ForecastDays = count, ExtraDays = extra };
            var rows = WeatherCard.From(preview)!.Days;
            Require(rows.Length == count && (count == 3 || rows[3][2] == "雨" && rows[3][4] == "降水 99%" &&
                rows[^1][4] == "降水 —" && extra[0].Fields(true, false) is [_, _, _, "23° – 50°"]),
                $"render {count} days, units and missing rain");
            if (count == 14) Require(rows[^1][1] == "01-04", "forecast crosses year boundary");
        }
        preview.State = preview.State with { View = sample with { Lines = ["different format"] } };
        Require(WeatherCard.From(preview) == null, "unsupported card format keeps standard plugin layout");
        var offer = new MarketEntry(m.Id, m.Name, m.Version, m.Author!, m.Description!, "资讯", true,
            pkg.Bytes.Length, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pkg.Bytes)),
            m.ApiVersion, m.Runtime, m.Platforms, m.Permissions, m.Network);
        var index = new MarketIndex(1, 1, [offer], []);
        Require(MarketIndex.Parse(JsonSerializer.SerializeToUtf8Bytes(index)).Plugins.Single()
            .Verify(pkg.Bytes).Info.Id == m.Id, "registry and archive match");
        Require(MarketIndex.Parse(JsonSerializer.SerializeToUtf8Bytes(index with { Revoked = [offer.Sha256] }))
            .Plugins.Length == 0, "revoked release excluded");
        foreach (var invalid in new[] { offer with { Sha256 = new string('0',64) }, offer with { Network = ["localhost"] },
            offer with { Version = "9.9.9" } })
        {
            try { invalid.Verify(pkg.Bytes); throw new Exception("Accepted incorrect market record"); }
            catch (InvalidDataException) { }
        }
        Require(true, "checksum, version and permission mismatches rejected");
        var catalog = new PluginCatalog(root.FullName, exe);
        foreach (var invalid in new[] { m with { Id = "../escape" }, m with { ApiVersion = 2 },
            m with { Choices = new() { ["bad"] = "https://localhost/" } } })
        {
            try { PluginPackage.Read(Repack(pkg, invalid, pkg.Script)); throw new Exception("Accepted invalid package"); }
            catch (InvalidDataException) { }
        }
        Require(!catalog.All.Any(), "invalid packages rejected");
        var local = m with { Id = "org.example.focus", Name = "Focus", Permissions = [], Network = [],
            Choices = new() { ["Working"] = "" } };
        await catalog.Install(PluginPackage.Read(Repack(pkg, local,
            "function render(p){return {compact:p.choice,title:'Status',metric:p.choice,lines:[]}}")), null);
        var focus = catalog.Active.Single();
        while (focus.Request != null) await Task.Delay(100);
        Require(focus.State.View?.Compact == "Working", "independent offline plugin");
        await catalog.Install(pkg, null);
        Require(catalog.Active.Count() == 2, "two active plugins");
        catalog.Remove(focus);
        var item = catalog.Active.Single();
        Require(item.State.View == null, "sample never displayed");
        if (args.Contains("--live"))
        {
            while (item.Request != null) await Task.Delay(100);
            if (item.Error != null) await catalog.Refresh(item);
            Require(item.State.Hours?.Length == 6, "six live hourly readings");
            Require(item.State.View != null, "live data " + item.State.View?.Metric + " " + item.Error);
        }
        catalog.Configure(item, item.State with { Choice = m.Choices.Keys.Last(), Compact = false });
        catalog.Configure(item, item.State with { Enabled = false });
        Require(!catalog.Active.Any() && item.Request == null && item.State.View == null, "stop and clear stale data");
        catalog = new PluginCatalog(root.FullName, exe);
        catalog.Load();
        item = catalog.All.Single();
        Require(!item.State.Enabled && !item.State.Compact && item.State.Choice == m.Choices.Keys.Last(), "restart");
        Require(item.Cities.Single().Name == item.State.Choice, "legacy city preserved");
        Require(WeatherLookup.Local("浦江镇").First().Region.Contains("上海") &&
            WeatherLookup.Local("hangzhou").First().Name == "杭州市", "offline town and pinyin lookup");
        var places = WeatherLookup.Parse(JsonSerializer.Deserialize<JsonElement>("""
            {"results":[{"name":"同名","admin1":"甲","latitude":32,"longitude":100},
                        {"name":"同名","admin1":"乙","latitude":33,"longitude":110},
                        {"name":"无效","latitude":91,"longitude":110}]}
            """));
        Require(places.Count == 2 && places[1].Region == "乙", "distinct cities and invalid coordinates");
        Require(WeatherLookup.Parse(JsonSerializer.Deserialize<JsonElement>("""
            {"features":[{"properties":{"name":"Tokyo"},"geometry":{"type":"Point","coordinates":[139,35]}}]}
            """)).Single().Latitude == 35, "Photon point order");
        Require(WeatherLookup.Parse(JsonSerializer.Deserialize<JsonElement>("""
            {"city":"Tokyo","latitude":"35.68","longitude":"139.69"}
            """)).Single().Forecast.Contains("latitude=35.68000&longitude=139.69000"), "GeoJS string coordinates");
        Require(WeatherLookup.Parse(JsonSerializer.Deserialize<JsonElement>("""
            {"success":false,"city":"invalid","latitude":0,"longitude":0}
            """)).Count == 0, "failed IP response ignored");
        catalog.Configure(item, item.State with { Cities = [], Enabled = true });
        await catalog.Refresh(item);
        Require(item.Request == null && item.Error == null && item.State.View == null && item.Next == default, "empty list pauses refresh");
        catalog.Configure(item, item.State with { Cities = [places[1], places[0]], Enabled = false, ForecastDays = 14 });
        catalog = new PluginCatalog(root.FullName, exe);
        catalog.Load();
        item = catalog.All.Single();
        Require(item.State.ForecastDays == 14 && item.Cities.SequenceEqual(places.AsEnumerable().Reverse()), "primary city order survives restart");
        var current = Version.Parse(m.Version);
        var next = m with { Version = $"{current.Major}.{current.Minor + 1}.0" };
        try
        {
            await catalog.Install(PluginPackage.Read(Repack(pkg, next, "while(true) {}")), item);
            throw new Exception("Bad script accepted");
        }
        catch (InvalidDataException) { }
        Require(catalog.All.Single() == item, "bad upgrade preserves old installation");
        await catalog.Install(PluginPackage.Read(Repack(pkg, next, pkg.Script)), item, fromMarket: true);
        item = catalog.All.Single();
        Require(!item.State.Enabled && item.State.FromMarket && item.Info.Version == next.Version, "market upgrade preserves disabled state");
        Require(item.State.ForecastDays == 14 && item.Cities[0] == places[1], "upgrade retains custom primary city");
        if (args.Contains("--live"))
        {
            var matches = await WeatherLookup.Find("Tokyo", CancellationToken.None);
            var tokyo = matches.First(c => c.Latitude is > 35 and < 36 && c.Longitude is > 139 and < 140);
            catalog.Configure(item, item.State with { Cities = [tokyo], Enabled = true });
            while (item.Request != null) await Task.Delay(100);
            if (item.Error != null) await catalog.Refresh(item);
            Require(WeatherCard.From(item)?.Days.Length == 14, "live 14 day forecast");
            Require(item.State.View?.Title.Contains(tokyo.Name) == true, "live custom city forecast " + item.Error);
        }
        catalog.Configure(item, item.State with { Enabled = true });
        catalog.Remove(item);
        Require(!catalog.All.Any() && !root.EnumerateFileSystemInfos().Any(), "uninstall during request");
        root.Delete();
    }
}
