// Licensed under the MIT License.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PrCopilot.Inbox;

namespace PrCopilot.Services;

internal static class MonitorRegistry
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot", "pr-copilot-monitors");

    public static string KeyForLogFile(string logFile) =>
        InboxJson.Hash(Path.GetFullPath(logFile).ToUpperInvariant())[..32];

    public static void Register(MonitorRegistryEntry entry, string? rootDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var root = rootDirectory ?? DefaultRoot;
        Directory.CreateDirectory(root);
        var target = Path.Combine(root, entry.Key + ".json");
        var temp = Path.Combine(root, $".{entry.Key}-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, InboxJson.Serialize(entry) + "\n", Utf8NoBom);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    public static void Unregister(string logFile, string? rootDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(logFile))
            return;
        try
        {
            var root = rootDirectory ?? DefaultRoot;
            var target = Path.Combine(root, KeyForLogFile(logFile) + ".json");
            if (File.Exists(target))
                File.Delete(target);
        }
        catch
        {
        }
    }

    public static IReadOnlyList<MonitorRegistryEntry> DiscoverActive(
        string? rootDirectory = null,
        Func<int, bool>? isProcessAlive = null)
    {
        var root = rootDirectory ?? DefaultRoot;
        if (!Directory.Exists(root))
            return [];

        var aliveCheck = isProcessAlive ?? IsProcessAlive;
        var active = new List<MonitorRegistryEntry>();

        foreach (var file in Directory.EnumerateFiles(root, "*.json"))
        {
            MonitorRegistryEntry? entry;
            try
            {
                entry = InboxJson.Deserialize<MonitorRegistryEntry>(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                TryDelete(file);
                continue;
            }

            if (entry.SchemaVersion != 1 ||
                entry.PrNumber < 1 ||
                string.IsNullOrWhiteSpace(entry.LogFile) ||
                string.IsNullOrWhiteSpace(entry.TriggerFile) ||
                entry.ServerPid <= 0 ||
                !File.Exists(entry.LogFile) ||
                !aliveCheck(entry.ServerPid))
            {
                TryDelete(file);
                continue;
            }

            active.Add(entry);
        }

        return active.OrderBy(e => e.StartedAt).ThenBy(e => e.PrNumber).ToList();
    }

    private static bool IsProcessAlive(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }
}
