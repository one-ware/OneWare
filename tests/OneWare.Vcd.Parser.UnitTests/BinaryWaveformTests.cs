using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OneWare.Vcd.Parser.Data;
using Xunit;

namespace OneWare.Vcd.Parser.UnitTests;

/// <summary>
///     Compares FST and GHW files with VCD files of the same simulation. The types.* files are written by GHDL for
///     types.vhd, the other FST files by vcd2fst with different compressions.
/// </summary>
public class BinaryWaveformTests
{
    private static async Task<Dictionary<string, IVcdSignal>> LoadAsync(string assetName)
    {
        return SignalAssert.GetSignalsByPath(await SignalAssert.LoadAsync(SignalAssert.GetAssetPath(assetName)));
    }

    [Theory]
    [InlineData("GHDL.vcd", "GHDL_lz4.fst")]
    [InlineData("GHDL.vcd", "GHDL_fastlz.fst")]
    [InlineData("GHDL.vcd", "GHDL_zlib_gzip.fst")]
    [InlineData("many_signals.vcd", "many_signals.fst")]
    [InlineData("types.vcd", "types.ghw")]
    public async Task HasTheSameValuesAsVcd(string vcd, string other)
    {
        SignalAssert.ContainsSignals(await LoadAsync(vcd), await LoadAsync(other));
    }

    [Fact]
    public async Task Fst_FromGhdl()
    {
        // GHDL writes no scope for the top level, and integers with only one bit
        var expected = (await LoadAsync("types.vcd"))
            .Where(x => x.Value.Type != VcdLineType.Integer)
            .ToDictionary(x => x.Key["types_tb/".Length..], x => x.Value);
        var actual = await LoadAsync("types.fst");

        SignalAssert.ContainsSignals(expected, actual);
        Assert.Equal(["0=idle", "5000000=run", "10000000=done"], SignalAssert.GetChanges(actual["state"]).Take(3));
    }

    [Fact]
    public async Task Fst_LoadsValuesOnDemand()
    {
        var reader = WaveformReader.Open(SignalAssert.GetAssetPath("GHDL_lz4.fst"));
        var signals = SignalAssert.GetSignalsByPath(reader.ReadDefinition()).Values.ToArray();
        await reader.ReadSignalsAsync(null, 1, false, CancellationToken.None);

        Assert.Equal(1000079333000, await reader.FindLastTimeAsync());
        Assert.All(signals, x => Assert.Equal(long.MaxValue, x.GetChangeTimeFromIndex(0)));

        await reader.LoadSignalsAsync([signals[0]], CancellationToken.None);
        var changes = SignalAssert.GetChanges(signals[0]);
        await reader.LoadSignalsAsync([signals[0]], CancellationToken.None);

        Assert.NotEmpty(changes);
        Assert.Equal(changes, SignalAssert.GetChanges(signals[0]));
        Assert.Equal(long.MaxValue, signals[1].GetChangeTimeFromIndex(0));
    }

    [Fact]
    public async Task Ghw_TypesThatVcdDoesNotSupport()
    {
        var signals = await LoadAsync("types.ghw");

        AssertChanges("types_tb/state", "0=idle", "5000000=run", "10000000=done");
        AssertChanges("types_tb/ch", "0='a'", "5000000='B'");
        AssertChanges("types_tb/rec/rec.valid", "0=0", "5000000=1");
        AssertChanges("types_tb/rec/rec.data", "0=0000000", "5000000=0000011");
        AssertChanges("types_tb/mem/mem(1)", "0=0000", "5000000=0001", "20000000=0100");
        AssertChanges("types_tb/recs/recs(1)/recs(1).valid", "0=U", "5000000=H");
        AssertChanges("types_tb/ur/ur.a", "0=UUU", "5000000=1X0");
        AssertChanges("types_tb/ua/ua(0)", "0=UUUUU", "10000000=00010");
        AssertChanges("types_tb/rec/rec.cnt", $"0={ToBits(-5, 32)}", $"5000000={ToBits(-1000, 32)}");
        AssertChanges("types_tb/t", $"0={ToBits(0, 64)}", $"5000000={ToBits(1_000_000_000, 64)}");
        return;

        void AssertChanges(string path, params string[] expected)
        {
            Assert.Equal(expected, SignalAssert.GetChanges(signals[path]).Take(expected.Length));
        }

        static string ToBits(long value, int bitWidth)
        {
            return Convert.ToString(value, 2).PadLeft(64, '0')[^bitWidth..];
        }
    }

