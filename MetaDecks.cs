namespace Tactical_Research;

internal static class MetaDecks
{
    public static async Task CollectAsync()
    {
        await DeckList.CollectAsync();
        await DeckItemEvaluation.CollectAsync();
    }
}
