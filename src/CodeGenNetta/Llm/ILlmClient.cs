namespace CodeGenNetta.Llm;

public interface ILlmClient
{
    string ProviderName { get; }
    string ModelName { get; }
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default);
}
