using CoenM.ImageHash;
using CoenM.ImageHash.HashAlgorithms;

namespace Tactical_Research.Modules;

internal static class ImageHash
{
    public static (string DHash, string PHash) Compute(string filePath)
    {
        using var dHashStream = File.OpenRead(filePath);
        using var pHashStream = File.OpenRead(filePath);

        var dHash = new DifferenceHash().Hash(dHashStream);
        var pHash = new PerceptualHash().Hash(pHashStream);

        return (
            dHash.ToString("x16"),
            pHash.ToString("x16")
        );
    }
}