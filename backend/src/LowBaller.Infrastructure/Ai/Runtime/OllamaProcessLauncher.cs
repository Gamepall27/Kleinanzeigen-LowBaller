using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace LowBaller.Infrastructure.Ai.Runtime;

/// <summary>A started <c>ollama serve</c> process.</summary>
public interface IOllamaProcess : IDisposable
{
    bool HasExited { get; }

    void Stop();
}

/// <summary>Starts <c>ollama serve</c>. Abstracted so the runtime can be tested without a real Ollama.</summary>
public interface IOllamaProcessLauncher
{
    IOllamaProcess Start(string executablePath, IReadOnlyDictionary<string, string> environment);
}

public sealed class OllamaProcessLauncher(ILogger<OllamaProcessLauncher> logger) : IOllamaProcessLauncher
{
    public IOllamaProcess Start(string executablePath, IReadOnlyDictionary<string, string> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var info = new ProcessStartInfo(executablePath, "serve")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? Environment.CurrentDirectory,
        };
        foreach (var (key, value) in environment)
        {
            info.Environment[key] = value;
        }

        var process = Process.Start(info) ?? throw new InvalidOperationException($"{executablePath} could not be started.");

        // Ollama logs every request; read the streams so the pipes never fill up, keep them at debug level.
        process.OutputDataReceived += (_, e) => Log(e.Data);
        process.ErrorDataReceived += (_, e) => Log(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new RunningProcess(process);
    }

    private void Log(string? line)
    {
        if (line is not null && logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug("ollama: {Line}", line);
        }
    }

    private sealed class RunningProcess(Process process) : IOllamaProcess
    {
        public bool HasExited
        {
            get
            {
                try
                {
                    return process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public void Stop()
        {
            if (!HasExited)
            {
                // ollama serve starts runner sub-processes; take them down too.
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }

        public void Dispose() => process.Dispose();
    }
}
