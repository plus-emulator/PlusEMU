using Dapper;
using MySqlConnector;
using Xunit;

namespace Plus.Tests;

/// <summary>Migration 201: Habbo's furnidata rows for the cinematic boxes, the user effect boxes, Play Trax Sound, Trax packs 80 and 81 and the Camera Disabler.</summary>
public sealed class CinematicWiredFurniMigrationTests
{
    private const string Migration = "Database/Migrations/201_CinematicWiredFurni.sql";

    // item_name, sprite_id, public_name, interaction_type, custom_params, special_type, can_stand_on, is_walkable, height, furni_line, category.
    private static readonly (string, int, string, string, string?, int, int, int, double, string, string)[] Expected =
    [
        ("conf_camera_disable", 19653, "Camera Disabler", "camera_disable", null, 1, 0, 0, 1.0, "configuration", "other"),
        ("sound_set_80", 19655, "Video Game Sounds, Vol. 1", "default", "80", 7, 0, 0, 0.2, "traxpax", "music"),
        ("sound_set_81", 19656, "Video Game Sounds, Vol. 2", "default", "81", 7, 0, 0, 0.2, "traxpax", "music"),
        Box("wf_act_cine_camera_fx", 19657, "WIRED Effect: Camera FX", "wired_effect", "75"),
        Box("wf_act_cine_camera_shake", 19658, "WIRED Effect: Camera Shake", "wired_effect", "71"),
        Box("wf_act_cine_close_speech", 19659, "WIRED Effect: Close Cinematic Speech", "wired_effect", "86"),
        Box("wf_act_cine_control_camera", 19660, "WIRED Effect: Control User Camera", "wired_effect", "76"),
        Box("wf_act_cine_darkness", 19661, "WIRED Effect: Darkness & Spotlight", "wired_effect", "79"),
        Box("wf_act_cine_follow_object", 19662, "WIRED Effect: Camera Follows Object", "wired_effect", "73"),
        Box("wf_act_cine_move_camera", 19663, "WIRED Effect: Move Camera to Location", "wired_effect", "72"),
        Box("wf_act_cine_speech", 19664, "WIRED Effect: Cinematic Speech", "wired_effect", "80"),
        Box("wf_act_cine_stop_camera", 19665, "WIRED Effect: Stop Camera Control", "wired_effect", "70"),
        Box("wf_act_cine_zoom_camera", 19666, "WIRED Effect: Zoom Camera", "wired_effect", "74"),
        Box("wf_act_give_user_effect", 19668, "WIRED Effect: Give User Effect", "wired_effect", "83"),
        Box("wf_act_give_user_effect_sandbox", 19669, "WIRED Effect: Give User Effect (sandbox)", "wired_effect", "84"),
        Box("wf_act_move_furni_towards", 19671, "WIRED Effect: Move Furni Towards", "wired_effect", "81"),
        Box("wf_act_play_trax_sound", 19674, "WIRED Effect: Play Trax Sound", "wired_effect", "85"),
        Box("wf_act_set_speech_visibility", 19676, "WIRED Effect: Set Speech Visibility", "wired_effect", "82"),
        Box("wf_act_user_walk_to_furni", 19677, "WIRED Effect: User walks to Furni", "wired_effect", "78", standOn: 0),
        Box("wf_cnd_cine_camera_controlled", 19678, "WIRED Condition: Camera is Controlled", "wired_condition", "48"),
        Box("wf_cnd_cine_no_camera_control", 19679, "WIRED Negative Condition: Camera Is Not Controlled", "wired_condition", "51"),
        Box("wf_cnd_not_user_has_effect", 19680, "WIRED Negative Condition: User Does Not Have Effect", "wired_condition", "52"),
        Box("wf_cnd_user_has_effect", 19683, "WIRED Condition: User Has Effect", "wired_condition", "49"),
        Box("wf_trg_cine_skip_camera", 19684, "WIRED Trigger: User Skips Camera Control", "wired_trigger", "34")
    ];

    private static (string, int, string, string, string?, int, int, int, double, string, string) Box(string name, int sprite, string publicName,
        string interaction, string code, int standOn = 1) => (name, sprite, publicName, interaction, code, 1, standOn, standOn, 0.65, "wired", "wired");

    [RoomComponentDatabaseFact]
    public void TheFurniGetHabboRowsWithoutOffersAndARerunChangesNothing()
    {
        WithFurniture(connection =>
        {
            Assert.Equal(Expected, Furni(connection));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_offers"));

            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));

            Assert.Equal(Expected, Furni(connection));
        });
    }

    [RoomComponentDatabaseFact]
    public void AHotelThatHasTheClassnameOrTheSpriteKeepsItsOwnRow()
    {
        WithFurniture(connection =>
        {
            Assert.Equal("Old Speech", connection.ExecuteScalar<string>("SELECT public_name FROM furniture WHERE item_name = 'wf_act_cine_speech'"));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM furniture WHERE item_name = 'sound_set_81'"));
            Assert.Equal(1, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM furniture WHERE item_name = 'wf_act_cine_speech'"));
        }, """
           INSERT INTO furniture (item_name, public_name, sprite_id, interaction_type, has_furnidata, stack_height, height) VALUES
               ('wf_act_cine_speech', 'Old Speech', 19664, 'wired_effect', 1, 0.65, 0.65),
               ('custom_pack', 'Custom', 19656, 'default', 1, 0.2, 0.2);
           """);
    }

    [Fact]
    public void FreshInstallHasEveryRowOfTheMigration()
    {
        var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));

        Assert.All(Expected, row => Assert.Contains($",'{row.Item1}','{row.Item3}','s',", fresh));
    }

    private static (string, int, string, string, string?, int, int, int, double, string, string)[] Furni(MySqlConnection connection) =>
        connection.Query<(string, int, string, string, string?, int, int, int, double, string, string)>(
            "SELECT item_name, sprite_id, public_name, interaction_type, custom_params, special_type, can_stand_on, is_walkable, height, furni_line, " +
            "category FROM furniture WHERE has_furnidata = 1 ORDER BY item_name").ToArray();

    private static void WithFurniture(Action<MySqlConnection> body, string? before = null)
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "cinematic_201_" + Guid.NewGuid().ToString("N");

        using (var setup = new MySqlConnection(server)) {
            setup.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        try {
            using var connection = new MySqlConnection(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString);
            connection.Open();
            var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));

            foreach (var table in new[] { "furniture", "catalog_offers" }) {
                connection.Execute(Table(fresh, table));
            }

            if (before != null) {
                connection.Execute(before);
            }

            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));
            body(connection);
        }
        finally {
            using var cleanup = new MySqlConnection(server);
            cleanup.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private static string Table(string dump, string table)
    {
        var start = dump.IndexOf($"CREATE TABLE `{table}` (", StringComparison.Ordinal);
        var end = dump.IndexOf(';', dump.IndexOf("ENGINE=", start, StringComparison.Ordinal));

        return dump[start..(end + 1)];
    }
}
