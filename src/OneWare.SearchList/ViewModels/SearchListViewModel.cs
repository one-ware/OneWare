using System.Collections.ObjectModel;
using System.Reactive.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Core;
using DynamicData;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.SearchList.Helpers;
using OneWare.SearchList.Models;
using OneWare.Essentials.Helpers;
using DynamicData.Binding;
using AvaloniaEdit.Document;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Extensions;

namespace OneWare.SearchList.ViewModels;

public partial class SearchListViewModel : ExtendedTool
{
    public const string IconKey = "VsImageLib.Search16XMd";
    private const long MaxTextFileBytes = 2 * 1024 * 1024;

    private readonly IMainDockService _mainDockService;
    private readonly IProjectExplorerService _projectExplorerService;

    private (string, bool, bool, bool, int)? _completedSearch;
    private CancellationTokenSource? _lastCancellationToken;

    public SearchListViewModel(IMainDockService mainDockService, IProjectExplorerService projectExplorerService) :
        base(IconKey)
    {
        _mainDockService = mainDockService;
        _projectExplorerService = projectExplorerService;

        Title = "Find in files";
        Id = "Search";

        this.WhenAnyPropertyChanged(nameof(SearchString), nameof(CaseSensitive), nameof(WholeWord), nameof(UseRegex),
                nameof(SearchListFilterMode))
            .Throttle(TimeSpan.FromMilliseconds(50))
            .ObserveOn(UiScheduler.Instance)
            .Subscribe(_ => Search());
    }

    public string SearchString
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;

    public ObservableCollection<SearchResultModel> Items { get; } = new();

    public SearchResultModel? SelectedItem
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool IsLoading
    {
        get;
        set => SetProperty(ref field, value);
    }

    [DataMember]
    public bool IsReplaceVisible
    {
        get;
        set
        {
            SetProperty(ref field, value);
            Title = value ? "Replace" : "Find";
        }
    }

    [DataMember]
    public string ReplaceString
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;

    [DataMember]
    public bool CaseSensitive
    {
        get;
        set => SetProperty(ref field, value);
    }

    [DataMember]
    public bool WholeWord
    {
        get;
        set => SetProperty(ref field, value);
    }

