namespace Tactical_Research;

internal static class GameRules
{
    public static async Task CollectAsync()
    {
        await ChampionPool.CollectAsync();
        await Reroll.CollectAsync();
        await Damage.CollectAsync();
    }
}