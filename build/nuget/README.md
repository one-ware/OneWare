## OneWare Studio packages

This package is part of [OneWare Studio](https://one-ware.com/studio), an open source IDE for electronics development
with support for FPGA projects, HDL languages, simulation and embedded software.

Plugins for OneWare Studio use these packages to work with its built-in modules. The packages have the same version as
the OneWare Studio release they belong to. A plugin runs on that release and on all later releases of the same year.

| Package | Content |
| --- | --- |
| [OneWare.Plugin.Sdk](https://www.nuget.org/packages/OneWare.Plugin.Sdk) | MSBuild SDK that sets up, runs and packs plugins |
| [OneWare.Essentials](https://www.nuget.org/packages/OneWare.Essentials) | Service interfaces, models, controls and the design system |
| [OneWare.UniversalFpgaProjectSystem](https://www.nuget.org/packages/OneWare.UniversalFpgaProjectSystem) | FPGA projects, boards, toolchains, loaders and simulators |
| [OneWare.OssCadSuiteIntegration](https://www.nuget.org/packages/OneWare.OssCadSuiteIntegration) | OSS CAD Suite: Yosys, openFPGALoader, Icarus Verilog and Verilator |
| [OneWare.ProjectSystem](https://www.nuget.org/packages/OneWare.ProjectSystem) | Base classes for project types |
| [OneWare.ToolEngine](https://www.nuget.org/packages/OneWare.ToolEngine) | Runs external tools with configurable strategies |
| [OneWare.Settings](https://www.nuget.org/packages/OneWare.Settings) | Settings service and settings pages |
| [OneWare.Output](https://www.nuget.org/packages/OneWare.Output) | Output panel |
| [OneWare.WaveFormViewer](https://www.nuget.org/packages/OneWare.WaveFormViewer) | Waveform control |
| [OneWare.Vcd.Viewer](https://www.nuget.org/packages/OneWare.Vcd.Viewer) | Viewer for VCD files |
| [OneWare.Vcd.Parser](https://www.nuget.org/packages/OneWare.Vcd.Parser) | Parser for VCD files, without a dependency on the IDE |
| [OneWare.CloudIntegration](https://www.nuget.org/packages/OneWare.CloudIntegration) | ONE WARE Cloud account and connection |

### Getting started

```
dotnet new install OneWare.Templates
dotnet new oneware.extension -o OneWare.MyExtension
```

- [Plugin development guide](https://github.com/one-ware/OneWare/blob/main/docs/PluginDevelopment.md)
- [Developer documentation](https://github.com/one-ware/OneWare/blob/main/docs/README.md)
- [Issues](https://github.com/one-ware/OneWare/issues)