    [Fact]
    public async Task Ghw_RecordsAndArraysAreSignals()
    {
        var file = await SignalAssert.LoadAsync(SignalAssert.GetAssetPath("types.ghw"));
        var signals = SignalAssert.GetSignalsByPath(file);

        var record = Assert.IsType<VcdCompositeSignal>(signals["types_tb/rec"]);
        Assert.False(record.IsArray);
        Assert.Equal(["valid", "data[6:0]", "cnt"], record.Elements.Select(x => x.Label));
        Assert.Same(signals["types_tb/rec/rec.valid"], record.Elements[0].Signal);
        Assert.Same(record, file.Definition.SignalRegister["types_tb/rec"]);

        var memory = Assert.IsType<VcdCompositeSignal>(signals["types_tb/mem"]);
        Assert.True(memory.IsArray);
        Assert.Equal(["(0)", "(1)", "(2)"], memory.Elements.Select(x => x.Label));

        // Records inside of an array
        var records = Assert.IsType<VcdCompositeSignal>(signals["types_tb/recs"]);
        Assert.All(records.Elements, x => Assert.IsType<VcdCompositeSignal>(x.Signal));

        foreach (var composite in signals.Values.OfType<VcdCompositeSignal>())
        {
            var times = GetTimes(composite);
            Assert.Equal(composite.Elements.SelectMany(x => GetTimes(x.Signal)).Distinct().Order(), times);
            Assert.Equal(-1, composite.FindIndex(-1));
            for (var i = 0; i < times.Count; i++) Assert.Equal(i, composite.FindIndex(times[i]));
        }

        return;

        static List<long> GetTimes(IVcdSignal signal)
        {
            var result = new List<long>();
            for (var i = 0; signal.GetChangeTimeFromIndex(i) is var time and < long.MaxValue; i++)
                if (result.Count == 0 || result[^1] != time)
                    result.Add(time);
            return result;
        }
    }

    [Fact]
    public async Task Ghw_PhysicalTypesHaveUnits()
    {
        var signals = await LoadAsync("types.ghw");

        var units = Assert.IsAssignableFrom<VcdSignalBase>(signals["types_tb/t"]).Units;
        Assert.Contains(new VcdUnit("ns", 1_000_000), units);
        Assert.Empty(Assert.IsAssignableFrom<VcdSignalBase>(signals["types_tb/i"]).Units);
    }

    [Fact]
    public async Task Ghw_PortsKeepTheirName()
    {
        var file = await SignalAssert.LoadAsync(SignalAssert.GetAssetPath("types.ghw"));
        var port = SignalAssert.GetSignalsByPath(file)["types_tb/g(1)/u/d"];

        Assert.Equal("d[3:0]", port.Name);
        Assert.Same(port, file.Definition.SignalRegister[port.Id]);
    }

    [Theory]
    [InlineData("types.vcd", "types.fst")]
    [InlineData("types.fst", "types.vcd")]
    [InlineData("types.ghw", "types.vcd")]
    public async Task FormatIsDetectedByContent(string assetName, string otherName)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, otherName);
            File.Copy(SignalAssert.GetAssetPath(assetName), path);
            SignalAssert.ContainsSignals(await LoadAsync(assetName),
                SignalAssert.GetSignalsByPath(await SignalAssert.LoadAsync(path)));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData("types.ghw")]
    [InlineData("types.fst")]
    [InlineData("GHDL_fastlz.fst")]
    [InlineData("GHDL_lz4.fst")]
    public async Task DamagedFiles_ThrowInvalidDataException(string assetName)
    {
        var content = await File.ReadAllBytesAsync(SignalAssert.GetAssetPath(assetName),
            TestContext.Current.CancellationToken);
        var random = new Random(1);
        var path = Path.GetTempFileName();
        try
        {
            for (var i = 0; i < 300; i++)
            {
                // The end of GHW files is only a directory that is not needed
                var damaged = i % 3 == 0 ? content[..random.Next(20, content.Length - 100)] : content.ToArray();
                if (i % 3 != 0)
                    for (var j = 0; j < i % 3 * 2; j++)
                        damaged[random.Next(20, damaged.Length)] = (byte)random.Next(256);
                await File.WriteAllBytesAsync(path, damaged, TestContext.Current.CancellationToken);

                // Some damages only lead to other values
                var exception = await Record.ExceptionAsync(() =>
                    SignalAssert.LoadAsync(path).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
                if (exception != null) Assert.IsType<InvalidDataException>(exception);
                else Assert.False(i % 3 == 0, $"Missing data was not detected ({damaged.Length} bytes)");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Ghw_KeepsValuesBeforeTheDamage()
    {
        var content = await File.ReadAllBytesAsync(SignalAssert.GetAssetPath("types.ghw"),
            TestContext.Current.CancellationToken);
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, content[..^500], TestContext.Current.CancellationToken);
            var reader = WaveformReader.Open(path);
            var file = reader.ReadDefinition();
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                reader.ReadSignalsAsync(null, 1, false, CancellationToken.None));

            Assert.InRange(file.Definition.ChangeTimes.Count, 10, 40);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
