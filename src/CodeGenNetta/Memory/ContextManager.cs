using System.Text;
using CodeGenNetta.Llm;

namespace CodeGenNetta.Memory;

public sealed record CompactionResult(
    bool Compacted,
    List<ChatMessage> Messages,
    string? RollingSummary,
    int EvictedCount,
    int EstimatedTokensBefore,
    int EstimatedTokensAfter);

public sealed class ContextManager
{
    private readonly int _maxContextTokens;
    private readonly int _maxToolOutputChars;
    private readonly int _minRecentMessages;

    public ContextManager(int maxContextTokens = 24_000, int maxToolOutputChars = 12_000, int minRecentMessages = 6)
    {
        _maxContextTokens = Math.Max(1_000, maxContextTokens);
        _maxToolOutputChars = Math.Max(500, maxToolOutputChars);
        _minRecentMessages = Math.Max(2, minRecentMessages);
    }

    public int MaxContextTokens => _maxContextTokens;

    public static int EstimateTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        return (int)Math.Ceiling(text.Length / 4.0);
    }

    public static int EstimateTokens(ChatMessage message)
    {
        int total = 6 + EstimateTokens(message.Content) + EstimateTokens(message.ToolName);
        foreach (ToolCall tc in message.ToolCalls)
        {
            total += 8 + EstimateTokens(tc.Name) + EstimateTokens(tc.ArgumentsJson);
        }
        return total;
    }

    public static int EstimateTokens(string systemPrompt, IReadOnlyList<ChatMessage> messages) =>
        EstimateTokens(systemPrompt) + messages.Sum(EstimateTokens);

    public string TruncateToolOutput(string output)
    {
        if (string.IsNullOrEmpty(output) || output.Length <= _maxToolOutputChars)
        {
            return output;
        }

        int head = (int)(_maxToolOutputChars * 0.65);
        int tail = _maxToolOutputChars - head - 120;
        int omitted = output.Length - head - tail;
        return $"{output[..head]}\n\n... [{omitted} characters omitted to preserve context budget] ...\n\n{output[^tail..]}";
    }

    public string BuildDynamicSystemPrompt(
        string basePrompt,
        string? rollingSummary,
        MigrationPlan? plan,
        IReadOnlyList<MemorySearchResult> memories)
    {
        var sb = new StringBuilder(basePrompt.TrimEnd());

        if (memories.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Retrieved Long-Term Memory");
            foreach (MemorySearchResult mem in memories)
            {
                sb.AppendLine($"- [{mem.Entry.Category} | scope={mem.Entry.Scope} | conf={mem.Entry.Confidence:F2}] {mem.Entry.Content}");
            }
        }

        if (plan is not null && plan.Steps.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Active Migration Plan (Pinned)");
            sb.AppendLine(plan.FormatMarkdown());
        }

        if (!string.IsNullOrWhiteSpace(rollingSummary))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Compacted Prior Session Summary");
            sb.AppendLine(rollingSummary.Trim());
        }

        return sb.ToString();
    }

    public async Task<CompactionResult> CompactIfNeededAsync(
        string systemPrompt,
        IReadOnlyList<ChatMessage> messages,
        string? existingSummary,
        Func<string, CancellationToken, Task<string>>? llmSummarizer = null,
        CancellationToken ct = default)
    {
        int before = EstimateTokens(systemPrompt, messages);
        if (before <= _maxContextTokens || messages.Count <= _minRecentMessages)
        {
            return new CompactionResult(false, [.. messages], existingSummary, 0, before, before);
        }

        // Group messages into atomic units so assistant tool_calls are never separated from their tool results
        List<List<ChatMessage>> groups = GroupAtomicTurns(messages);
        if (groups.Count <= 2)
        {
            return new CompactionResult(false, [.. messages], existingSummary, 0, before, before);
        }

        int targetTokens = (int)(_maxContextTokens * 0.65);
        int currentTokens = EstimateTokens(systemPrompt);
        var keptGroups = new List<List<ChatMessage>>();
        var evictedGroups = new List<List<ChatMessage>>();

        // Always keep the most recent tail groups up to budget, plus any pinned groups
        var keepFlags = new bool[groups.Count];
        for (int i = 0; i < groups.Count; i++)
        {
            if (groups[i].Any(m => m.Pinned))
            {
                keepFlags[i] = true;
                currentTokens += groups[i].Sum(EstimateTokens);
            }
        }

        int keptMessagesCount = 0;
        for (int i = groups.Count - 1; i >= 0; i--)
        {
            if (keepFlags[i])
            {
                keptMessagesCount += groups[i].Count;
                continue;
            }

            int groupTokens = groups[i].Sum(EstimateTokens);
            if (keptMessagesCount < _minRecentMessages || currentTokens + groupTokens <= targetTokens)
            {
                keepFlags[i] = true;
                currentTokens += groupTokens;
                keptMessagesCount += groups[i].Count;
            }
        }

        for (int i = 0; i < groups.Count; i++)
        {
            if (keepFlags[i]) keptGroups.Add(groups[i]);
            else evictedGroups.Add(groups[i]);
        }

        if (evictedGroups.Count == 0)
        {
            return new CompactionResult(false, [.. messages], existingSummary, 0, before, before);
        }

        List<ChatMessage> evicted = evictedGroups.SelectMany(g => g).ToList();
        string transcript = BuildTranscriptForSummary(evicted);

        string newSummary;
        if (llmSummarizer is not null)
        {
            try
            {
                string prompt = string.IsNullOrWhiteSpace(existingSummary)
                    ? $"Summarize the completed agent actions, key findings, errors, and state changes in <= 200 words as bullet points:\n\n{transcript}"
                    : $"Merge the new events into the existing summary in <= 250 words as bullet points:\n\nExisting:\n{existingSummary}\n\nNew events:\n{transcript}";
                string candidate = await llmSummarizer(prompt, ct);
                newSummary = string.IsNullOrWhiteSpace(candidate)
                    ? MergeExtractiveSummary(existingSummary, evicted)
                    : candidate.Trim();
            }
            catch
            {
                newSummary = MergeExtractiveSummary(existingSummary, evicted);
            }
        }
        else
        {
            newSummary = MergeExtractiveSummary(existingSummary, evicted);
        }

        // Bound summary size to avoid runaway growth
        if (newSummary.Length > 3_000)
        {
            newSummary = newSummary[..3_000] + "\n... [summary truncated]";
        }

        List<ChatMessage> compacted = keptGroups.SelectMany(g => g).ToList();
        int after = EstimateTokens(systemPrompt, compacted) + EstimateTokens(newSummary);
        return new CompactionResult(true, compacted, newSummary, evicted.Count, before, after);
    }

    private static List<List<ChatMessage>> GroupAtomicTurns(IReadOnlyList<ChatMessage> messages)
    {
        var groups = new List<List<ChatMessage>>();
        int i = 0;
        while (i < messages.Count)
        {
            ChatMessage msg = messages[i];
            if (msg.Role == MessageRole.Assistant && msg.ToolCalls.Count > 0)
            {
                var group = new List<ChatMessage> { msg };
                i++;
                while (i < messages.Count && messages[i].Role == MessageRole.Tool)
                {
                    group.Add(messages[i]);
                    i++;
                }
                groups.Add(group);
            }
            else
            {
                groups.Add([msg]);
                i++;
            }
        }
        return groups;
    }

    private static string BuildTranscriptForSummary(IReadOnlyList<ChatMessage> evicted)
    {
        var sb = new StringBuilder();
        foreach (ChatMessage msg in evicted)
        {
            string snippet = msg.Content.Length > 400 ? msg.Content[..400] + "..." : msg.Content;
            if (msg.Role == MessageRole.Assistant && msg.ToolCalls.Count > 0)
            {
                string calls = string.Join(", ", msg.ToolCalls.Select(t => t.Name));
                sb.AppendLine($"ASSISTANT called [{calls}]: {snippet}");
            }
            else if (msg.Role == MessageRole.Tool)
            {
                sb.AppendLine($"TOOL({msg.ToolName}): {snippet}");
            }
            else
            {
                sb.AppendLine($"{msg.Role.ToString().ToUpperInvariant()}: {snippet}");
            }
        }
        return sb.ToString();
    }

    private static string MergeExtractiveSummary(string? existingSummary, IReadOnlyList<ChatMessage> evicted)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(existingSummary))
        {
            sb.AppendLine(existingSummary.Trim());
        }

        foreach (ChatMessage msg in evicted)
        {
            if (msg.Role == MessageRole.Tool)
            {
                string firstLine = msg.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "completed";
                if (firstLine.Length > 180) firstLine = firstLine[..180] + "...";
                sb.AppendLine($"- Tool `{msg.ToolName}`: {firstLine}");
            }
            else if (msg.Role == MessageRole.Assistant && !string.IsNullOrWhiteSpace(msg.Content))
            {
                string firstLine = msg.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
                if (firstLine.Length > 180) firstLine = firstLine[..180] + "...";
                if (firstLine.Length > 0) sb.AppendLine($"- Assistant: {firstLine}");
            }
        }

        return sb.ToString().Trim();
    }
}
