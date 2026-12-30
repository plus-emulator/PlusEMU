using System.Data;
using Dapper;
using Plus.HabboHotel.Campaigns;

namespace Plus.HabboHotel.Quests;

internal static class QuestDefinitionStore
{
    internal static async Task<IEnumerable<Quest>> Load(IDbConnection connection)
    {
        var quests = await connection.QueryAsync<QuestRow>("SELECT id, campaign_id AS CampaignId, type AS Category, level_num AS Number, goal_type AS GoalType, " +
            "goal_data AS GoalData, action AS Name, pixel_reward AS Reward, data_bit AS DataBit, reward_type AS RewardType, opens_after_seconds AS OpensAfterSeconds, " +
            "closes_after_seconds AS ClosesAfterSeconds, chain_code AS ChainCode, sort_order AS SortOrder FROM quests");

        return quests.Select(quest => new Quest(quest.Id, quest.Category, quest.Number, (QuestType)quest.GoalType, quest.GoalData, quest.Name, quest.Reward,
            quest.DataBit, quest.RewardType, quest.CampaignId is { } campaign ? new QuestSchedule(new CampaignId(campaign), quest.OpensAfterSeconds, quest.ClosesAfterSeconds) : null,
            quest.ChainCode, quest.SortOrder));
    }

    private sealed class QuestRow
    {
        public int Id { get; set; }
        public int? CampaignId { get; set; }
        public string Category { get; set; } = string.Empty;
        public int Number { get; set; }
        public int GoalType { get; set; }
        public int GoalData { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Reward { get; set; }
        public string DataBit { get; set; } = string.Empty;
        public int RewardType { get; set; }
        public int? OpensAfterSeconds { get; set; }
        public int? ClosesAfterSeconds { get; set; }
        public string ChainCode { get; set; } = Quest.MainChain;
        public int SortOrder { get; set; } = 1;
    }
}
