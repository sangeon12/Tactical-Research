namespace Tactical_Research;

internal static class Items
{
    public static async Task CollectAsync()
    {
        await Artifact.CollectAsync();
        await Radiant.CollectAsync();
        await Combination.CollectAsync();
    }
}