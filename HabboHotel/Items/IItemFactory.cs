using System.Data;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Items;

public interface IItemFactory
{
    Item CreateSingleItemNullable(IDbConnection connection, IDbTransaction transaction, ItemDefinition definition, Habbo habbo, string extraData, int groupId = 0,
        uint limitedNumber = 0, uint limitedStack = 0);
    List<Item> CreateMultipleItems(IDbConnection connection, IDbTransaction transaction, ItemDefinition definition, int ownerId, string extraData, int amount, int groupId = 0);
    List<Item> CreateTeleporterItems(IDbConnection connection, IDbTransaction transaction, ItemDefinition definition, Habbo habbo, int groupId = 0);
    void CreateMoodlightData(IDbConnection connection, IDbTransaction transaction, Item item);
    void CreateTonerData(IDbConnection connection, IDbTransaction transaction, Item item);
}
