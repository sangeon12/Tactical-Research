namespace Tactical_Research;

internal static class MetaDecks
{
    public static async Task CollectAsync()
    {
        await DeckList.CollectAsync();
        //await BuildUp.CollectAsync();
        //await ItemPriority.CollectAsync();
    }
}
