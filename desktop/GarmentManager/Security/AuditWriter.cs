using System;
using System.Data.SQLite;

namespace GarmentManager.Security
{
    internal static class AuditWriter
    {
        internal static void Write(SQLiteConnection connection, SQLiteTransaction transaction, long? actorUserId, string action, string entity, string entityId, string details)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO audit_events(event_id, actor_user_id, action, entity, entity_id, occurred_utc, details)
VALUES (@eventId, @actor, @action, @entity, @entityId, @occurred, @details)";
                command.Parameters.AddWithValue("@eventId", Guid.NewGuid().ToString("N"));
                command.Parameters.AddWithValue("@actor", (object)actorUserId ?? DBNull.Value);
                command.Parameters.AddWithValue("@action", action);
                command.Parameters.AddWithValue("@entity", entity);
                command.Parameters.AddWithValue("@entityId", (object)entityId ?? DBNull.Value);
                command.Parameters.AddWithValue("@occurred", DateTime.UtcNow.ToString("o"));
                command.Parameters.AddWithValue("@details", details ?? "{}");
                command.ExecuteNonQuery();
            }
        }
    }
}
