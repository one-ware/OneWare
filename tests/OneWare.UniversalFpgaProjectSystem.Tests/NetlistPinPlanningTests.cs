using System.Collections.Generic;
using System.Linq;
using OneWare.OssCadSuiteIntegration.Yosys;
using OneWare.UniversalFpgaProjectSystem.Fpga;
using OneWare.UniversalFpgaProjectSystem.Models;
using Xunit;

namespace OneWare.UniversalFpgaProjectSystem.Tests;

public class NetlistPinPlanningTests
{
    private const string Netlist = """
        {
          "creator": "Yosys",
          "modules": {
            "uart": {
              "attributes": { },
              "ports": { "tx": { "direction": "output", "bits": [ 2 ] } }
            },
            "femtosoc": {
              "attributes": { "top": "00000000000000000000000000000001" },
              "ports": {
                "pclk": { "direction": "input", "bits": [ 2 ] },
                "TXD": { "direction": "output", "bits": [ 3 ] },
                "LEDS": { "direction": "output", "bits": [ 4, 5, 6, 7 ] },
                "D": { "direction": "inout", "offset": 4, "bits": [ 8, 9 ] },
                "HI": { "direction": "output", "offset": 3, "bits": [ 10 ] }
              }
            }
          }
        }
        """;

    [Fact]
    public void ParsesPortsOfTopModule()
    {
        var nodes = YosysNetlistParser.ParseTopPorts(Netlist);

        Assert.Equal(
            ["pclk", "TXD", "LEDS[0]", "LEDS[1]", "LEDS[2]", "LEDS[3]", "D[4]", "D[5]", "HI[3]"],
            nodes.Select(x => x.Name));
        Assert.Equal("inout", nodes.Single(x => x.Name == "D[4]").Direction);
        Assert.Equal("input", nodes[0].Direction);
    }

    [Fact]
    public void FallsBackToNamedModuleWithoutTopAttribute()
    {
        var json = Netlist.Replace("\"top\": \"00000000000000000000000000000001\"", "");

        Assert.Equal(["tx"], YosysNetlistParser.ParseTopPorts(json, "uart").Select(x => x.Name));
        Assert.Equal(["tx"], YosysNetlistParser.ParseTopPorts(json).Select(x => x.Name));
    }

    [Fact]
    public void ReplaceNodesKeepsConnectionsOfRemainingSignals()
    {
        var model = new FpgaModel(new TestFpga("P1", "P2", "P3"));
        model.AddNode(new FpgaNode("clk", "input"));
        model.AddNode(new FpgaNode("led", "output"));

        model.Connect(model.PinModels["P1"], model.NodeModels["clk"]);
        model.Connect(model.PinModels["P2"], model.NodeModels["led"]);

        var disconnected = false;
        model.NodeDisconnected += (_, _) => disconnected = true;

        model.ReplaceNodes([new FpgaNode("clk", "input"), new FpgaNode("uart_tx", "output")]);

        Assert.Equal(["clk", "uart_tx"], model.VisibleNodeModels.Select(x => x.Node.Name));
        Assert.Same(model.NodeModels["clk"], model.PinModels["P1"].ConnectedNode);
        Assert.Same(model.PinModels["P1"], model.NodeModels["clk"].ConnectedPin);
        Assert.Null(model.PinModels["P2"].ConnectedNode);
        Assert.Null(model.NodeModels["uart_tx"].ConnectedPin);
        Assert.True(disconnected);
    }

    private sealed class TestFpga(params string[] pins) : IFpga
    {
        public string Name => "Test";
        public IList<HardwarePin> Pins { get; } = pins.Select(x => new HardwarePin(x, null)).ToList();
        public IList<HardwareInterface> Interfaces { get; } = [];
        public IReadOnlyDictionary<string, string> Properties { get; } = new Dictionary<string, string>();
    }
}
