using System.Text.Json;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.PackageManager;
using OneWare.Essentials.Services;

namespace OneWare.PackageManager.Services;

public class PackageStateStore : IPackageStateStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        WriteIndented = true
    };

    private readonly ILogger _logger;
    private readonly string _databasePath;
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public PackageStateStore(IPaths paths, ILogger logger)
    {
        _logger = logger;
        _databasePath = Path.Combine(paths.PackagesDirectory,
            $"{paths.AppName.ToLower().Replace(" ", "")}-packages.json");
    }

    public async Task<IReadOnlyDictionary<string, InstalledPackage>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        var installed = new Dictionary<string, InstalledPackage>();

        try
        {
            if (!File.Exists(_databasePath)) return installed;

            await using var file = File.OpenRead(_databasePath);
            var installedPackages = await JsonSerializer.DeserializeAsync<InstalledPackage[]>(file, SerializerOptions,
                cancellationToken);

            if (installedPackages == null) return installed;

            foreach (var package in installedPackages)
                installed[package.Id] = package;
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }

        return installed;
    }

    public async Task SaveAsync(IEnumerable<InstalledPackage> installedPackages,
        CancellationToken cancellationToken = default)
    {
        // Several packages can be installed at the same time
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);

            // Replaced in one step, a crash must not leave a broken file that makes every package look uninstalled
            var temporaryPath = _databasePath + ".tmp";
            await using (var file = File.Create(temporaryPath))
                await JsonSerializer.SerializeAsync(file, installedPackages, SerializerOptions, cancellationToken);
            File.Move(temporaryPath, _databasePath, true);
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
