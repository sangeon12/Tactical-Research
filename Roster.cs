namespace Tactical_Research;

internal static class Roster
{
    public static async Task CollectAsync()
    {
        await Champions.CollectAsync();
        await Synergy.CollectAsync();
    }
}