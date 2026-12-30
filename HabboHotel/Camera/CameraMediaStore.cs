using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Camera;

internal sealed class CameraMediaStore
{
    private readonly IDatabase _database;
    private readonly string _directory;

    internal CameraMediaStore(IDatabase database, string directory)
    {
        _database = database;
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

    internal void SaveThumbnail(uint roomId, byte[] png)
    {
        var directory = Path.Combine(_directory, "thumbnail");
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Guid.NewGuid() + ".tmp");
        File.WriteAllBytes(temp, png);
        File.Move(temp, Path.Combine(directory, roomId + ".png"), overwrite: true);
    }

    internal void SavePhoto(Guid mediaId, int userId, uint roomId, DateTimeOffset createdAt, CameraRenderedImage image)
    {
        var id = mediaId.ToString("D");
        var path = Path.Combine(_directory, id);

        try {
            // The cleanup pass needs a record even if writing the files fails.
            using var connection = _database.Connection();
            connection.Execute("INSERT INTO camera_media (id,user_id,room_id,created_at) VALUES (@id,@userId,@roomId,@now)",
                new { id, userId, roomId, now = createdAt.UtcDateTime });
            File.WriteAllBytes(path + ".png", image.Png);
            File.WriteAllBytes(path + "_small.png", image.SmallPng);
        }
        catch {
            File.Delete(path + ".png");
            File.Delete(path + "_small.png");
            throw;
        }
    }
}
