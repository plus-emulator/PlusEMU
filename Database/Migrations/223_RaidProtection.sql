-- What the owner chose in the raid protection window of a room. A room without a row has the default choices and no protection.
-- last_raid_at is in UTC. Idempotent.
CREATE TABLE IF NOT EXISTS `room_raid_protection` (
  `room_id` int(10) NOT NULL,
  `enabled` tinyint(1) NOT NULL DEFAULT 0,
  `sensitivity` tinyint(3) unsigned NOT NULL DEFAULT 1 COMMENT '0 low, 1 medium, 2 high',
  `action` tinyint(3) unsigned NOT NULL DEFAULT 1 COMMENT '0 kick, 1 temporary ban',
  `ban_seconds` int(11) NOT NULL DEFAULT 900,
  `guard_enabled` tinyint(1) NOT NULL DEFAULT 0,
  `guard_seconds` int(11) NOT NULL DEFAULT 900,
  `guard_sensitivity` tinyint(3) unsigned NOT NULL DEFAULT 1 COMMENT '0 low, 1 medium, 2 high',
  `last_raid_at` datetime(6) DEFAULT NULL,
  PRIMARY KEY (`room_id`),
  CONSTRAINT `fk_room_raid_protection_room_id` FOREIGN KEY (`room_id`) REFERENCES `rooms` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- A raid is this many newcomers within room.raid.window_seconds. It is over when nobody more of them came for room.raid.active_seconds.
-- The medium guard stops accounts younger than room.raid.guard_new_account_hours.
INSERT IGNORE INTO server_settings (`key`, `value`) VALUES
  ('room.raid.enabled', '1'),
  ('room.raid.visitors_low', '12'),
  ('room.raid.visitors_medium', '8'),
  ('room.raid.visitors_high', '5'),
  ('room.raid.window_seconds', '20'),
  ('room.raid.active_seconds', '120'),
  ('room.raid.guard_new_account_hours', '72');
