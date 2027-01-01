using Dapper;
using Plus.Database;
using Plus.HabboHotel.Rooms.AI.Speech;

namespace Plus.HabboHotel.Rooms;

public sealed class RoomBotsComponent(IDatabase database) : IRoomComponent
{
    public int Order => 300;
    private Room _room = null!;
    public void Initiate(Room room) => _room = room;
    public void Initiated()
    {
        using var connection = database.Connection();

        var bots = Load(connection, _room.Id);
        var lines = LoadSpeech(connection, bots.Select(bot => bot.Id));

        foreach (var bot in bots) {
            var speeches = lines.GetValueOrDefault(bot.Id) ?? [];
            _room.GetRoomUserManager().DeployBot(new(bot.Id, bot.RoomId, bot.AiType, bot.WalkMode, bot.Name,
                bot.Motto, bot.Look, bot.X, bot.Y, bot.Z, bot.Rotation, 0, 0, 0, 0, ref speeches, "M", 0,
                bot.UserId, bot.AutomaticChat, bot.SpeakingInterval, bot.MixSentences, bot.ChatBubble), null);
        }
    }

    internal static IEnumerable<BotRow> Load(System.Data.IDbConnection connection, uint roomId) =>
        connection.Query<BotSqlRow>("""
            SELECT id, room_id AS RoomId, name, motto, look, x, y, z, rotation, user_id AS UserId,
                   ai_type AS AiType, walk_mode AS WalkMode, automatic_chat AS AutomaticChat,
                   speaking_interval AS SpeakingInterval, mix_sentences AS MixSentences, chat_bubble AS ChatBubble
            FROM bots WHERE room_id = @roomId AND ai_type != 'pet'
            """, new { roomId })
            .Select(row => new BotRow(checked((int)row.Id), row.RoomId, row.Name, row.Motto, row.Look, row.X, row.Y,
                row.Z, row.Rotation, checked((int)row.UserId), row.AiType, row.WalkMode, row.AutomaticChat,
                row.SpeakingInterval, row.MixSentences, row.ChatBubble)).ToArray();

    internal static Dictionary<int, List<RandomSpeech>> LoadSpeech(System.Data.IDbConnection connection, IEnumerable<int> botIds)
    {
        var lines = new Dictionary<int, List<RandomSpeech>>();

        foreach (var ids in botIds.Chunk(500)) {
            var rows = connection.Query<(uint BotId, string Text)>(
                "SELECT bot_id, text FROM bots_speech WHERE bot_id IN @ids ORDER BY bot_id, id", new { ids });

            foreach (var row in rows) {
                var botId = checked((int)row.BotId);

                if (!lines.TryGetValue(botId, out var speeches)) {
                    lines.Add(botId, speeches = []);
                }

                speeches.Add(new RandomSpeech(row.Text, botId));
            }
        }

        return lines;
    }

    internal sealed record BotRow(int Id, uint RoomId, string Name, string Motto, string Look, int X, int Y, double Z,
        int Rotation, int UserId, string AiType, string WalkMode, bool AutomaticChat, int SpeakingInterval,
        bool MixSentences, int ChatBubble);

    private sealed class BotSqlRow
    {
        public uint Id { get; set; }
        public uint RoomId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Motto { get; set; } = string.Empty;
        public string Look { get; set; } = string.Empty;
        public int X { get; set; }
        public int Y { get; set; }
        public double Z { get; set; }
        public int Rotation { get; set; }
        public uint UserId { get; set; }
        public string AiType { get; set; } = string.Empty;
        public string WalkMode { get; set; } = string.Empty;
        public bool AutomaticChat { get; set; }
        public int SpeakingInterval { get; set; }
        public bool MixSentences { get; set; }
        public int ChatBubble { get; set; }
    }
}
