using Miko.Native.Filesystem;
using Directory = Miko.Native.Filesystem.Directory;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyFilesystemService() : SandboxFilesystemService(Resolve)
{
    // Stage's credential-encrypted, application-private sandbox (EL2).
    internal static string Resolve(string path, Directory? directory)
    {
        const string root = "/data/storage/el2/base";
        if (directory == null && path.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            path = new Uri(path).LocalPath;
        if (directory == null && Path.IsPathRooted(path)) return path;
        var folder = directory switch
        {
            Directory.Cache => root + "/cache",
            Directory.Temporary => root + "/temp",
            Directory.Data or null => root + "/files",
            Directory.External or Directory.ExternalStorage or Directory.ExternalCache =>
                throw new PlatformNotSupportedException("Use the document picker for shared storage."),
            _ => root + "/files/" + directory
        };
        var resolved = Path.GetFullPath(path, folder);
        if (resolved != folder && !resolved.StartsWith(folder + "/", StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Path outside the requested directory.");
        System.IO.Directory.CreateDirectory(folder);
        return resolved;
    }
}
