using ValleyDuo.Services;

namespace ValleyDuo.Tests;

/// <summary>Every test that touches files shares one collection, because AppPaths is static.</summary>
[CollectionDefinition("files", DisableParallelization = true)]
public sealed class FilesCollection { }

/// <summary>Gives a test its own empty copy of the launcher's folders.</summary>
public abstract class LauncherFolder : IDisposable
{
    protected string Temp { get; } = Directory.CreateTempSubdirectory("valleyduo-tests-").FullName;

    protected LauncherFolder()
    {
        AppPaths.ExternalStorageRootOverride = Temp;
        AppPaths.EnsureDirectories();
    }

    public void Dispose()
    {
        AppPaths.ExternalStorageRootOverride = null;
        Directory.Delete(Temp, recursive: true);
    }

    protected static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
