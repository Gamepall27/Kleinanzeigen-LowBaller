using LowBaller.Application.Valuation;

namespace LowBaller.Application.Abstractions;

/// <summary>
/// Estimates the performance index of a processor or graphics chip that Blender Open Data has no benchmark for
/// (e.g. old laptop chips such as a GeForce GT 630M), by placing it among benchmarked reference components.
/// </summary>
public interface IComponentScoreEstimator
{
    bool IsEnabled { get; }

    /// <summary>Shown as the source of an estimate, e.g. "Ollama qwen3.5:4b".</summary>
    string Name { get; }

    /// <returns>The estimate, or null when the model does not know the component.</returns>
    Task<ComponentScore?> EstimateAsync(
        ComponentKind kind,
        string component,
        bool laptop,
        IReadOnlyList<(string Name, double Index)> references,
        CancellationToken cancellationToken);
}
