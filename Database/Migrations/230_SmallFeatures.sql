-- Players a group keeps out. Idempotent.
CREATE TABLE IF NOT EXISTS `group_blocks` (
  `group_id` int(11) unsigned NOT NULL,
  `user_id` int(11) NOT NULL,
  `blocked_by` int(11) NOT NULL DEFAULT 0,
  `created_at` datetime(6) NOT NULL,
  PRIMARY KEY (`group_id`,`user_id`),
  KEY `user_id` (`user_id`),
  CONSTRAINT `fk_group_blocks_group_id` FOREIGN KEY (`group_id`) REFERENCES `groups` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_group_blocks_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- 1 lets the managers of a group block players.
INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES ('group.blocking.enabled', '0');

-- The day on which a player last bought new respects.
ALTER TABLE `user_statistics` ADD COLUMN IF NOT EXISTS `respect_replenished_on` date DEFAULT NULL;

-- The badges that a request code of the hotel view gives. The hotel fills this table.
CREATE TABLE IF NOT EXISTS `badge_requests` (
  `request_code` varchar(50) NOT NULL,
  `badge_code` varchar(50) NOT NULL,
  `enabled` tinyint(1) NOT NULL DEFAULT 1,
  `starts_at` datetime DEFAULT NULL,
  `ends_at` datetime DEFAULT NULL,
  PRIMARY KEY (`request_code`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_badge_requests` (
  `user_id` int(11) NOT NULL,
  `request_code` varchar(50) NOT NULL,
  `created_at` datetime NOT NULL,
  PRIMARY KEY (`user_id`,`request_code`),
  CONSTRAINT `fk_user_badge_requests_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES
  ('respect.replenish.enabled', '1'),
  ('respect.replenish.cost', '20'),
  ('pets.respect.min_account_days', '0'),
  ('avatar.hot_looks.days', '30');

-- The trophies that come out of a mystery trophy, and how often.
CREATE TABLE IF NOT EXISTS `mystery_trophy_prizes` (
  `item_name` varchar(70) NOT NULL,
  `weight` int(11) NOT NULL DEFAULT 1,
  PRIMARY KEY (`item_name`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT IGNORE INTO `mystery_trophy_prizes` (`item_name`, `weight`) VALUES
  ('prizetrophy_fballbrazil*1', 1),
  ('prizetrophy_fballbrazil*2', 1),
  ('prizetrophy_fballbrazil*3', 1);

UPDATE `furniture` SET `interaction_type` = 'mystery_trophy' WHERE `item_name` = 'gift_mysterytrophy' AND `interaction_type` = 'default';
UPDATE `furniture` SET `interaction_type` = 'sticky_pole' WHERE `item_name` = 'note_tag' AND `interaction_type` = 'default';

INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES ('monsterplants.harvest.enabled', '1'), ('monsterplants.compost.enabled', '1');

-- The chance in percent of an epic, a rare and an uncommon baby, and what parents of the highest level add. The rest is common.
INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES
  ('pets.breeding.chances', '1,3,4'),
  ('pets.breeding.level_chances', '5,10,15');

-- 1 asks a room owner for a category when the room has none that players may choose.
INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES ('room.category.enforce', '1');
