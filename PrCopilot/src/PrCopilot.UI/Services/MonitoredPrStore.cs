// Licensed under the MIT License.

using System.Text;
using System.Text.Json;

namespace PrCopilot.UI.Services;

internal sealed class MonitoredPrStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly object _gate = new();
    private HashSet<string>? _cached;

    public MonitoredPrStore(string? path = null)
    {
        _path = path ?? DefaultPath;
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot", "pr-copilot-ui-monitored-prs.json");

    public bool Contains(string key)
    {
        lock (_gate)
            return LoadLocked().Contains(Normalize(key));
    }

    public void Add(string key)
    {
        lock (_gate)
        {
            var set = LoadLocked();
            if (set.Add(Normalize(key)))
                SaveLocked(set);
        }
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            var set = LoadLocked();
            if (set.Remove(Normalize(key)))
                SaveLocked(set);
        }
    }

    public IReadOnlyCollection<string> ListAll()
    {
        lock (_gate)
            return LoadLocked().ToArray();
    }

    private HashSet<string> LoadLocked()
    {
        if (_cached != null)
            return _cached;

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(_path))
            {
                var items = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_path));
                if (items != null)
                {
                    foreach (var item in items.Where(s => !string.IsNullOrWhiteSpace(s)))
                        set.Add(Normalize(item));
                }
            }
        }
        catch
        {
        }

        _cached = set;
        return set;
    }

    private void SaveLocked(HashSet<string> set)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(set.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(), JsonOptions) + "\n";
            File.WriteAllText(_path, json, Utf8NoBom);
        }
        catch
        {
        }
    }

    private static string Normalize(string key) => key.Trim().ToLowerInvariant();
}
