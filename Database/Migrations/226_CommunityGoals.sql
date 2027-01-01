-- Goals the whole hotel works on, the online players goal and room competitions. Idempotent.
-- Each belongs to a campaign: it runs while the campaign runs and nobody sees it before.
CREATE TABLE IF NOT EXISTS `community_goals` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `campaign_id` int(11) NOT NULL,
  `mode` enum('points','teams','vote') NOT NULL DEFAULT 'points',
  `goal_type` int(11) DEFAULT NULL COMMENT 'The player action that scores, as in quests. NULL: every completed quest scores.',
  `goal_data` int(11) NOT NULL DEFAULT 0 COMMENT 'The furni or item the action must use. 0: any.',
  `points` int(11) NOT NULL DEFAULT 1,
  `level_one` int(11) NOT NULL,
  `level_two` int(11) NOT NULL,
  `level_three` int(11) NOT NULL,
  `group_one` int(11) NOT NULL DEFAULT 0 COMMENT 'The group of the first team, for the mode teams.',
  `group_two` int(11) NOT NULL DEFAULT 0,
  `prizes_given` tinyint(1) NOT NULL DEFAULT 0,
  PRIMARY KEY (`id`),
  UNIQUE KEY `code` (`code`),
  KEY `campaign_id` (`campaign_id`),
  CONSTRAINT `fk_community_goals_campaign` FOREIGN KEY (`campaign_id`) REFERENCES `campaigns` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `community_goal_prizes` (
  `goal_id` int(11) NOT NULL,
  `tier` int(11) NOT NULL,
  `winners` int(11) NOT NULL COMMENT 'The number of players in this tier, after the players of the tiers before it.',
  `badge` varchar(64) NOT NULL DEFAULT '',
  PRIMARY KEY (`goal_id`,`tier`),
  CONSTRAINT `fk_community_goal_prizes_goal` FOREIGN KEY (`goal_id`) REFERENCES `community_goals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `community_goal_scores` (
  `goal_id` int(11) NOT NULL,
  `user_id` int(11) NOT NULL,
  `side` tinyint(4) NOT NULL DEFAULT 0 COMMENT '1 or 2 for a team or a vote.',
  `score` int(11) NOT NULL DEFAULT 0,
  `scored_at` datetime(6) NOT NULL,
  PRIMARY KEY (`goal_id`,`user_id`),
  KEY `ranking` (`goal_id`,`score`,`scored_at`),
  KEY `user_id` (`user_id`),
  CONSTRAINT `fk_community_goal_scores_goal` FOREIGN KEY (`goal_id`) REFERENCES `community_goals` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_community_goal_scores_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `online_goals` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `campaign_id` int(11) NOT NULL,
  `users_needed` int(11) NOT NULL,
  `badge` varchar(64) NOT NULL,
  `reached_at` datetime(6) DEFAULT NULL,
  PRIMARY KEY (`id`),
  KEY `campaign_id` (`campaign_id`),
  CONSTRAINT `fk_online_goals_campaign` FOREIGN KEY (`campaign_id`) REFERENCES `campaigns` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `online_goal_claims` (
  `goal_id` int(11) NOT NULL,
  `user_id` int(11) NOT NULL,
  PRIMARY KEY (`goal_id`,`user_id`),
  KEY `user_id` (`user_id`),
  CONSTRAINT `fk_online_goal_claims_goal` FOREIGN KEY (`goal_id`) REFERENCES `online_goals` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_online_goal_claims_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `room_competitions` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `campaign_id` int(11) NOT NULL,
  `has_rules` tinyint(1) NOT NULL DEFAULT 1 COMMENT 'The player accepts the rules before the first entry.',
  `votes_per_day` int(11) NOT NULL DEFAULT 5,
  `voting_badge` varchar(64) NOT NULL DEFAULT '' COMMENT 'Only players with this badge may vote. Empty: everybody.',
  `first_room_id` int(11) NOT NULL DEFAULT 0 COMMENT 'Rooms with a lower id are too old to enter. 0: every room.',
  PRIMARY KEY (`id`),
  UNIQUE KEY `code` (`code`),
  KEY `campaign_id` (`campaign_id`),
  CONSTRAINT `fk_room_competitions_campaign` FOREIGN KEY (`campaign_id`) REFERENCES `campaigns` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `room_competition_furniture` (
  `competition_id` int(11) NOT NULL,
  `item_name` varchar(100) NOT NULL,
  PRIMARY KEY (`competition_id`,`item_name`),
  CONSTRAINT `fk_room_competition_furniture_competition` FOREIGN KEY (`competition_id`) REFERENCES `room_competitions` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `room_competition_entries` (
  `competition_id` int(11) NOT NULL,
  `user_id` int(11) NOT NULL,
  `room_id` int(11) DEFAULT NULL COMMENT 'NULL: the player accepted the rules and has no entry yet.',
  `entered_at` datetime(6) DEFAULT NULL,
  PRIMARY KEY (`competition_id`,`user_id`),
  UNIQUE KEY `room` (`competition_id`,`room_id`),
  KEY `user_id` (`user_id`),
  KEY `room_id` (`room_id`),
  CONSTRAINT `fk_room_competition_entries_competition` FOREIGN KEY (`competition_id`) REFERENCES `room_competitions` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_room_competition_entries_room` FOREIGN KEY (`room_id`) REFERENCES `rooms` (`id`) ON DELETE SET NULL,
  CONSTRAINT `fk_room_competition_entries_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `room_competition_votes` (
  `competition_id` int(11) NOT NULL,
  `user_id` int(11) NOT NULL,
  `room_id` int(11) NOT NULL,
  `voted_on` date NOT NULL,
  PRIMARY KEY (`competition_id`,`user_id`,`room_id`),
  KEY `room` (`competition_id`,`room_id`),
  KEY `user_id` (`user_id`),
  KEY `room_id` (`room_id`),
  CONSTRAINT `fk_room_competition_votes_competition` FOREIGN KEY (`competition_id`) REFERENCES `room_competitions` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_room_competition_votes_room` FOREIGN KEY (`room_id`) REFERENCES `rooms` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_room_competition_votes_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Switched off examples. The client has texts for these codes.
INSERT IGNORE INTO `campaigns` (`code`, `name`, `owner`, `enabled`, `updated_at`) VALUES
  ('example_goal', 'Example: community goal', 'hotel', 0, UTC_TIMESTAMP(6)),
  ('example_vote', 'Example: community vote', 'hotel', 0, UTC_TIMESTAMP(6)),
  ('example_competition', 'Example: room competition', 'hotel', 0, UTC_TIMESTAMP(6));

INSERT IGNORE INTO `community_goals` (`code`, `campaign_id`, `mode`, `goal_type`, `goal_data`, `points`, `level_one`, `level_two`, `level_three`)
SELECT 'friendshipChallenge', `id`, 'points', 11, 0, 1, 100, 500, 1000 FROM `campaigns` WHERE `code` = 'example_goal';
INSERT IGNORE INTO `community_goals` (`code`, `campaign_id`, `mode`, `goal_type`, `goal_data`, `points`, `level_one`, `level_two`, `level_three`)
SELECT 'PALOOZAVOTE01', `id`, 'vote', NULL, 0, 1, 10, 50, 100 FROM `campaigns` WHERE `code` = 'example_vote';

INSERT IGNORE INTO `community_goal_prizes` (`goal_id`, `tier`, `winners`, `badge`)
SELECT `id`, 1, 1, '' FROM `community_goals` WHERE `code` = 'friendshipChallenge';
INSERT IGNORE INTO `community_goal_prizes` (`goal_id`, `tier`, `winners`, `badge`)
SELECT `id`, 2, 9, '' FROM `community_goals` WHERE `code` = 'friendshipChallenge';

INSERT IGNORE INTO `room_competitions` (`code`, `campaign_id`)
SELECT 'africaDesert', `id` FROM `campaigns` WHERE `code` = 'example_competition';