    [DataMember]
    public bool UseRegex
    {
        get;
        set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ReplaceWatermark));
        }
    }

    public string ReplaceWatermark => UseRegex ? @"Replace... ($1 or \1 for capture groups)" : "Replace...";

    [DataMember]
    public int SearchListFilterMode
    {
        get;
        set => SetProperty(ref field, value);
    } = 1;

    // Everything the shown results depend on
    private (string, bool, bool, bool, int) SearchKey =>
        (SearchString, CaseSensitive, WholeWord, UseRegex, SearchListFilterMode);

    private void Search()
    {
        Items.Clear();
        _completedSearch = null;
        _lastCancellationToken?.Cancel();
        IsLoading = false;
        if (SearchString.Length < 3) return;
        _ = SearchAsync(SearchString);
    }

    private async Task SearchAsync(string searchText)
    {
        // An incomplete regex while typing simply shows no results
        if (BuildSearchRegex(searchText) is not { } regex) return;

        IsLoading = true;
        _lastCancellationToken = new CancellationTokenSource();
        var token = _lastCancellationToken.Token;
        var key = SearchKey;

        try
        {
            switch (SearchListFilterMode)
            {
                case 0:
                    foreach (var project in _projectExplorerService.Projects.ToArray())
                    {
                        await SearchProjectFilesAsync(project, regex, token);
                        if (token.IsCancellationRequested) return;
                    }
                    break;
                case 1 when _projectExplorerService.ActiveProject != null:
                    await SearchProjectFilesAsync(_projectExplorerService.ActiveProject, regex, token);
                    break;
                case 2 when _mainDockService.CurrentDocument is IEditor editor:
                    var results = await FindAllIndexesAsync(editor.FullPath, null, regex, token);
                    if (!token.IsCancellationRequested) Items.AddRange(results);
                    break;
            }

            if (!token.IsCancellationRequested) _completedSearch = key;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().Error($"Search failed: {e.Message}", e);
        }
        finally
        {
            // A newer search may be running already
            if (!token.IsCancellationRequested) IsLoading = false;
        }
    }

    private async Task SearchProjectFilesAsync(IProjectFolder folder, Regex regex, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested) return;

        var includeHidden = folder.Root.ShowHiddenFiles;
        var files = await Task.Run(() => folder.GetFiles("*", true, includeHidden)
            .Select(x => Path.Combine(folder.FullPath, x))
            .TakeWhile(_ => !cancel.IsCancellationRequested)
            .ToArray(), cancel);

        foreach (var fullPath in files)
        {
            if (await Task.Run(() => IsTooLarge(fullPath) || IsBinaryFile(fullPath), cancel)) continue;

            var results = await FindAllIndexesAsync(fullPath, folder.Root, regex, cancel);
            if (cancel.IsCancellationRequested) return;
            if (results.Count > 0) Items.AddRange(results);
        }
    }

    private static bool IsTooLarge(string fullPath)
    {
        try
        {
            return new FileInfo(fullPath).Length > MaxTextFileBytes;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsBinaryFile(string fullPath)
    {
        var extension = Path.GetExtension(fullPath);
        if (!string.IsNullOrEmpty(extension))
        {
            switch (extension.ToLowerInvariant())
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".gif":
                case ".bmp":
                case ".tiff":
                case ".ico":
                case ".svg":
                case ".webp":
                case ".mp3":
                case ".wav":
                case ".flac":
                case ".ogg":
                case ".mp4":
                case ".mkv":
                case ".mov":
                case ".avi":
                case ".wmv":
                case ".zip":
                case ".7z":
                case ".rar":
                case ".gz":
                case ".tar":
                case ".tgz":
                case ".pdf":
                case ".exe":
                case ".dll":
                case ".so":
                case ".dylib":
                case ".bin":
                case ".dat":
                case ".class":
                case ".jar":
                case ".pdb":
                case ".o":
                case ".obj":
                case ".a":
                case ".lib":
                case ".woff":
                case ".woff2":
                case ".ttf":
                case ".otf":
                    return true;
            }
        }

        try
        {
            using var stream = File.OpenRead(fullPath);
            var buffer = new byte[1024];
            var read = stream.Read(buffer, 0, buffer.Length);
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] == 0) return true;
            }
        }
        catch
        {
            return true;
        }

        return false;
    }

    /// <summary>
    ///     The editor that shows the file. Its text counts instead of the one on disk, because it may have unsaved
    ///     changes.
    /// </summary>
    private IEditor? GetOpenEditor(string fullPath)
    {
        return _mainDockService.OpenFiles.Values.OfType<IEditor>().FirstOrDefault(x =>
            x is { IsLoading: false, LoadingFailed: false } && x.FullPath.EqualPaths(fullPath));
    }

    private async Task<IList<SearchResultModel>> FindAllIndexesAsync(string fullPath, IProjectRoot? root,
        Regex regex, CancellationToken cancellationToken)
    {
        if (!File.Exists(fullPath)) return new List<SearchResultModel>();

        string text;
        try
        {
            text = GetOpenEditor(fullPath)?.CurrentDocument.Text ??
                   (await TextFile.ReadAsync(fullPath, cancellationToken)).Text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Locked or deleted in the meantime, the other files can still be searched
            return new List<SearchResultModel>();
        }

        return await Task.Run(() => SearchReplaceHelper.FindMatches(text, regex, cancellationToken)
            .Select(m => new SearchResultModel(m.Line.Trim(), m.Left, m.Match, m.Right, regex.ToString(),
                root, fullPath, m.LineNumber, m.StartOffset, m.Length))
            .ToList() as IList<SearchResultModel>, cancellationToken);
    }

    private Regex? BuildSearchRegex(string searchText)
    {
        return SearchReplaceHelper.TryBuildRegex(searchText, CaseSensitive, UseRegex, WholeWord);
    }

    public void OpenSelectedResult()
    {
        if (SelectedItem == null) return;
        _ = GoToSearchResultAsync(SelectedItem);
    }

    [RelayCommand]
    private async Task ReplaceSelectedAsync()
    {
        var result = SelectedItem;
        if (result == null) return;
        if (string.IsNullOrWhiteSpace(result.FilePath)) return;
        if (result.EndOffset <= result.StartOffset) return;
        if (IsBinaryFile(result.FilePath) || IsTooLarge(result.FilePath)) return;
        if (BuildSearchRegex(SearchString) is not { } regex) return;

        var replacement = ReplaceString ?? string.Empty;
        var useRegex = UseRegex;

        // null means the file changed since the search, so refresh the results instead of replacing stale offsets
        await ReplaceInFileAsync(result.FilePath, text => SearchReplaceHelper.ReplaceAt(text, regex,
            result.StartOffset, result.EndOffset - result.StartOffset, replacement, useRegex));
        Search();
    }

    private async Task ReplaceInFileAsync(string path, Func<string, string?> replace)
    {
        try
        {
            if (GetOpenEditor(path) is { } editor)
            {
                if (editor.IsReadOnly) return;

                var document = editor.CurrentDocument;
                var oldText = document.Text;
                if (replace(oldText) is not { } newText || newText == oldText) return;

                var wasDirty = editor.IsDirty;
                ReplaceChangedPart(document, oldText, newText);

                // Do not save changes the user has not saved yet
                if (!wasDirty) await editor.SaveAsync();
                return;
            }

            var content = await TextFile.ReadAsync(path);
            if (replace(content.Text) is { } replaced && replaced != content.Text)
                await TextFile.WriteAsync(path, replaced, content.Encoding);
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>()
                .Error($"Replacing in {Path.GetFileName(path)} failed: {e.Message}", e, true, true);
        }
    }

    // One undo step that keeps the caret and the folding outside of the changed part
    private static void ReplaceChangedPart(TextDocument document, string oldText, string newText)
    {
        var start = oldText.AsSpan().CommonPrefixLength(newText);
        var end = 0;
        var maxEnd = Math.Min(oldText.Length, newText.Length) - start;
        while (end < maxEnd && oldText[^(end + 1)] == newText[^(end + 1)]) end++;

        document.Replace(start, oldText.Length - start - end, newText.Substring(start, newText.Length - start - end));
    }

    [RelayCommand]
    private async Task ReplaceAllAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchString)) return;
        if (Items.Count == 0) return;
        // The list has to show exactly what will be replaced
        if (_completedSearch != SearchKey) return;
        if (BuildSearchRegex(SearchString) is not { } regex) return;

        var files = Items
            .Select(x => x.FilePath)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToList();

        if (files.Count == 0) return;

        var replacement = ReplaceString ?? string.Empty;
        var useRegex = UseRegex;

        foreach (var file in files)
        {
            if (file == null) continue;
            if (IsBinaryFile(file) || IsTooLarge(file)) continue;

            await ReplaceInFileAsync(file, text => SearchReplaceHelper.ReplaceAll(text, regex, replacement, useRegex));
        }

        Search();
    }

    private async Task GoToSearchResultAsync(SearchResultModel resultModel)
    {
        if (string.IsNullOrWhiteSpace(resultModel?.FilePath)) return;

        if (await _mainDockService.OpenFileAsync(resultModel.FilePath) is not IEditor evb) return;

        if (_mainDockService.GetWindowOwner(this) is IHostWindow)
            _mainDockService.CloseDockable(this);

        //JUMP TO LINE
        if (resultModel.Line > 0)
        {
            if (resultModel is { StartOffset: 0, EndOffset: 0 })
            {
                if (resultModel.Line <= evb.CurrentDocument.LineCount)
                {
                    var line = evb.CurrentDocument.GetLineByNumber(resultModel.Line);
                    evb.Select(line.Offset, line.EndOffset - line.Offset);
                }
            }
            else
            {
                evb.Select(resultModel.StartOffset, resultModel.EndOffset - resultModel.StartOffset);
            }
        }

        if (evb.Owner?.Owner is IRootDock { Window: { Host: Window win } }) win.Activate();
    }
}
