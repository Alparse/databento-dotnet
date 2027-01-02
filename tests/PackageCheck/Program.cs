// Package check: proves that the packed Databento.Client NuGet package installs,
// loads its native library and decodes DBN files correctly on this machine.
//
// Without --network it needs no API key and no network. Exit code 0 means every check passed.
//
//   PackageCheck                           run the checks
//   PackageCheck --write-expected <file>   write this machine's decoded output to <file>
//   PackageCheck --network                 also call the Historical and Live APIs (needs DATABENTO_API_KEY)

using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Databento.Client.Builders;
using Databento.Client.Dbn;
using Databento.Client.Models;

var dataDir = Path.Combine(AppContext.BaseDirectory, "Data");
var writeExpectedTo = args.Length == 2 && args[0] == "--write-expected" ? args[1] : null;
var network = args.Contains("--network");
var failures = new List<string>();
var passed = 0;

var clientAssembly = typeof(DbnFileReader).Assembly;
Console.WriteLine($"Databento.Client {clientAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}");
Console.WriteLine($"Loaded from      {clientAssembly.Location}");
Console.WriteLine($"Runtime          {RuntimeInformation.FrameworkDescription} on {RuntimeInformation.RuntimeIdentifier}");
Console.WriteLine($"OS               {RuntimeInformation.OSDescription}");
Console.WriteLine();

// 1. Decode every sample file and build a text summary of what came out.
var files = Directory.GetFiles(dataDir, "*.dbn*").OrderBy(Path.GetFileName, StringComparer.Ordinal).ToList();
var actual = new StringBuilder();
var decoded = new Dictionary<string, List<Record>>();

Check("Sample files are present", () => Require(files.Count >= 10, $"found {files.Count} sample files in {dataDir}"));

foreach (var file in files)
{
    var name = Path.GetFileName(file);
    await CheckAsync($"Decode {name}", async () =>
    {
        await using var reader = new DbnFileReader(file);
        var metadata = reader.GetMetadata();
        var records = new List<Record>();
        await foreach (var record in reader.ReadRecordsAsync())
            records.Add(record);

        Require(records.Count > 0, "no records decoded");
        Require(!records.Any(r => r is UnknownRecord), "a record decoded as UnknownRecord");
        decoded[name] = records;

        actual.Append("## ").Append(name).Append('\n');
        actual.Append("metadata ").Append(JsonSerializer.Serialize(metadata)).Append('\n');
        foreach (var record in records)
            actual.Append(record.GetType().Name).Append(' ').Append(JsonSerializer.Serialize(record, record.GetType())).Append('\n');
    });
}

// 2. Values read by hand from the raw bytes of the uncompressed files,
//    so these do not depend on any earlier output of this library.
Check("Trades decode to the values in the raw file", () =>
{
    var trades = Records<TradeMessage>("test_data.trades.dbn");
    Require(trades.Count == 2, $"expected 2 trades, got {trades.Count}");
    Equal(5482u, trades[0].InstrumentId, "instrument id");
    Equal((ushort)1, trades[0].PublisherId, "publisher id");
    Equal(1609160400098821953L, trades[0].TimestampNs, "event time");
    Equal(3720250000000L, trades[0].Price, "price");
    Equal(5u, trades[0].Size, "size");
    Equal(1170380u, trades[0].Sequence, "sequence");
    Equal(21u, trades[1].Size, "second trade size");
    Equal(1170414u, trades[1].Sequence, "second trade sequence");
});

Check("Order book messages decode to the values in the raw file", () =>
{
    var orders = Records<MboMessage>("test_data.mbo.dbn");
    Require(orders.Count == 2, $"expected 2 order messages, got {orders.Count}");
    Equal(647784973705UL, orders[0].OrderId, "order id");
    Equal(3722750000000L, orders[0].Price, "price");
    Equal(1u, orders[0].Size, "size");
    Equal(1170352u, orders[0].Sequence, "sequence");
    Equal(647784973631UL, orders[1].OrderId, "second order id");
    Equal(3723000000000L, orders[1].Price, "second price");
});

// 3. The same trades must come out of the compressed and older-version files.
Check("Compressed and older-version trade files match the plain file", () =>
{
    var plain = Records<TradeMessage>("test_data.trades.dbn");
    foreach (var other in new[] { "test_data.trades.v1.dbn.zst", "test_data.trades.v3.dbn.zst" })
    {
        var trades = Records<TradeMessage>(other);
        Require(trades.Count == plain.Count, $"{other}: {trades.Count} records, plain file has {plain.Count}");
        for (var i = 0; i < plain.Count; i++)
        {
            Equal(plain[i].Price, trades[i].Price, $"{other} price #{i}");
            Equal(plain[i].Size, trades[i].Size, $"{other} size #{i}");
            Equal(plain[i].Sequence, trades[i].Sequence, $"{other} sequence #{i}");
            Equal(plain[i].TimestampNs, trades[i].TimestampNs, $"{other} event time #{i}");
        }
    }
});

