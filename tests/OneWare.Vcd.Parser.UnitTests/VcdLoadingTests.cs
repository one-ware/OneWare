using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OneWare.Vcd.Parser.Data;
using Xunit;

namespace OneWare.Vcd.Parser.UnitTests;

public class VcdLoadingTests
{
    private const string Header = """
                                  $timescale 1 ns $end
                                  $scope module top $end
                                  $var wire 1 ! clk $end
                                  $var logic 4 " data [3:0] $end
                                  $var wire 5 # odd $end
                                  $var real 64 $ number $end
                                  $var string 1 % text $end
                                  $upscope $end
                                  $enddefinitions $end

                                  """;

    private static async Task<VcdFile> ParseAsync(string content, int threads = 1, int partSize = 1024)
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, content.ReplaceLineEndings("\n"));
            var file = VcdParser.ParseVcdDefinition(path);
            await VcdParser.ReadSignalsAsync(path, file, null, threads, false, partSize, CancellationToken.None);
            return file;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string GetChanges(VcdFile file, string id)
    {
        return string.Join(' ', SignalAssert.GetChanges(file.GetSignal(id)!));
    }

    [Theory]
    [InlineData("GHDL.vcd")]
    [InlineData("code_gen_tb.vcd")]
    [InlineData("tb_top_aurora.vcd")]
    [InlineData("waveform.vcd")]
    public async Task Threads_And_PartSize_DoNotChangeTheResult(string assetName)
    {
        var path = SignalAssert.GetAssetPath(assetName);
        var expected = SignalAssert.GetSignalsByPath(VcdParser.ParseVcd(path));

        // Parts of 7 bytes are smaller than most lines
        foreach (var (threads, partSize) in new[] { (1, 7), (1, 5000), (2, 5000), (4, 777), (8, 7), (8, 1 << 20) })
        {
            var file = VcdParser.ParseVcdDefinition(path);
            await VcdParser.ReadSignalsAsync(path, file, null, threads, false, partSize, CancellationToken.None);
            SignalAssert.ContainsSignals(expected, SignalAssert.GetSignalsByPath(file));
        }
    }

    [Fact]
    public async Task LowerCaseValues_AreExtendedToTheWidth()
    {
        var file = await ParseAsync(Header + "#0\nx!\nbx \"\nbz #\n#1\nz!\nb1x \"\nb101 #\n#2\n1!\nb1 \"\nbx01 #\n");

        Assert.Equal("0=X 1=Z 2=1", GetChanges(file, "!"));
        Assert.Equal("0=XXXX 1=001X 2=0001", GetChanges(file, "\""));
        Assert.Equal("0=ZZZZZ 1=00101 2=XXX01", GetChanges(file, "#"));
    }

    [Fact]
    public async Task RealAndText()
    {
        var file = await ParseAsync(Header + "#0\nr1.5 $\nsIDLE %\n#5\nr-2e3 $\nsRUN %\n#6\nrinf $\n");

        Assert.Equal([1.5, -2000d, double.PositiveInfinity],
            Enumerable.Range(0, 3).Select(x => (double)file.GetSignal("$")!.GetValueFromIndex(x)!));
        Assert.Equal("0=IDLE 5=RUN", GetChanges(file, "%"));
    }

    [Fact]
    public async Task ValuesBeforeFirstTime_BelongToTimeZero()
    {
        var file = await ParseAsync(Header + "$dumpall\nb101 \"\n$end\n#0\n1!\n#7\n0!\n");

        Assert.Equal([0, 7], file.Definition.ChangeTimes);
        Assert.Equal("0=0101", GetChanges(file, "\""));
        Assert.Equal("0=1 7=0", GetChanges(file, "!"));
    }

    [Fact]
    public async Task CommentsAndUnknownSignals_AreSkipped()
    {
        var file = await ParseAsync(Header + "#0\n0!\n$comment 1! #5 $end\n1unknown\nb11 ?\n#3\n1!\n");

        Assert.Equal("0=0 3=1", GetChanges(file, "!"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task MissingLineBreakAtTheEnd(int threads)
    {
        // The value is complete, but the time could be cut off
        Assert.Equal("0=0 3=1", GetChanges(await ParseAsync(Header + "#0\n0!\n#3\n1!", threads, 5), "!"));
        Assert.Equal([0, 30], (await ParseAsync(Header + "#0\n0!\n#30\n1!\n#4", threads, 5)).Definition.ChangeTimes);
    }

    [Fact]
    public async Task ScopeNameWithDollar_IsNotAKeyword()
    {
        // Written by Icarus Verilog for blocks without a name
        var file = await ParseAsync("$scope module top $end\n$scope begin $unm_blk_3 $end\n$var reg 1 ! a $end\n" +
                                    "$upscope $end\n$upscope $end\n$enddefinitions $end\n#0\n1!\n");

        Assert.Equal("top/$unm_blk_3/a", SignalAssert.GetSignalsByPath(file).Keys.Single());
        Assert.Equal("0=1", GetChanges(file, "!"));
    }

    [Fact]
    public async Task NonAsciiNames_DoNotMoveTheValues()
    {
        var file = await ParseAsync("$var wire 1 ! größe_äöü $end\n$enddefinitions $end\n#0\n1!\n#1\n0!\n");

        Assert.Equal("größe_äöü", file.GetSignal("!")!.Name);
        Assert.Equal("0=1 1=0", GetChanges(file, "!"));
    }

    [Fact]
    public async Task LongIds()
    {
        var file = await ParseAsync("$var wire 1 abcdefghi a $end\n$var wire 1 abcdefghij b $end\n" +
                                    "$var wire 1 ~~~~ c $end\n$enddefinitions $end\n#0\n1abcdefghi\n0abcdefghij\nz~~~~\n");

        Assert.Equal("0=1", GetChanges(file, "abcdefghi"));
        Assert.Equal("0=0", GetChanges(file, "abcdefghij"));
        Assert.Equal("0=Z", GetChanges(file, "~~~~"));
    }

    [Fact]
    public async Task Live_ReadsDataThatIsAddedLater()
    {
        var token = TestContext.Current.CancellationToken;
        var path = Path.GetTempFileName();
        try
        {
            await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(Header + "#0\n0!\n#1"), token);
            await stream.FlushAsync(token);

            var file = VcdParser.ParseVcdDefinition(path);
            var firstPart = new TaskCompletionSource();
            var loading = VcdParser.ReadSignalsAsync(path, file, new SyncProgress(() => firstPart.TrySetResult()), 1,
                true, CancellationToken.None);

            // The time is completed by the second part
            await firstPart.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            await stream.WriteAsync("0\n1!\n"u8.ToArray(), token);
            await stream.FlushAsync(token);
            await loading;

            Assert.Equal("0=0 10=1", GetChanges(file, "!"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Cancel_StopsLoading()
    {
        var path = SignalAssert.GetAssetPath("GHDL.vcd");
        foreach (var threads in new[] { 1, 4 })
        {
            using var cancellation = new CancellationTokenSource();
            var file = VcdParser.ParseVcdDefinition(path);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VcdParser.ReadSignalsAsync(path, file,
                new SyncProgress(cancellation.Cancel), threads, false, 1000, cancellation.Token));
            Assert.True(file.Definition.ChangeTimes.Count < 24004);
        }
    }

    [Fact]
    public async Task FindLastTime_SearchesBeforeLongValues()
    {
        using var stream = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(
            "#1\n0!\n#1234\n" + string.Concat(Enumerable.Repeat("0#\n", 5000)) + "#12"));

        Assert.Equal(1234, await VcdParser.TryFindLastTime(stream, 100));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(64)]
    [InlineData(3_000_001)]
    public void VectorSignal_KeepsValues(int bitWidth)
    {
        var random = new Random(1);
        var signal = new VcdVectorSignal([0, 1, 2, 3], VcdLineType.Reg, bitWidth, "!", "a");
        var values = Enumerable.Range(0, 4).Select(i =>
        {
            var value = Enumerable.Range(0, bitWidth).Select(_ => (StdLogic)random.Next(9)).ToArray();
            value[^1] = (StdLogic)i; // Never the same as the previous one
            return value;
        }).ToArray();

        for (var i = 0; i < values.Length; i++) signal.AddChange(i, values[i]);
        signal.AddChange(3, values[3]);
        Assert.Equal(long.MaxValue, signal.GetChangeTimeFromIndex(4));
        for (var i = 0; i < values.Length; i++) Assert.Equal(values[i], signal.GetValueFromOffset(i));

        signal.RemoveChangeAtIndex(1);
        Assert.Equal(values[0], signal.GetValueFromOffset(1));
        Assert.Equal(values[2], signal.GetValueFromOffset(2));
        Assert.Equal(-1, signal.FindIndex(-1));
    }

    private sealed class SyncProgress(Action report) : IProgress<int>
    {
        public void Report(int value)
        {
            report();
        }
    }
}
