using System.Text.Json;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using OneWare.Core.ViewModels.DockViews;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.Core.Services;

public class BackupService
{
    public const string KeyBackupServiceEnable = "BackupService_Enable";
    public const string KeyBackupServiceInterval = "BackupService_Interval";

    private readonly string _backupFolder;
    private readonly string _backupRegistryFile;
    private readonly ILogger _logger;

    private readonly IMainDockService _mainDockService;
    private readonly ISettingsService _settingsService;
    private readonly IWindowService _windowService;

    private static readonly TimeSpan MaxBackupAge = TimeSpan.FromDays(30);

    private List<BackupFile> _backups = new();

    // Backups of a previous session that did not close cleanly. They are kept until their file is opened again.
    private readonly HashSet<BackupFile> _recovered = new();

    private DispatcherTimer? _timer;

    public BackupService(IPaths paths, IMainDockService mainDockService, ISettingsService settingsService,
        ILogger logger, IWindowService windowService, IApplicationStateService applicationStateService)
    {
        _mainDockService = mainDockService;
        _logger = logger;
        _windowService = windowService;
        _settingsService = settingsService;

        _backupFolder = Path.Combine(paths.AppDataDirectory, "Backups");
        _backupRegistryFile = Path.Combine(_backupFolder, "BackupRegistry.json");

        applicationStateService.RegisterShutdownAction(CleanUp);
    }

    public void Init()
    {
        LoadAutoSaveFile();
        _settingsService.GetSettingObservable<int>(KeyBackupServiceInterval).Subscribe(SetupTimer);
    }

    private void SetupTimer(int seconds)
    {
        _timer?.Stop();
        _timer = new DispatcherTimer(new TimeSpan(0, 0, seconds), DispatcherPriority.Normal, TimerCallback);
        _timer.Start();
    }

    private void TimerCallback(object? sender, EventArgs args)
    {
        if (_settingsService.GetSettingValue<bool>(KeyBackupServiceEnable)) Save();
    }

    public void LoadAutoSaveFile()
    {
        if (File.Exists(_backupRegistryFile))
            try
            {
                using var stream = File.OpenRead(_backupRegistryFile);
                var backups = JsonSerializer.Deserialize<BackupFile[]>(stream);

                if (backups != null)
                    _backups = backups.Where(x => File.Exists(x.BackupPath) &&
                                                  DateTime.Now - x.SaveTime < MaxBackupAge).ToList();
                _recovered.UnionWith(_backups);
            }
            catch (Exception e)
            {
                ContainerLocator.Container.Resolve<ILogger>()?.Warning("Loading BackupRegistry failed", e);
            }
    }

    private void SaveAutoSaveFile()
    {
        try
        {
            if (!Directory.Exists(_backupFolder)) Directory.CreateDirectory(_backupFolder);
            using var stream = File.OpenWrite(_backupRegistryFile);
            stream.SetLength(0);
            JsonSerializer.Serialize(stream, _backups.ToArray(), new JsonSerializerOptions
            {
                WriteIndented = true
            });
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>()?.Error("Saving BackupRegistry failed", e);
        }
    }

    private void RemoveBackup(BackupFile backup)
    {
        try
        {
            _backups.Remove(backup);
            _recovered.Remove(backup);
            if (File.Exists(backup.BackupPath)) File.Delete(backup.BackupPath);
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }
    }

    private void Save()
    {
        var closedFiles =
            _backups.Where(x => !_recovered.Contains(x) && !_mainDockService.OpenFiles.Any(b => b.Key.EqualPaths(x.RealPath)));

        foreach (var closedFile in closedFiles.ToList()) RemoveBackup(closedFile);

        Directory.CreateDirectory(_backupFolder);

        foreach (var doc in _mainDockService.OpenFiles)
            if (doc.Value is EditViewModel { IsDirty: true } evm)
                try
                {
                    var backup = _backups.FirstOrDefault(x => x.RealPath.EqualPaths(doc.Key));

                    if (backup == null)
                    {
                        backup = new BackupFile(doc.Key, Path.Combine(_backupFolder,
                            Path.Combine(_backupFolder,
                                Path.GetFileName(doc.Key)).CheckNameFile()), DateTime.Now);
                        _backups.Add(backup);
                    }

                    if (!_backups.Contains(backup)) _backups.Add(backup);

                    PlatformHelper.WriteTextFile(backup.BackupPath, evm.CurrentDocument.Text);
                    backup.SaveTime = DateTime.Now;
                    _recovered.Remove(backup);
                }
                catch (Exception e)
                {
                    ContainerLocator.Container.Resolve<ILogger>()
                        ?.Error($"Backup failed for {doc.Value.Title}:\n{e.Message}", e);
                }

        SaveAutoSaveFile();
    }

    public void CleanUp()
    {
        foreach (var backup in _backups.Where(x => !_recovered.Contains(x)).ToArray()) RemoveBackup(backup);

        try
        {
            if (_backups.Count == 0 && Directory.Exists(_backupFolder))
                Directory.Delete(_backupFolder, true);
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }

        if (_backups.Count > 0) SaveAutoSaveFile();
    }

    /// <summary>
    ///     ONLY CALL AFTER FILES LOADED!
    /// </summary>
    public async Task SearchForBackupAsync(string fullPath)
    {
        foreach (var backup in _backups.ToArray())
            if (backup.RealPath.EqualPaths(fullPath))
            {
                var lastSaveTime = File.Exists(fullPath) ? File.GetLastWriteTime(fullPath) : DateTime.MinValue;
                if (backup.SaveTime > lastSaveTime)
                {
                    var dockable = await _mainDockService.OpenFileAsync(fullPath);

                    if (dockable is not EditViewModel evm) continue;

                    var fileName = Path.GetFileName(fullPath);
                    var result = await _windowService.ShowYesNoAsync("Warning",
                        $"There is a more recent version of {fileName} stored in backups! Do you  want to restore it?",
                        MessageBoxIcon.Warning, _mainDockService.GetWindowOwner(dockable));

                    if (result == MessageBoxStatus.Yes)
                        try
                        {
                            //Restoration
                            var backupText = await File.ReadAllTextAsync(backup.BackupPath);

                            evm.CurrentDocument.Text = backupText;

                            _logger.Log("File " + fileName + " restored from backup!", true, Brushes.Green);
                        }
                        catch (Exception e)
                        {
                            _logger.Error(
                                "Restoring file " + fileName +
                                " failed! More information can be found in the program log", e, true, true);
                            return;
                        }

                    RemoveBackup(backup);
                    SaveAutoSaveFile();
                }
                else if (_recovered.Contains(backup))
                {
                    // The file was saved after the backup
                    RemoveBackup(backup);
                    SaveAutoSaveFile();
                }

                break;
            }
    }
}

public class BackupFile
{
    public BackupFile(string realPath, string backupPath, DateTime saveTime)
    {
        RealPath = realPath;
        BackupPath = backupPath;
        SaveTime = saveTime;
    }

    public string RealPath { get; }

    public string BackupPath { get; }

    public DateTime SaveTime { get; set; }
}
