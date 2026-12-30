using System.Text.Json;
using OneWare.UniversalFpgaProjectSystem.Fpga;

namespace OneWare.OssCadSuiteIntegration.Yosys;

/// <summary>
/// Reads the top-level ports from a Yosys JSON netlist (<c>write_json</c>).
/// </summary>
public static class YosysNetlistParser
{
    /// <summary>
    /// Returns the ports of the top module, with vectors expanded to <c>name[i]</c> using the declared bit indices.
    /// The top module is the one marked with the <c>top</c> attribute, then the one named <paramref name="topName"/>,
    /// then the first module.
    /// </summary>
    public static List<FpgaNode> ParseTopPorts(string json, string? topName = null)
    {
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("modules", out var modules) ||
            modules.ValueKind != JsonValueKind.Object)
            return [];

        var moduleList = modules.EnumerateObject().ToList();
        if (moduleList.Count == 0) return [];

        var module = moduleList.FirstOrDefault(x => IsTopModule(x.Value));
        if (module.Value.ValueKind == JsonValueKind.Undefined && topName != null)
            module = moduleList.FirstOrDefault(x => x.Name == topName);
        if (module.Value.ValueKind == JsonValueKind.Undefined)
            module = moduleList[0];

        if (!module.Value.TryGetProperty("ports", out var ports) || ports.ValueKind != JsonValueKind.Object)
            return [];

        var nodes = new List<FpgaNode>();

        foreach (var port in ports.EnumerateObject())
        {
            var direction = port.Value.TryGetProperty("direction", out var dir) ? dir.GetString() ?? "" : "";
            var width = port.Value.TryGetProperty("bits", out var bits) && bits.ValueKind == JsonValueKind.Array
                ? bits.GetArrayLength()
                : 1;
            var offset = GetInt(port.Value, "offset");

            if (width <= 1 && offset == 0)
            {
                nodes.Add(new FpgaNode(port.Name, direction));
                continue;
            }

            for (var i = 0; i < width; i++)
                nodes.Add(new FpgaNode($"{port.Name}[{offset + i}]", direction));
        }

        return nodes;
    }

    private static bool IsTopModule(JsonElement module)
    {
        if (!module.TryGetProperty("attributes", out var attributes) ||
            attributes.ValueKind != JsonValueKind.Object ||
            !attributes.TryGetProperty("top", out var top))
            return false;

        return top.ValueKind switch
        {
            JsonValueKind.String => top.GetString()?.Contains('1') == true,
            JsonValueKind.Number => top.TryGetInt64(out var value) && value != 0,
            JsonValueKind.True => true,
            _ => false
        };
    }

    private static int GetInt(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return 0;

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out var number) => number,
            _ => 0
        };
    }
}
