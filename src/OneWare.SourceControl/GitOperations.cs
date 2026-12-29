using LibGit2Sharp;

namespace OneWare.SourceControl;

/// <summary>Git operations shared by the UI and repository-level regression tests.</summary>
public static class GitOperations
{
    public static string GetCloneDirectoryName(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        var path = url.Trim().TrimEnd('/', '\\');
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri))
            path = uri.IsFile ? uri.LocalPath : uri.AbsolutePath.TrimEnd('/');
        var name = path[(path.LastIndexOfAny(new[] { '/', '\\', ':' }) + 1)..];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("The repository URL does not contain a valid folder name.", nameof(url));
        return name;
    }

    public static string GetRelativePath(Repository repository, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = repository.Info.WorkingDirectory;
        var relative = Path.GetRelativePath(root, Path.GetFullPath(path, root)).Replace('\\', '/');
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            throw new ArgumentException("The file is outside this repository.", nameof(path));
        return relative;
    }

    public static string GetRemoteBranchName(Branch branch)
    {
        if (!branch.IsRemote) throw new ArgumentException("Expected a remote branch.", nameof(branch));
        var prefix = $"refs/remotes/{branch.RemoteName}/";
        if (!branch.CanonicalName.StartsWith(prefix, StringComparison.Ordinal))
            throw new ArgumentException("Cannot determine the remote branch name.", nameof(branch));
        return branch.CanonicalName[prefix.Length..];
    }

    public static Branch CheckoutBranch(Repository repository, Branch branch)
    {
        if (branch.IsRemote)
        {
            var name = GetRemoteBranchName(branch);
            var local = repository.Branches[name];
            if (local == null)
            {
                local = repository.CreateBranch(name, branch.Tip);
                local = repository.Branches.Update(local, b => b.TrackedBranch = branch.CanonicalName);
            }
            else if (local.TrackedBranch?.CanonicalName != branch.CanonicalName)
            {
                throw new InvalidOperationException($"Local branch '{name}' already exists and does not track '{branch.FriendlyName}'.");
            }
            branch = local;
        }
        return Commands.Checkout(repository, branch);
    }

    /// <summary>Stages one file. Characters like [ or * in its name are not treated as a pattern.</summary>
    public static void StageFile(Repository repository, string path)
    {
        Commands.Stage(repository, GetRelativePath(repository, path),
            new StageOptions { ExplicitPathsOptions = new ExplicitPathsOptions() });
    }

    /// <summary>Unstages one file. Characters like [ or * in its name are not treated as a pattern.</summary>
    public static void UnstageFile(Repository repository, string path)
    {
        Commands.Unstage(repository, GetRelativePath(repository, path), new ExplicitPathsOptions());
    }

    /// <summary>
    ///     Stages every change. Repositories inside of this one are skipped, because they cannot be added like a file.
    /// </summary>
    public static void StageAll(Repository repository)
    {
        var changed = repository.RetrieveStatus(new StatusOptions { RecurseUntrackedDirs = true })
            .Where(x => (x.State & WorkdirChanges) != 0)
            .Select(x => x.FilePath)
            .ToArray();
        var files = changed.Where(x => !x.EndsWith('/')).ToArray();

        if (files.Length == changed.Length) Commands.Stage(repository, "*");
        else if (files.Length > 0)
            Commands.Stage(repository, files, new StageOptions { ExplicitPathsOptions = new ExplicitPathsOptions() });
    }

    private const FileStatus WorkdirChanges = FileStatus.NewInWorkdir | FileStatus.ModifiedInWorkdir |
                                              FileStatus.DeletedFromWorkdir | FileStatus.TypeChangeInWorkdir |
                                              FileStatus.RenamedInWorkdir | FileStatus.Conflicted;

    public static Commit Commit(Repository repository, string message, Signature signature, bool stagedOnly)
    {
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("Enter a commit message before committing.", nameof(message));
        // Do not let 'Commit All' silently mark unresolved conflicts as resolved.
        if (repository.Index.Conflicts.Any())
            throw new InvalidOperationException("Resolve and stage merge conflicts before committing.");
        if (!stagedOnly) StageAll(repository);
        return repository.Commit(message, signature, signature);
    }

    /// <summary>
    ///     Replaces the last commit with one that has the given message and includes the staged changes.
    ///     The author of the commit stays the same.
    /// </summary>
    public static Commit AmendCommit(Repository repository, string message, Signature committer)
    {
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("Enter a commit message before committing.", nameof(message));
        var last = repository.Head.Tip ?? throw new InvalidOperationException("There is no commit to change.");
        if (repository.Info.CurrentOperation != CurrentOperation.None || repository.Index.Conflicts.Any())
            throw new InvalidOperationException("Finish the current merge before changing the last commit.");
        return repository.Commit(message, last.Author, committer, new CommitOptions { AmendPreviousCommit = true });
    }

    public static void PushHead(Repository repository, PushOptions options)
    {
        RunPush(options, () => repository.Network.Push(repository.Head, options));
    }

    // The status callback is called from native code. An exception must not leave it, that ends the process on
    // Linux and macOS.
    private static void RunPush(PushOptions options, Action push)
    {
        string? error = null;
        options.OnPushStatusError = x => error ??= $"Push rejected for {x.Reference}: {x.Message}";
        push();
        if (error != null) throw new InvalidOperationException(error);
    }

    public static Branch PublishBranch(Repository repository, string remoteName, PushOptions options)
    {
        if (repository.Info.IsHeadDetached || repository.Head.Tip == null)
            throw new InvalidOperationException("Check out a branch with at least one commit before publishing.");
        var head = repository.Head;
        RunPush(options, () => repository.Network.Push(repository.Network.Remotes[remoteName],
            $"{head.CanonicalName}:{head.CanonicalName}", options));
        // Failed pushes must not leave behind upstream configuration.
        return repository.Branches.Update(head, b => b.Remote = remoteName, b => b.UpstreamBranch = head.CanonicalName);
    }

    public static void DeleteRemoteBranch(Repository repository, Branch branch, PushOptions options)
    {
        var name = GetRemoteBranchName(branch);
        RunPush(options, () => repository.Network.Push(repository.Network.Remotes[branch.RemoteName],
            $":refs/heads/{name}", options));
        // libgit2 may already have removed the local tracking ref after the push.
        if (repository.Branches[branch.CanonicalName] is { } remaining) repository.Branches.Remove(remaining);
    }

    public static void DiscardWorkingTreeFile(Repository repository, string path)
    {
        path = GetRelativePath(repository, path);
        if (repository.Index[path] is not { } entry)
            throw new InvalidOperationException(repository.Index.Conflicts[path] != null
                ? "This file has merge conflicts. Resolve them before discarding changes."
                : "This file is not in the index. Delete untracked files separately.");

        // Checkout treats the path as a pattern, and an index with conflicts cannot be written to a tree
        if (path.IndexOfAny(['*', '?', '[', '\\']) >= 0 || path[0] is '!' or '#' || repository.Index.Conflicts.Any())
        {
            RestoreFromIndex(repository, entry);
            return;
        }

        // Restore from the index, NOT HEAD: preserve any already staged changes.
        var tree = repository.Index.WriteToTree();
        repository.Checkout(tree, new[] { path }, new CheckoutOptions { CheckoutModifiers = CheckoutModifiers.Force });
    }

    private static void RestoreFromIndex(Repository repository, IndexEntry entry)
    {
        if (entry.Mode is not (Mode.NonExecutableFile or Mode.NonExecutableGroupWritableFile or Mode.ExecutableFile) ||
            repository.Lookup<Blob>(entry.Id) is not { } blob)
            throw new InvalidOperationException($"'{entry.Path}' is not a regular file and cannot be restored.");

        var fullPath = Path.Combine(repository.Info.WorkingDirectory, entry.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        // Applies the line ending settings like a checkout
        using (var content = blob.GetContentStream(new FilteringOptions(entry.Path)))
        using (var file = File.Create(fullPath))
            content.CopyTo(file);

        if (entry.Mode == Mode.ExecutableFile && !OperatingSystem.IsWindows())
            File.SetUnixFileMode(fullPath, File.GetUnixFileMode(fullPath) | UnixFileMode.UserExecute |
                                           UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
    }

    public static void ResetTrackedChanges(Repository repository, ResetMode mode)
    {
        if (mode == ResetMode.Hard)
        {
            var head = repository.Head.Tip ?? throw new InvalidOperationException("There is no commit to reset to.");
            var status = repository.RetrieveStatus(new StatusOptions { RecurseUntrackedDirs = true });
            foreach (var entry in status.Where(x => x.State.HasFlag(FileStatus.NewInWorkdir)))
            {
                // A hard reset can overwrite an untracked file if it obstructs a HEAD entry.
                // Keep the UI's promise to preserve untracked files, even after a staged deletion.
                var path = entry.FilePath.TrimEnd('/');
                if (head[path] != null)
                    throw new InvalidOperationException($"Move untracked file '{path}' before resetting; it would be overwritten.");
                while (path.Contains('/'))
                {
                    path = path[..path.LastIndexOf('/')];
                    if (head[path]?.TargetType == TreeEntryTargetType.Blob)
                        throw new InvalidOperationException($"Move untracked file '{entry.FilePath}' before resetting; it would be overwritten.");
                }
            }
        }
        repository.Reset(mode);
    }

    public static Patch GetPatch(Repository repository, string path, int contextLines, bool staged)
    {
        var paths = new[] { GetRelativePath(repository, path) };
        var options = new CompareOptions { ContextLines = contextLines };
        // The file may be gone, for example on another branch. That is a file without changes, not an error.
        var explicitPaths = new ExplicitPathsOptions { ShouldFailOnUnmatchedPath = false };
        return staged
            ? repository.Diff.Compare<Patch>(repository.Head.Tip?.Tree, DiffTargets.Index, paths,
                explicitPaths, options)
            : repository.Diff.Compare<Patch>(paths, true, explicitPaths, options);
    }

    public sealed record CommitChange(string Path, string OldPath, ChangeKind Status);

    /// <summary>Files changed by a commit compared to its first parent (or the empty tree for a root commit).</summary>
    public static IReadOnlyList<CommitChange> GetCommitChanges(Repository repository, string sha)
    {
        var commit = repository.Lookup<Commit>(sha) ??
                     throw new ArgumentException($"Commit '{sha}' was not found.", nameof(sha));
        var changes = repository.Diff.Compare<TreeChanges>(commit.Parents.FirstOrDefault()?.Tree, commit.Tree,
            new CompareOptions { Similarity = SimilarityOptions.Renames });
        return changes.Select(x => new CommitChange(x.Path.Replace('\\', '/'), x.OldPath.Replace('\\', '/'), x.Status))
            .ToArray();
    }

    public static Patch GetCommitPatch(Repository repository, string sha, string path, string? oldPath,
        int contextLines)
    {
        var commit = repository.Lookup<Commit>(sha) ??
                     throw new ArgumentException($"Commit '{sha}' was not found.", nameof(sha));
        var paths = oldPath != null && oldPath != path ? new[] { oldPath, path } : new[] { path };
        return repository.Diff.Compare<Patch>(commit.Parents.FirstOrDefault()?.Tree, commit.Tree, paths,
            new ExplicitPathsOptions(), new CompareOptions { ContextLines = contextLines });
    }
}