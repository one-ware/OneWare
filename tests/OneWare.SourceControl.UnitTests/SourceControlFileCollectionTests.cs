using System.Collections.Specialized;
using LibGit2Sharp;
using OneWare.SourceControl.Models;
using Xunit;

namespace OneWare.SourceControl.UnitTests;

public class SourceControlFileCollectionTests
{
    private sealed class TestStatusEntry(string path, FileStatus state) : StatusEntry
    {
        public override string FilePath => path;
        public override FileStatus State => state;
    }

    private static List<SourceControlFileModel> Files(IEnumerable<string> paths,
        FileStatus state = FileStatus.ModifiedInWorkdir)
    {
        var files = paths.Select(x => new SourceControlFileModel("/repo/" + x, new TestStatusEntry(x, state))).ToList();
        files.Sort(SourceControlFileCollection.Order);
        return files;
    }

    [Fact]
    public void UnchangedRefreshRaisesNoNotificationsAndKeepsInstances()
    {
        var paths = Enumerable.Range(0, 20_000).Select(x => $"d{x % 50}/f{x % 900}_{x}.txt").ToArray();
        var collection = new SourceControlFileCollection();
        collection.Update(Files(paths));
        var before = collection.ToArray();
        var notifications = 0;
        collection.CollectionChanged += (_, _) => notifications++;

        collection.Update(Files(paths), _ => Assert.Fail("No file was added"));

        Assert.Equal(0, notifications);
        Assert.Equal(before, collection);
    }

    [Fact]
    public void StatusChangeUpdatesTheExistingModel()
    {
        var collection = new SourceControlFileCollection();
        collection.Update(Files(["a.txt"]));
        var model = collection[0];

        collection.Update(Files(["a.txt"], FileStatus.DeletedFromWorkdir));

        Assert.Same(model, Assert.Single(collection));
        Assert.Equal(FileStatus.DeletedFromWorkdir, model.Status.State);
    }

    [Fact]
    public void FilesAreSortedByNameFromAToZ()
    {
        var names = Files(["b/top.vhd", "README.md", "a/top.vhd", "docs/old.md"]).Select(x => x.Status.FilePath);

        Assert.Equal(["docs/old.md", "README.md", "a/top.vhd", "b/top.vhd"], names);
    }

    [Fact]
    public void LargeChangeRaisesASingleReset()
    {
        var collection = new SourceControlFileCollection();
        var actions = new List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, e) => actions.Add(e.Action);

        collection.Update(Files(Enumerable.Range(0, 5000).Select(x => $"{x}.txt")));

        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);
        Assert.Equal(5000, collection.Count);
    }

    [Fact]
    public void RandomUpdatesMatchTheTargetAndKeepKnownFiles()
    {
        var random = new Random(1);
        var collection = new SourceControlFileCollection();
        var listed = new HashSet<int>();
        for (var round = 0; round < 1000; round++)
        {
            // Toggle between 1 and 8 files, so both incremental updates and resets are covered.
            for (var i = random.Next(1, 9); i > 0; i--)
            {
                var file = random.Next(60);
                if (!listed.Remove(file)) listed.Add(file);
            }

            // Few distinct names in several directories, so equal names have to be told apart by their path.
            var target = Files(listed.Select(x => $"d{x % 6}/{x / 6}"));
            var known = collection.ToDictionary(x => x.Status.FilePath);
            var added = new List<string>();

            collection.Update(target, x => added.Add(x.Status.FilePath));

            Assert.Equal(target.Select(x => x.Status.FilePath), collection.Select(x => x.Status.FilePath));
            Assert.Equal(target.Select(x => x.Status.FilePath).Where(x => !known.ContainsKey(x)), added);
            foreach (var model in collection)
                if (known.TryGetValue(model.Status.FilePath, out var previous))
                    Assert.Same(previous, model);
        }
    }
}
