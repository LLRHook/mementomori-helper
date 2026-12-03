using MementoMori.Api.Autopilot;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Tests;

public class BestCopyTests : IDisposable
{
    private const long Monica = 1, Illya = 2, Fenrir = 7, Rosalie = 23, Cordie = 27, Natasha = 41;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mm-tests-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _db;

    public BestCopyTests()
    {
        _db = new FreeSql.FreeSqlBuilder().UseConnectionString(FreeSql.DataType.Sqlite, $"Data Source={_dbPath}").UseAutoSyncStructure(true).Build();
    }

    public void Dispose()
    {
        _db.Dispose();
        File.Delete(_dbPath);
    }

    private static UserCharacterDtoInfo Char(string guid, long id, long level, CharacterRarityFlags rarity = CharacterRarityFlags.N) =>
        new() {Guid = guid, CharacterId = id, Level = level, RarityFlags = rarity};

    private static UserSyncData Data(params UserCharacterDtoInfo[] chars) => new()
    {
        UserCharacterDtoInfos = chars.ToList(),
        UserEquipmentDtoInfos = new(),
        UserLevelLinkMemberDtoInfos = new(),
    };

    private static void Wear(UserSyncData data, string guid, int pieces)
    {
        for (var i = 0; i < pieces; i++) data.UserEquipmentDtoInfos.Add(new UserEquipmentDtoInfo {Guid = $"{guid}-gear{i}", CharacterGuid = guid});
    }

    [Fact]
    public void EqualRarity_PrefersHigherLevelCopy()
    {
        var data = Data(Char("monica-dupe", Monica, 1), Char("monica-main", Monica, 38));
        Assert.Equal("monica-main", Assert.Single(data.GetBestCopies()).Guid);
    }

    [Fact]
    public void Level_OutranksRarity()
    {
        var data = Data(Char("fenrir-new", Fenrir, 1, CharacterRarityFlags.SRPlus), Char("fenrir-old", Fenrir, 30, CharacterRarityFlags.SR));
        Assert.Equal("fenrir-old", Assert.Single(data.GetBestCopies()).Guid);
    }

    [Fact]
    public void EqualLevel_PrefersHigherRarity()
    {
        var data = Data(Char("a", Fenrir, 10, CharacterRarityFlags.SR), Char("b", Fenrir, 10, CharacterRarityFlags.SRPlus));
        Assert.Equal("b", Assert.Single(data.GetBestCopies()).Guid);
    }

    [Fact]
    public void EqualLevelAndRarity_PrefersCopyWearingGear()
    {
        var data = Data(Char("bare", Monica, 5), Char("geared", Monica, 5));
        Wear(data, "geared", 2);
        data.UserEquipmentDtoInfos.Add(new UserEquipmentDtoInfo {Guid = "loose", CharacterGuid = ""});
        Assert.Equal("geared", Assert.Single(data.GetBestCopies()).Guid);
    }

    [Fact]
    public void RecommendedTeam_FieldsLevelledCopyNotFirstDuplicate()
    {
        var tiers = new TierListService(_db);
        tiers.SetTier(Monica, "A");
        tiers.SetTier(Fenrir, "S");
        // the duplicates come first, as the game returns them in acquisition order
        var data = Data(
            Char("monica-dupe", Monica, 1), Char("fenrir-dupe", Fenrir, 1, CharacterRarityFlags.SR),
            Char("monica-main", Monica, 38), Char("illya", Illya, 38), Char("rosalie", Rosalie, 38),
            Char("fenrir-main", Fenrir, 36, CharacterRarityFlags.SR), Char("natasha", Natasha, 30), Char("cordie", Cordie, 1, CharacterRarityFlags.SR));
        Wear(data, "monica-main", 4);

        var team = tiers.GetRecommendedTeam(data).Select(c => c.Guid).ToList();

        Assert.Contains("monica-main", team);
        Assert.Contains("fenrir-main", team);
        Assert.DoesNotContain("monica-dupe", team);
        Assert.DoesNotContain("fenrir-dupe", team);
        Assert.Equal(team.Count, team.Distinct().Count());
    }
}
