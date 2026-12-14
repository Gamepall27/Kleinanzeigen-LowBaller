using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Settings;

namespace LowBaller.Api.Cli;

/// <summary>
/// <c>LowBaller.Api configure …</c>: writes the user settings file without starting the server. Used by the Windows
/// setup. Secrets are passed as files (never on the command line, where other processes could read them); each file
/// is deleted after reading.
/// </summary>
public static class ConfigureCommand
{
    public const string Usage = """
        LowBaller configure [Optionen]
          --data-dir <Ordner>           Ordner der Einstellungsdatei (Standard: %ProgramData%\LowBaller bzw. ~/.config/lowballer)
          --mode <auto|local|anthropic> KI-Modus
          --anthropic-key-file <Datei>  Anthropic-Key aus Datei übernehmen (Datei wird danach gelöscht)
          --remove-anthropic-key        Gespeicherten Anthropic-Key löschen
          --ebay-client-id <Id>         eBay-Client-ID
          --ebay-secret-file <Datei>    eBay-Client-Secret aus Datei (Datei wird danach gelöscht)
          --ollama-exe <Pfad>           ollama.exe, die LowBaller bei Bedarf startet
          --ollama-models <Ordner>      Modellordner dieser Ollama-Instanz
          --ollama-model <Name>         Modell, z. B. qwen3.5:4b
          --show                        Aktuelle Einstellungen anzeigen (ohne Geheimnisse)
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        string? dataDirectory = null;
        var show = false;
        var changes = new Dictionary<string, string?>();
        var secretFiles = new List<string>();
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} braucht einen Wert.");
                switch (args[i])
                {
                    case "--data-dir":
                        dataDirectory = Next();
                        break;
                    case "--mode":
                        var mode = Next();
                        if (!Enum.TryParse<AiMode>(mode, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                        {
                            throw new ArgumentException($"Unbekannter Modus: {mode}");
                        }

                        changes["Ai:Mode"] = parsed.ToString();
                        break;
                    case "--anthropic-key-file":
                        changes["Ai:Anthropic:ApiKey"] = ReadSecret(Next(), secretFiles);
                        break;
                    case "--remove-anthropic-key":
                        changes["Ai:Anthropic:ApiKey"] = null;
                        break;
                    case "--ebay-client-id":
                        changes["MarketData:Ebay:ClientId"] = Next();
                        break;
                    case "--ebay-secret-file":
                        changes["MarketData:Ebay:ClientSecret"] = ReadSecret(Next(), secretFiles);
                        break;
                    case "--ollama-exe":
                        changes["Ai:Ollama:ExecutablePath"] = Path.GetFullPath(Next());
                        break;
                    case "--ollama-models":
                        changes["Ai:Ollama:ModelsDirectory"] = Path.GetFullPath(Next());
                        break;
                    case "--ollama-model":
                        changes["Ai:Ollama:Model"] = Next();
                        break;
                    case "--show":
                        show = true;
                        break;
                    case "--help" or "-h":
                        output.WriteLine(Usage);
                        return 0;
                    default:
                        throw new ArgumentException($"Unbekannte Option: {args[i]}");
                }
            }

            var store = new UserSettingsStore(dataDirectory ?? DataDirectory.Resolve(), new SecretProtector());
            if (changes.Count > 0)
            {
                store.Update(changes);
                output.WriteLine($"Einstellungen gespeichert: {store.FilePath}");
            }

            if (show || changes.Count == 0)
            {
                foreach (var (key, value) in store.Read().OrderBy(entry => entry.Key, StringComparer.Ordinal))
                {
                    output.WriteLine(UserSettingsStore.SecretKeys.Contains(key) ? $"{key} = (gesetzt)" : $"{key} = {value}");
                }
            }

            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine(exception.Message);
            error.WriteLine();
            error.WriteLine(Usage);
            return 2;
        }
        finally
        {
            foreach (var file in secretFiles)
            {
                TryDelete(file);
            }
        }
    }

    private static string ReadSecret(string path, List<string> secretFiles)
    {
        secretFiles.Add(path);
        var value = File.ReadAllText(path).Trim();
        if (value.Length == 0)
        {
            throw new ArgumentException($"{path} ist leer.");
        }

        return value;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The setup deletes its temporary folder anyway.
        }
    }
}
