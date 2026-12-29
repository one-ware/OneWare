using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OneWare.Vcd.Parser.Data;
using Xunit;

namespace OneWare.Vcd.Parser.UnitTests;

internal static class SignalAssert
{
    public static string GetAssetPath(string assetName)
    {
        return Path.Combine(AppContext.BaseDirectory, "Assets", assetName);
    }

    /// <summary>
    ///     Reads a file with the values of all signals.
    /// </summary>
    public static async Task<VcdFile> LoadAsync(string path)
    {
        var reader = WaveformReader.Open(path);
        var file = reader.ReadDefinition();
        await reader.ReadSignalsAsync(null, 1, false, CancellationToken.None);
        await reader.LoadSignalsAsync(file.Definition.SignalRegister.Values, CancellationToken.None);
        return file;
    }

    /// <summary>
    ///     Returns all signals by their full name in lower case and without the range.
    /// </summary>
    public static Dictionary<string, IVcdSignal> GetSignalsByPath(VcdFile file)
    {
        var result = new Dictionary<string, IVcdSignal>();
        Add(file.Definition, "");
        return result;

        void Add(IScopeHolder holder, string prefix)
        {
            foreach (var signal in holder.Signals)
                result[prefix + signal.Name.Split('[')[0].ToLowerInvariant()] = signal;
            foreach (var scope in holder.Scopes)
                Add(scope, $"{prefix}{scope.Name.Split(' ').Last().ToLowerInvariant()}/");
        }
    }

    /// <summary>
    ///     Returns times and values as text. Only the last value of each time is included, and only if it is different.
    /// </summary>
    public static List<string> GetChanges(IVcdSignal signal)
    {
        var result = new List<(long time, string value)>();
        for (var i = 0; signal.GetChangeTimeFromIndex(i) is var time and < long.MaxValue; i++)
        {
            if (result.Count > 0 && result[^1].time == time) result.RemoveAt(result.Count - 1);
            var value = Format(signal.GetValueFromIndex(i));
            if (result.Count == 0 || result[^1].value != value) result.Add((time, value));
        }

        return result.Select(x => $"{x.time}={x.value}").ToList();
    }

    public static string Format(object? value)
    {
        return value switch
        {
            StdLogic logic => ToChar(logic).ToString(),
            StdLogic[] logic => string.Concat(logic.Select(ToChar)),
            // VCD files do not contain all digits
            double number => number.ToString("G6", CultureInfo.InvariantCulture),
            _ => value?.ToString() ?? "null"
        };
    }

    /// <summary>
    ///     Checks that all signals of <paramref name="expected" /> are in <paramref name="actual" />, with the same changes.
    /// </summary>
    public static void ContainsSignals(Dictionary<string, IVcdSignal> expected, Dictionary<string, IVcdSignal> actual)
    {
        Assert.NotEmpty(expected);
        foreach (var (path, signal) in expected)
        {
            Assert.True(actual.TryGetValue(path, out var other), $"{path} is missing");
            Assert.Equal(signal.BitWidth, other.BitWidth);
            Assert.True(GetChanges(signal).SequenceEqual(GetChanges(other)), $"{path} has other values");
        }
    }

    private static char ToChar(StdLogic logic)
    {
        return "UX01ZWLH-"[(int)logic];
    }
}