// 4. Errors from native code must arrive as ordinary .NET exceptions.
Check("A file that is not DBN is rejected with an exception", () =>
{
    var bogus = Path.Combine(Path.GetTempPath(), $"package-check-{Guid.NewGuid():N}.dbn");
    File.WriteAllText(bogus, "this is not a DBN file, it only has the right extension");
    var threw = false;
    try
    {
        using var reader = new DbnFileReader(bogus);
        reader.GetMetadata();
    }
    catch (Exception)
    {
        threw = true;
    }
    finally
    {
        File.Delete(bogus);
    }
    Require(threw, "no exception was thrown");
});

// 5. Everything decoded must match the recorded output, on every platform and framework.
if (writeExpectedTo != null)
{
    File.WriteAllText(writeExpectedTo, actual.ToString());
    Console.WriteLine($"\nWrote {writeExpectedTo}");
}
else
{
    Check("All decoded records match Data/expected.txt", () =>
    {
        var expectedLines = File.ReadAllText(Path.Combine(dataDir, "expected.txt")).Replace("\r\n", "\n").Split('\n');
        var actualLines = actual.ToString().Split('\n');
        for (var i = 0; i < Math.Max(expectedLines.Length, actualLines.Length); i++)
        {
            var e = i < expectedLines.Length ? expectedLines[i] : "(nothing)";
            var a = i < actualLines.Length ? actualLines[i] : "(nothing)";
            if (e != a)
                throw new InvalidOperationException($"line {i + 1} differs\n      expected: {e}\n      actual:   {a}");
        }
    });
}

// 6. Optional network checks (--network). These use DATABENTO_API_KEY and make three small
//    requests: one free metadata call, one minute of historical trades, and a live login.
if (network)
{
    var apiKey = Environment.GetEnvironmentVariable("DATABENTO_API_KEY");
    Console.WriteLine();
    Check("DATABENTO_API_KEY is set", () => Require(!string.IsNullOrWhiteSpace(apiKey), "the environment variable is empty or missing"));

    if (!string.IsNullOrWhiteSpace(apiKey))
    {
        await CheckAsync("Historical API: list schemas over HTTPS", async () =>
        {
            await using var client = new HistoricalClientBuilder().WithApiKey(apiKey).Build();
            var schemas = await client.ListSchemasAsync("EQUS.MINI");
            Require(schemas.Contains(Schema.Trades), $"EQUS.MINI schemas do not include trades ({schemas.Count} returned)");
        });

        await CheckAsync("Historical API: one minute of NVDA trades", async () =>
        {
            await using var client = new HistoricalClientBuilder().WithApiKey(apiKey).Build();
            var start = new DateTimeOffset(2025, 11, 11, 14, 30, 0, TimeSpan.Zero);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var trades = new List<TradeMessage>();
            await foreach (var record in client.GetRangeAsync("EQUS.MINI", Schema.Trades, new[] { "NVDA" }, start, start.AddMinutes(1)).WithCancellation(timeout.Token))
            {
                if (record is TradeMessage trade)
                    trades.Add(trade);
            }

            Require(trades.Count > 100, $"expected several hundred trades, got {trades.Count}");
            Equal(195185000000L, trades[0].Price, "first trade price");
            Equal(50u, trades[0].Size, "first trade size");
            Console.WriteLine($"        {trades.Count} trades");
        });

        await CheckAsync("Live API: connect, log in and subscribe", async () =>
        {
            await using var client = new LiveClientBuilder().WithApiKey(apiKey).Build();
            await client.SubscribeAsync(dataset: "EQUS.MINI", schema: Schema.Trades, symbols: new[] { "NVDA" });
            await client.StartAsync();

            // The gateway acknowledges a subscription whether or not the market is open.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var acknowledged = false;
            try
            {
                await foreach (var record in client.StreamAsync().WithCancellation(timeout.Token))
                {
                    if (record is ErrorMessage error)
                        throw new InvalidOperationException($"gateway error: {error}");
                    if (record is SystemMessage { Code: SystemCode.SubscriptionAck })
                    {
                        acknowledged = true;
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }

            Require(acknowledged, "no subscription acknowledgement within 30 seconds");
        });
    }
}

Console.WriteLine();
Console.WriteLine($"{passed} passed, {failures.Count} failed");
return failures.Count == 0 ? 0 : 1;

List<T> Records<T>(string name) where T : Record
{
    Require(decoded.ContainsKey(name), $"{name} was not decoded");
    var records = decoded[name];
    Require(records.All(r => r is T), $"{name}: expected only {typeof(T).Name}, got {string.Join(", ", records.Select(r => r.GetType().Name).Distinct())}");
    return records.Cast<T>().ToList();
}

void Check(string name, System.Action body)
{
    try
    {
        body();
        passed++;
        Console.WriteLine($"  PASS  {name}");
    }
    catch (Exception ex)
    {
        failures.Add(name);
        Console.WriteLine($"  FAIL  {name}\n      {ex.GetType().Name}: {ex.Message}");
    }
}

async Task CheckAsync(string name, Func<Task> body)
{
    try
    {
        await body();
        passed++;
        Console.WriteLine($"  PASS  {name}");
    }
    catch (Exception ex)
    {
        failures.Add(name);
        Console.WriteLine($"  FAIL  {name}\n      {ex.GetType().Name}: {ex.Message}");
    }
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static void Equal<T>(T expected, T actual, string what)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{what}: expected {expected}, got {actual}");
}
