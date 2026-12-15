using System;
using System.Threading.Tasks;

namespace Tactical_Research;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.Title = "Tactical-Research";
        Console.WriteLine("[INFO] Tactical-Research 시작");

        try
        {
            await CollectDataAsync();

            Console.WriteLine("[SUCCESS] 전체 작업 완료");

            return 0;
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[ERROR] {ex.Message}");
            Console.ResetColor();

            return 1;
        }
        finally
        {
            Console.WriteLine("[INFO] Tactical-Research 종료");
        }
    }

    private static async Task CollectDataAsync()
    {
        Console.WriteLine("[INFO] 데이터 수집 시작");

        //await NextAction.CollectAsync();
        //await Items.CollectAsync();
        //await Roster.CollectAsync();
        //await Items.CollectCompatibilityAsync();
        //await Augments.CollectAsync();
        //await GameRules.CollectAsync();
        await MetaDecks.CollectAsync();
    }
}
