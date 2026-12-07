namespace Tactical_Research;

internal static class Roster
{
    public static async Task CollectAsync()
    {
        await Synergy.CollectAsync();
        //await Champions.CollectAsync();
    }
}