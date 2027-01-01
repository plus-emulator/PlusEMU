-- The line of a full room. With room.queue.enabled 0 a full room turns visitors away. room.queue.max_spectators is how many of the
-- waiting players may watch the room at once; 0 means nobody can watch. Idempotent.
INSERT IGNORE INTO server_settings (`key`, `value`) VALUES
  ('room.queue.enabled', '1'),
  ('room.queue.max_waiting', '100'),
  ('room.queue.max_spectators', '25');
