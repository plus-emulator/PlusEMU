using System.Collections.Immutable;
using Plus.Core.Settings;

namespace Plus.HabboHotel.Rooms.AI.Breeding;

public enum BabyRarity
{
    Epic = 0,
    Rare = 1,
    Uncommon = 2,
    Common = 3
}

/// <summary>The chance of one rarity, and the breeds of a baby with that rarity.</summary>
public sealed record NestBreedingChance(BabyRarity Rarity, int Percent, ImmutableArray<int> Palettes)
{
    private static readonly ImmutableArray<ImmutableArray<int>> Breeds =
        [[18, 19, 20], [12, 13, 14, 15, 16, 17], [7, 8, 9, 10, 11], [1, 2, 3, 4, 5, 6]];

    /// <summary>The four rarities, rarest first. Together they are 100 percent; parents of a higher level raise the rare ones.</summary>
    public static ImmutableArray<NestBreedingChance> Of(ISettingsManager settings, int firstLevel, int secondLevel)
    {
        var start = Read(settings, "pets.breeding.chances", [1, 3, 4]);
        var bonus = Read(settings, "pets.breeding.level_chances", [5, 10, 15]);
        var training = ((firstLevel + secondLevel) / 2d - 1) / (Pet.MaxLevel - 1);
        var left = 100;
        var chances = ImmutableArray.CreateBuilder<NestBreedingChance>(Breeds.Length);

        for (var index = 0; index < start.Length; index++) {
            var percent = Math.Clamp((int)Math.Round(start[index] + bonus[index] * training), 0, left);
            left -= percent;
            chances.Add(new((BabyRarity)index, percent, Breeds[index]));
        }

        chances.Add(new(BabyRarity.Common, left, Breeds[^1]));

        return chances.MoveToImmutable();
    }

    public static NestBreedingChance Pick(ImmutableArray<NestBreedingChance> chances, int roll) =>
        chances.First(chance => (roll -= chance.Percent) < 0);

    private static int[] Read(ISettingsManager settings, string key, int[] defaults)
    {
        var values = (settings.GetOptionalValue(key) ?? "").Split(',').Select(part => int.TryParse(part, out var value) && value is >= 0 and <= 100 ? value : -1).ToArray();

        return values.Length == defaults.Length && !values.Contains(-1) ? values : defaults;
    }
}
