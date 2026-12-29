# OneWare.Plugin.Sdk

MSBuild SDK for [OneWare Studio](https://github.com/one-ware/OneWare) plugins. It sets the project defaults, references
the OneWare assemblies in the right way, writes `oneware-plugin.json`, starts Studio with your plugin and creates the
release files.

`global.json` pins the OneWare version your plugin is built against. It is the only place with a version:

```json
{ "msbuild-sdks": { "OneWare.Plugin.Sdk": "2027.1.0" } }
```

`Directory.Build.props`:

```xml
<Project>
    <Import Project="OneWare.local.props" Condition="Exists('$(MSBuildThisFileDirectory)OneWare.local.props')"/>
    <Import Project="$(OneWareSourcePath)/src/OneWare.Plugin.Sdk/Sdk/Sdk.props" Condition="'$(OneWareSourcePath)' != ''"/>
    <Import Project="Sdk.props" Sdk="OneWare.Plugin.Sdk" Condition="'$(OneWareSourcePath)' == ''"/>
</Project>
```

`Directory.Build.targets`:

```xml
<Project>
    <Import Project="$(OneWareSourcePath)/src/OneWare.Plugin.Sdk/Sdk/Sdk.targets" Condition="'$(OneWareSourcePath)' != ''"/>
    <Import Project="Sdk.targets" Sdk="OneWare.Plugin.Sdk" Condition="'$(OneWareSourcePath)' == ''"/>
</Project>
```

The plugin project:

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <Version>1.0.0</Version>
        <EnableDynamicLoading>true</EnableDynamicLoading>
    </PropertyGroup>
    <ItemGroup>
        <OneWareReference Include="OneWare.UniversalFpgaProjectSystem"/>
    </ItemGroup>
</Project>
```

See the [plugin developer guide](https://github.com/one-ware/OneWare/blob/main/docs/PluginDevelopment.md) for source
mode, running, packaging and all options.
