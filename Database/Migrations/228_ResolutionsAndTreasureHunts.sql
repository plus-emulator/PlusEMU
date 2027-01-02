-- Furni that hold an achievement challenge, and treasure hunts. Idempotent.
CREATE TABLE IF NOT EXISTS `resolution_furniture` (
  `item_name` varchar(100) NOT NULL,
  `days` int(11) NOT NULL DEFAULT 30 COMMENT 'The time a player has for the challenge.',
  `levels` int(11) NOT NULL DEFAULT 1 COMMENT 'The number of levels above the level of the player.',
  PRIMARY KEY (`item_name`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `resolution_achievements` (
  `item_name` varchar(100) NOT NULL,
  `group_name` varchar(64) NOT NULL,
  PRIMARY KEY (`item_name`,`group_name`),
  CONSTRAINT `fk_resolution_achievements_furniture` FOREIGN KEY (`item_name`) REFERENCES `resolution_furniture` (`item_name`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_resolutions` (
  `item_id` int(10) unsigned NOT NULL,
  `user_id` int(11) NOT NULL,
  `group_name` varchar(64) NOT NULL,
  `target_level` int(11) NOT NULL,
  `ends_at` datetime(6) NOT NULL,
  PRIMARY KEY (`item_id`),
  KEY `challenge` (`user_id`,`group_name`),
  CONSTRAINT `fk_user_resolutions_item` FOREIGN KEY (`item_id`) REFERENCES `items` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_user_resolutions_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

UPDATE `furniture` SET `interaction_type` = 'achievement_resolution'
WHERE `item_name` IN ('ny2013_res', 'ny2013_extrares', 'ach_resolution_test', 'china_c24_resolution1', 'china_c24_resolution2') AND `interaction_type` = 'default';

INSERT IGNORE INTO `resolution_furniture` (`item_name`) VALUES
  ('ny2013_res'), ('ny2013_extrares'), ('ach_resolution_test'), ('china_c24_resolution1'), ('china_c24_resolution2');

INSERT IGNORE INTO `resolution_achievements` (`item_name`, `group_name`)
SELECT furni.`item_name`, offered.`group_name` FROM `resolution_furniture` AS furni JOIN (
  SELECT 'ACH_RespectGiven' AS group_name UNION ALL SELECT 'ACH_RoomEntry' UNION ALL SELECT 'ACH_FriendListSize' UNION ALL SELECT 'ACH_GiftGiver'
  UNION ALL SELECT 'ACH_Login' UNION ALL SELECT 'ACH_AllTimeHotelPresence' UNION ALL SELECT 'ACH_RoomDecoFurniCount' UNION ALL SELECT 'ACH_RoomDecoWallpaper'
  UNION ALL SELECT 'ACH_RoomDecoFloor' UNION ALL SELECT 'ACH_RoomDecoLandscape' UNION ALL SELECT 'ACH_PetLover' UNION ALL SELECT 'ACH_PetRespectGiver'
  UNION ALL SELECT 'ACH_PetFeeding' UNION ALL SELECT 'ACH_BattleBallPlayer' UNION ALL SELECT 'ACH_CameraPhotoCount' UNION ALL SELECT 'ACH_RespectEarned'
) AS offered WHERE NOT EXISTS (SELECT 1 FROM `resolution_achievements` AS known WHERE known.`item_name` = furni.`item_name`);

CREATE TABLE IF NOT EXISTS `treasure_hunts` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `campaign_id` int(11) NOT NULL,
  `min_level` int(11) NOT NULL DEFAULT 0,
  `min_level_paying` int(11) NOT NULL DEFAULT 0 COMMENT 'The level for a player with an active club membership.',
  `badge` varchar(64) NOT NULL DEFAULT '',
  `first_winner_id` int(11) DEFAULT NULL,
  PRIMARY KEY (`id`),
  UNIQUE KEY `code` (`code`),
  KEY `campaign_id` (`campaign_id`),
  KEY `first_winner_id` (`first_winner_id`),
  CONSTRAINT `fk_treasure_hunts_campaign` FOREIGN KEY (`campaign_id`) REFERENCES `campaigns` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_treasure_hunts_winner` FOREIGN KEY (`first_winner_id`) REFERENCES `users` (`id`) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `treasure_hunt_steps` (
  `hunt_id` int(11) NOT NULL,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL COMMENT 'The secret word of the step. The player finds it in a link or a hint.',
  PRIMARY KEY (`hunt_id`,`code`),
  CONSTRAINT `fk_treasure_hunt_steps_hunt` FOREIGN KEY (`hunt_id`) REFERENCES `treasure_hunts` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_treasure_hunt_steps` (
  `user_id` int(11) NOT NULL,
  `hunt_id` int(11) NOT NULL,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  PRIMARY KEY (`user_id`,`hunt_id`,`code`),
  KEY `step` (`hunt_id`,`code`),
  CONSTRAINT `fk_user_treasure_hunt_steps_step` FOREIGN KEY (`hunt_id`, `code`) REFERENCES `treasure_hunt_steps` (`hunt_id`, `code`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_user_treasure_hunt_steps_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- A switched off example with three steps.
INSERT IGNORE INTO `campaigns` (`code`, `name`, `owner`, `enabled`, `updated_at`) VALUES ('example_hunt', 'Example: treasure hunt', 'hotel', 0, UTC_TIMESTAMP(6));
INSERT IGNORE INTO `treasure_hunts` (`code`, `campaign_id`) SELECT 'wf15', `id` FROM `campaigns` WHERE `code` = 'example_hunt';
INSERT IGNORE INTO `treasure_hunt_steps` (`hunt_id`, `code`)
SELECT hunt.`id`, step.`code` FROM `treasure_hunts` AS hunt JOIN (SELECT 'first' AS code UNION ALL SELECT 'second' UNION ALL SELECT 'third') AS step
WHERE hunt.`code` = 'wf15' AND NOT EXISTS (SELECT 1 FROM `treasure_hunt_steps` AS known WHERE known.`hunt_id` = hunt.`id`);
