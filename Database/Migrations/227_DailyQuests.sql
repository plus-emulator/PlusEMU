-- Daily quests, the day of each seasonal quest and the shop offer of each campaign day. Idempotent.
-- A daily quest is a row of `quests` with the type 'daily'. It is offered again on another day.
CREATE TABLE IF NOT EXISTS `daily_quests` (
  `quest_id` int(10) unsigned NOT NULL,
  `is_easy` tinyint(1) NOT NULL DEFAULT 1,
  PRIMARY KEY (`quest_id`),
  CONSTRAINT `fk_daily_quests_quest` FOREIGN KEY (`quest_id`) REFERENCES `quests` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_daily_quests` (
  `user_id` int(11) NOT NULL,
  `quest_id` int(10) unsigned NOT NULL,
  `started_on` date NOT NULL,
  PRIMARY KEY (`user_id`,`quest_id`),
  KEY `quest_id` (`quest_id`),
  CONSTRAINT `fk_user_daily_quests_quest` FOREIGN KEY (`quest_id`) REFERENCES `quests` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_user_daily_quests_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `campaign_daily_offers` (
  `campaign_id` int(11) NOT NULL,
  `day` int(11) NOT NULL COMMENT 'The day of the campaign, from 1.',
  `offer_id` int(11) NOT NULL,
  PRIMARY KEY (`campaign_id`,`day`),
  CONSTRAINT `fk_campaign_daily_offers_campaign` FOREIGN KEY (`campaign_id`) REFERENCES `campaigns` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- The number of easy and of hard quests for each day. 0: no daily quests.
INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES ('quests.daily_choices', '0');

INSERT INTO `quests` (`type`, `level_num`, `goal_type`, `goal_data`, `action`, `pixel_reward`)
SELECT 'daily', new.level_num, new.goal_type, new.goal_data, new.action, 20 FROM (
  SELECT 1 AS level_num, 12 AS goal_type, 1 AS goal_data, 'DANCE' AS action
  UNION ALL SELECT 2, 16, 1, 'BADGE1'
  UNION ALL SELECT 3, 11, 1, 'RESPECT1'
  UNION ALL SELECT 4, 14, 3, 'CHANGELOOK1'
  UNION ALL SELECT 5, 8, 10, 'EXPLORE'
  UNION ALL SELECT 6, 10, 3, 'FRIEND1'
  UNION ALL SELECT 7, 14, 3, 'CHANGELOOK2'
) AS new WHERE NOT EXISTS (SELECT 1 FROM `quests` WHERE `type` = 'daily');

INSERT IGNORE INTO `daily_quests` (`quest_id`, `is_easy`)
SELECT `id`, `level_num` <= 4 FROM `quests` WHERE `type` = 'daily';

-- The calendar shows a seasonal quest on the day of its sort order.
UPDATE `quests` JOIN `campaigns` ON `campaigns`.`id` = `quests`.`campaign_id`
SET `quests`.`sort_order` = `quests`.`level_num`
WHERE `campaigns`.`code` = 'xmas2012' AND `quests`.`sort_order` = 1 AND `quests`.`level_num` > 1;
