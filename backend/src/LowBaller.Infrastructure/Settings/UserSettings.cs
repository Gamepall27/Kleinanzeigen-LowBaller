using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

namespace LowBaller.Infrastructure.Settings;

/// <summary>
/// The settings a user changes at runtime (AI mode, Anthropic key) or the Windows setup writes (eBay access, Ollama
/// paths). Stored as JSON in the data directory, laid out like <c>appsettings.json</c>, and added as the last
/// configuration source, so it wins over <c>appsettings.json</c> and environment variables. Secrets are encrypted
/// (<see cref="ISecretProtector"/>). A change reloads the configuration, options monitors see it at once.
/// </summary>
public sealed class UserSettingsStore
{
    /// <summary>Configuration keys whose values are secrets.</summary>
    public static readonly IReadOnlySet<string> SecretKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Ai:Anthropic:ApiKey",
        "MarketData:Ebay:ClientSecret",
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly Lock _lock = new();
    private readonly ISecretProtector _protector;
    private UserSettingsConfigurationProvider? _provider;

    public UserSettingsStore(string directory, ISecretProtector protector)
    {
        Directory = directory;
        FilePath = Path.Combine(directory, DataDirectory.SettingsFileName);
        _protector = protector;
    }

    public string Directory { get; }

    public string FilePath { get; }

    /// <summary>Flat configuration keys and plain values, secrets decrypted. Unreadable secrets are left out.</summary>
    public IDictionary<string, string?> Read()
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var root = LoadDocument();
        Flatten(root, prefix: null, result);
        foreach (var key in result.Keys.Where(SecretKeys.Contains).ToArray())
        {
            var value = result[key];
            var plain = string.IsNullOrEmpty(value) ? null : _protector.Unprotect(value);
            if (plain is null)
            {
                result.Remove(key);
            }
            else
            {
                result[key] = plain;
            }
        }

        return result;
    }

    /// <summary>Sets (or with null removes) configuration keys such as <c>Ai:Mode</c> and saves the file.</summary>
    public void Update(IReadOnlyDictionary<string, string?> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        lock (_lock)
        {
            var root = LoadDocument();
            foreach (var (key, value) in changes)
            {
                var stored = value is not null && SecretKeys.Contains(key) ? _protector.Protect(value) : value;
                SetValue(root, key.Split(':'), stored);
            }

            Save(root);
        }

        _provider?.Reload();
    }

    internal void Attach(UserSettingsConfigurationProvider provider) => _provider = provider;

    private JsonObject LoadDocument()
    {
        if (!File.Exists(FilePath))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject ?? [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void Save(JsonObject root)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, root.ToJsonString(WriteOptions));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(temporary, FilePath, overwrite: true);
    }

    private static void SetValue(JsonObject root, string[] path, string? value)
    {
        var node = root;
        for (var i = 0; i < path.Length - 1; i++)
        {
            if (node[path[i]] is not JsonObject child)
            {
                if (value is null)
                {
                    return;
                }

                child = [];
                node[path[i]] = child;
            }

            node = child;
        }

        if (value is null)
        {
            node.Remove(path[^1]);
        }
        else
        {
            node[path[^1]] = value;
        }
    }

    private static void Flatten(JsonNode? node, string? prefix, Dictionary<string, string?> result)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, child) in obj)
                {
                    Flatten(child, prefix is null ? name : $"{prefix}:{name}", result);
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    Flatten(array[i], $"{prefix}:{i}", result);
                }

                break;
            case JsonValue value when prefix is not null:
                result[prefix] = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
                break;
        }
    }
}

/// <summary>Configuration provider over <see cref="UserSettingsStore"/>.</summary>
public sealed class UserSettingsConfigurationProvider : ConfigurationProvider
{
    private readonly UserSettingsStore _store;

    public UserSettingsConfigurationProvider(UserSettingsStore store)
    {
        _store = store;
        store.Attach(this);
    }

    public override void Load() => Data = _store.Read();

    public void Reload()
    {
        Load();
        OnReload();
    }
}

public sealed class UserSettingsConfigurationSource(UserSettingsConfigurationProvider provider) : IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) => provider;
}

public static class UserSettingsConfigurationExtensions
{
    /// <summary>Adds the user settings file as the last configuration source and returns its store.</summary>
    public static UserSettingsStore AddLowBallerUserSettings(this IConfigurationBuilder builder, string? directory = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var resolved = directory ?? DataDirectory.Resolve(builder is IConfiguration configuration ? configuration : null);
        var store = new UserSettingsStore(resolved, new SecretProtector());
        builder.Add(new UserSettingsConfigurationSource(new UserSettingsConfigurationProvider(store)));
        return store;
    }
}
