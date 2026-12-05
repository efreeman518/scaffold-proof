namespace TaskFlow.Application.Contracts.Search;

/// <summary>Identifies which modes this deployment gates behind SemanticSearch.</summary>
/// <param name="ranksHybrid">Whether the configured provider applies semantic ranking to Hybrid.</param>
public sealed class SearchModePolicy(bool ranksHybrid)
{
    /// <summary>Determines if the requested mode requires the semantic-search feature flag.</summary>
    /// <param name="mode">The search mode requested at the entry point.</param>
    /// <returns>Whether the entry point must check the flag.</returns>
    public bool RequiresSemanticSearch(SearchMode mode) =>
        mode == SearchMode.Semantic || (mode == SearchMode.Hybrid && ranksHybrid);
}
